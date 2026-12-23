package com.pulsevox.android.core

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import java.util.Base64
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

interface LiveTranscriptionSession {
    fun start(
        scope: CoroutineScope,
        modelId: String,
        apiKey: String,
        onTranscriptUpdated: (String) -> Unit
    )

    fun enqueuePcmChunk(pcmBytes: ByteArray)
    suspend fun finish(): Result<String>
    fun abort()
}

class GeminiLiveSession(
    private val okHttpClient: OkHttpClient = defaultOkHttpClient
) : LiveTranscriptionSession {

    private val audioChannel = Channel<ByteArray>(Channel.UNLIMITED)
    private val transcriptLock = Any()

    private val openDeferred = CompletableDeferred<Boolean>()
    private val setupCompleteDeferred = CompletableDeferred<Boolean>()
    private val turnCompleteDeferred = CompletableDeferred<Boolean>()

    private val finishing = AtomicBoolean(false)
    private val aborted = AtomicBoolean(false)
    private val audioStreamEnded = AtomicBoolean(false)

    @Volatile
    private var webSocket: WebSocket? = null
    @Volatile
    private var runJob: Job? = null

    internal var onTranscriptUpdatedCallback: ((String) -> Unit)? = null

    private var finalizedTranscript: String = ""
    private var interimTranscript: String = ""
    private var modelTurnFallback: String = ""
    private var sawTranscriptionEvent: Boolean = false
    private var sessionError: String? = null

    override fun start(
        scope: CoroutineScope,
        modelId: String,
        apiKey: String,
        onTranscriptUpdated: (String) -> Unit
    ) {
        onTranscriptUpdatedCallback = onTranscriptUpdated
        val cleanKey = apiKey.trim()
        if (cleanKey.isEmpty()) {
            synchronized(transcriptLock) {
                sessionError = "Gemini API key is not configured."
            }
            openDeferred.complete(false)
            setupCompleteDeferred.complete(false)
            return
        }

        val effectiveModel = modelId.trim().ifEmpty { AppSettings.LIVE_MODEL_ID }
        runJob = scope.launch(Dispatchers.IO) {
            runSession(effectiveModel, cleanKey)
        }
    }

    override fun enqueuePcmChunk(pcmBytes: ByteArray) {
        if (pcmBytes.isEmpty() || finishing.get() || aborted.get()) return
        audioChannel.trySend(pcmBytes)
    }

    override suspend fun finish(): Result<String> {
        finishing.set(true)
        audioChannel.close()

        val job = runJob
        if (job != null) {
            val completedInTime = withTimeoutOrNull(FINISH_TIMEOUT_MS) {
                try {
                    job.join()
                } catch (e: CancellationException) {
                    throw e
                } catch (_: Exception) {
                    // Surface sessionError below if no transcript was received.
                }
                true
            } ?: false

            if (!completedInTime) {
                synchronized(transcriptLock) {
                    if (sessionError == null) {
                        sessionError = "Live transcription timed out."
                    }
                }
                job.cancel()
                webSocket?.cancel()
            }
        }

        val finalText: String
        val error: String?
        synchronized(transcriptLock) {
            val combined = combineTranscript(finalizedTranscript, interimTranscript)
            finalText = combined.trim().ifEmpty { modelTurnFallback.trim() }
            error = sessionError
        }

        return if (finalText.isBlank() && !error.isNullOrBlank()) {
            Result.failure(IllegalStateException(error))
        } else {
            Result.success(finalText)
        }
    }

    override fun abort() {
        aborted.set(true)
        finishing.set(true)
        audioChannel.close()
        openDeferred.complete(false)
        setupCompleteDeferred.complete(false)
        turnCompleteDeferred.complete(false)
        runJob?.cancel()
        webSocket?.cancel()
    }

    private suspend fun runSession(modelId: String, apiKey: String) {
        val encodedKey = URLEncoder.encode(apiKey, StandardCharsets.UTF_8.name())
        val request = Request.Builder()
            .url("$BASE_WEBSOCKET_URL?key=$encodedKey")
            .build()

        val ws = okHttpClient.newWebSocket(request, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                val setupJson = buildSetupPayload(modelId)
                webSocket.send(setupJson)
                openDeferred.complete(true)
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                handleServerMessage(text)
            }

            override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
                handleServerMessage(bytes.utf8())
            }

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                if (code != NORMAL_CLOSE_CODE && !aborted.get()) {
                    val message = reason.trim().ifEmpty { "Live connection closed (code $code)." }
                    synchronized(transcriptLock) {
                        if (sessionError == null) {
                            sessionError = message
                        }
                    }
                }
                setupCompleteDeferred.complete(false)
                turnCompleteDeferred.complete(true)
                webSocket.close(code, reason)
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                if (code != NORMAL_CLOSE_CODE && !aborted.get()) {
                    val message = reason.trim().ifEmpty { "Live connection closed (code $code)." }
                    synchronized(transcriptLock) {
                        if (sessionError == null) {
                            sessionError = message
                        }
                    }
                }
                setupCompleteDeferred.complete(false)
                turnCompleteDeferred.complete(true)
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                val httpCode = response?.code
                runCatching { response?.close() }
                if (!aborted.get()) {
                    synchronized(transcriptLock) {
                        if (sessionError == null) {
                            val detail = t.message ?: "Request rejected."
                            sessionError = if (httpCode != null) {
                                "Live connection failed (HTTP $httpCode): $detail"
                            } else {
                                "Live transcription error: $detail"
                            }
                        }
                    }
                }
                openDeferred.complete(false)
                setupCompleteDeferred.complete(false)
                turnCompleteDeferred.complete(false)
            }
        })
        webSocket = ws

        try {
            val opened = withTimeoutOrNull(OPEN_TIMEOUT_MS) { openDeferred.await() }
            if (opened == null) {
                if (!aborted.get()) {
                    synchronized(transcriptLock) {
                        if (sessionError == null) {
                            sessionError = "Live connection timed out."
                        }
                    }
                }
                ws.cancel()
                return
            }
            if (!opened || aborted.get()) {
                ws.cancel()
                return
            }

            // Wait briefly for server setupComplete before flushing buffered audio.
            withTimeoutOrNull(SETUP_COMPLETE_TIMEOUT_MS) {
                setupCompleteDeferred.await()
            }

            val batchStream = ByteArrayOutputStream(MAX_BATCH_PCM_BYTES)
            for (firstChunk in audioChannel) {
                if (aborted.get()) break

                batchStream.reset()
                batchStream.write(firstChunk)

                while (batchStream.size() < MAX_BATCH_PCM_BYTES) {
                    val next = audioChannel.tryReceive().getOrNull() ?: break
                    batchStream.write(next)
                }

                if (batchStream.size() > 0) {
                    val audioJson = buildAudioChunkPayload(batchStream.toByteArray())
                    if (!ws.send(audioJson)) {
                        break
                    }
                }
            }

            if (!aborted.get()) {
                audioStreamEnded.set(true)
                ws.send(buildAudioStreamEndPayload())
                withTimeoutOrNull(TURN_COMPLETE_GRACE_MS) {
                    turnCompleteDeferred.await()
                }
                ws.close(NORMAL_CLOSE_CODE, "done")
            }
        } catch (e: CancellationException) {
            ws.cancel()
            throw e
        } catch (e: Exception) {
            if (!aborted.get()) {
                synchronized(transcriptLock) {
                    if (sessionError == null) {
                        sessionError = "Live transcription error: ${e.message ?: "Unexpected failure."}"
                    }
                }
            }
            ws.cancel()
        }
    }

    internal fun handleServerMessage(json: String) {
        val parsed = parseServerMessage(json)

        if (parsed.setupComplete) {
            setupCompleteDeferred.complete(true)
        }

        if (!parsed.errorMessage.isNullOrBlank()) {
            synchronized(transcriptLock) {
                sessionError = parsed.errorMessage
            }
            setupCompleteDeferred.complete(false)
            turnCompleteDeferred.complete(false)
            return
        }

        var updated: String? = null
        synchronized(transcriptLock) {
            when {
                !parsed.finalText.isNullOrEmpty() -> {
                    sawTranscriptionEvent = true
                    finalizedTranscript = mergeFinalizedTranscript(finalizedTranscript, parsed.finalText)
                    interimTranscript = ""
                    updated = combineTranscript(finalizedTranscript, interimTranscript)
                }

                !parsed.interimText.isNullOrEmpty() -> {
                    sawTranscriptionEvent = true
                    interimTranscript = parsed.interimText
                    updated = combineTranscript(finalizedTranscript, interimTranscript)
                }

                !parsed.modelTurnText.isNullOrEmpty() -> {
                    // Keep modelTurn strictly as a fallback so it never duplicates inputTranscription.
                    modelTurnFallback = mergeFinalizedTranscript(modelTurnFallback, parsed.modelTurnText)
                    if (!sawTranscriptionEvent) {
                        updated = modelTurnFallback
                    }
                }
            }
        }

        if (!updated.isNullOrEmpty()) {
            onTranscriptUpdatedCallback?.invoke(updated)
        }

        if (parsed.turnComplete && audioStreamEnded.get()) {
            turnCompleteDeferred.complete(true)
        }
    }

    internal fun isTurnCompleteSignaled(): Boolean = turnCompleteDeferred.isCompleted

    internal data class LiveServerMessage(
        val setupComplete: Boolean,
        val finalText: String?,
        val interimText: String?,
        val modelTurnText: String?,
        val turnComplete: Boolean,
        val errorMessage: String?
    )

    companion object {
        const val BASE_WEBSOCKET_URL =
            "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent"

        // Cap coalesced PCM payload per WebSocket frame (~160 ms at 16 kHz / 16-bit / mono = 5120 bytes).
        private const val MAX_BATCH_PCM_BYTES = 5120
        private const val OPEN_TIMEOUT_MS = 10_000L
        private const val SETUP_COMPLETE_TIMEOUT_MS = 4_000L
        private const val TURN_COMPLETE_GRACE_MS = 1_500L
        private const val FINISH_TIMEOUT_MS = 5_000L
        private const val NORMAL_CLOSE_CODE = 1000

        private val defaultOkHttpClient: OkHttpClient by lazy {
            OkHttpClient.Builder()
                .connectTimeout(15, TimeUnit.SECONDS)
                .readTimeout(0, TimeUnit.MILLISECONDS)
                .build()
        }

        internal fun buildSetupPayload(modelId: String): String {
            val normalizedModel = if (modelId.startsWith("models/", ignoreCase = true)) {
                modelId
            } else {
                "models/$modelId"
            }

            val transcriptionConfig = JSONObject().put("mode", "SMART")
            val generationConfig = JSONObject()
                .put("responseModalities", JSONArray().put("TEXT"))

            val setup = JSONObject()
                .put("model", normalizedModel)
                .put("generationConfig", generationConfig)
                .put("inputAudioTranscription", transcriptionConfig)

            return JSONObject().put("setup", setup).toString()
        }

        internal fun buildAudioChunkPayload(pcmBytes: ByteArray): String {
            val chunk = JSONObject()
                .put("mimeType", "audio/pcm;rate=${AudioRecorder.SAMPLE_RATE}")
                .put("data", Base64.getEncoder().encodeToString(pcmBytes))

            val realtimeInput = JSONObject()
                .put("mediaChunks", JSONArray().put(chunk))

            return JSONObject().put("realtimeInput", realtimeInput).toString()
        }

        internal fun buildAudioStreamEndPayload(): String =
            """{"realtimeInput":{"audioStreamEnd":true}}"""

        internal fun parseServerMessage(json: String): LiveServerMessage {
            if (json.isBlank()) {
                return LiveServerMessage(false, null, null, null, false, null)
            }

            return try {
                val root = JSONObject(json)
                val setupComplete = root.has("setupComplete") ||
                    root.has("bidiGenerateContentSetupComplete")

                val errorObj = root.optJSONObject("error")
                val errorMessage = errorObj?.optNonNullString("message")
                if (errorMessage != null) {
                    return LiveServerMessage(setupComplete, null, null, null, true, errorMessage)
                }

                var turnComplete = false
                var finalText: String? = null
                var interimText: String? = null
                var modelTurnText: String? = null

                val contentObj = root.optJSONObject("serverContent")
                if (contentObj != null) {
                    turnComplete = contentObj.optBoolean("turnComplete", false)
                    finalText = contentObj.optJSONObject("inputTranscription")?.optNonNullString("text")
                    interimText = contentObj.optJSONObject("interimInputTranscription")?.optNonNullString("text")

                    val parts = contentObj.optJSONObject("modelTurn")?.optJSONArray("parts")
                    if (parts != null) {
                        val sb = StringBuilder()
                        for (i in 0 until parts.length()) {
                            val partText = parts.optJSONObject(i)?.optNonNullString("text")
                            if (partText != null) {
                                sb.append(partText)
                            }
                        }
                        if (sb.isNotEmpty()) {
                            modelTurnText = sb.toString()
                        }
                    }
                }

                LiveServerMessage(
                    setupComplete = setupComplete,
                    finalText = finalText,
                    interimText = interimText,
                    modelTurnText = modelTurnText,
                    turnComplete = turnComplete,
                    errorMessage = null
                )
            } catch (_: Exception) {
                LiveServerMessage(false, null, null, null, false, null)
            }
        }

        internal fun mergeFinalizedTranscript(existing: String, incoming: String): String {
            if (incoming.isEmpty()) return existing
            if (existing.isEmpty()) return incoming

            val normExisting = normalizeForCompare(existing)
            val normIncoming = normalizeForCompare(incoming)

            if (normExisting == normIncoming) {
                return if (incoming.length >= existing.length) incoming else existing
            }

            // Cumulative update (including prepended/revised opening words like "is me..." -> "This is me...").
            if (normIncoming.contains(normExisting)) {
                return incoming
            }

            // Stale shorter replay already covered by existing transcript.
            if (normExisting.contains(normIncoming)) {
                return existing
            }

            // Cumulative revision where a word near the start/middle changed.
            if (sharesCumulativePrefix(normExisting, normIncoming)) {
                return incoming
            }

            return combineTranscript(existing, incoming)
        }

        internal fun combineTranscript(finalized: String, interim: String): String {
            if (finalized.isBlank()) return interim.trimStart()
            if (interim.isBlank()) return finalized

            // If the interim text already starts with the finalized prefix (normalized), avoid duplicating.
            val normFinal = normalizeForCompare(finalized)
            val normInterim = normalizeForCompare(interim)
            if (normInterim.startsWith(normFinal)) {
                return interim
            }

            val trimmedInterim = interim.trimStart()
            val needsSpace = !finalized.last().isWhitespace() &&
                !isUnicodePunctuation(trimmedInterim.first())

            return if (needsSpace) "$finalized $trimmedInterim" else "$finalized$trimmedInterim"
        }

        private fun sharesCumulativePrefix(normExisting: String, normIncoming: String): Boolean {
            val existingWords = normExisting.split(' ').filter { it.isNotEmpty() }
            val incomingWords = normIncoming.split(' ').filter { it.isNotEmpty() }

            if (existingWords.size < 2 || incomingWords.size < 2) {
                return false
            }

            val checkCount = minOf(3, minOf(existingWords.size, incomingWords.size))
            var matches = 0
            for (i in 0 until checkCount) {
                if (existingWords[i] == incomingWords[i]) {
                    matches++
                }
            }
            return matches >= 2
        }

        private fun normalizeForCompare(text: String): String {
            val sb = StringBuilder(text.length)
            var lastWasSpace = false

            for (c in text) {
                if (c.isLetterOrDigit()) {
                    sb.append(c.lowercaseChar())
                    lastWasSpace = false
                } else if (c.isWhitespace() && sb.isNotEmpty() && !lastWasSpace) {
                    sb.append(' ')
                    lastWasSpace = true
                }
            }

            return sb.toString().trim()
        }

        private fun isUnicodePunctuation(c: Char): Boolean {
            return when (Character.getType(c)) {
                Character.CONNECTOR_PUNCTUATION.toInt(),
                Character.DASH_PUNCTUATION.toInt(),
                Character.END_PUNCTUATION.toInt(),
                Character.FINAL_QUOTE_PUNCTUATION.toInt(),
                Character.INITIAL_QUOTE_PUNCTUATION.toInt(),
                Character.OTHER_PUNCTUATION.toInt(),
                Character.START_PUNCTUATION.toInt() -> true
                else -> false
            }
        }

        private fun JSONObject.optNonNullString(key: String): String? {
            if (!has(key) || isNull(key)) return null
            val value = opt(key)
            return value as? String
        }
    }
}
