package com.pulsevox.android.core

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedReader
import java.io.InputStream
import java.io.InputStreamReader
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import java.util.Base64

class GeminiTranscribeClient(
    private val baseUrl: String = DEFAULT_BASE_URL,
    private val connectTimeoutMs: Int = DEFAULT_TIMEOUT_MS,
    private val readTimeoutMs: Int = DEFAULT_TIMEOUT_MS
) {
    suspend fun transcribe(
        wavBytes: ByteArray,
        apiKey: String,
        modelId: String = AppSettings.DEFAULT_MODEL_ID
    ): Result<String> = withContext(Dispatchers.IO) {
        val cleanKey = apiKey.trim()
        if (cleanKey.isEmpty()) {
            return@withContext Result.failure(IllegalStateException("Gemini API key is not configured."))
        }
        if (wavBytes.isEmpty()) {
            return@withContext Result.success("")
        }

        val effectiveModel = modelId.trim().ifEmpty { AppSettings.DEFAULT_MODEL_ID }
        val encodedModel = URLEncoder.encode(effectiveModel, StandardCharsets.UTF_8.name())
        val endpoint = "$baseUrl/models/$encodedModel:generateContent"
        val base64Wav = Base64.getEncoder().encodeToString(wavBytes)

        try {
            val primaryPayload = buildPayloadJson(base64Wav, includeOptionalConfig = true)
            val first = executePost(endpoint, cleanKey, primaryPayload)

            if (first.code == HttpURLConnection.HTTP_BAD_REQUEST) {
                val fallbackPayload = buildPayloadJson(base64Wav, includeOptionalConfig = false)
                val retry = executePost(endpoint, cleanKey, fallbackPayload)
                if (retry.code !in 200..299) {
                    return@withContext Result.failure(
                        RuntimeException(formatApiError(retry.code, retry.body, effectiveModel))
                    )
                }
                return@withContext Result.success(parseTranscriptionResponse(retry.body))
            }

            if (first.code !in 200..299) {
                return@withContext Result.failure(
                    RuntimeException(formatApiError(first.code, first.body, effectiveModel))
                )
            }

            Result.success(parseTranscriptionResponse(first.body))
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Result.failure(RuntimeException("Network error: ${e.message ?: "Unable to reach Gemini API."}"))
        }
    }

    suspend fun testConnection(
        apiKey: String,
        modelId: String = AppSettings.DEFAULT_MODEL_ID
    ): Pair<Boolean, String> = withContext(Dispatchers.IO) {
        val cleanKey = apiKey.trim()
        if (cleanKey.isEmpty()) {
            return@withContext false to "API key is empty. Paste your Google AI Studio key first."
        }

        val effectiveModel = modelId.trim().ifEmpty { AppSettings.DEFAULT_MODEL_ID }
        val encodedModel = URLEncoder.encode(effectiveModel, StandardCharsets.UTF_8.name())
        val endpoint = "$baseUrl/models/$encodedModel"

        try {
            val response = executeGet(endpoint, cleanKey)
            if (response.code in 200..299) {
                true to "Connected successfully to $effectiveModel."
            } else {
                false to formatApiError(response.code, response.body, effectiveModel)
            }
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            false to "Connection error: ${e.message ?: "Request failed."}"
        }
    }

    private fun executePost(urlString: String, apiKey: String, jsonBody: String): HttpResponse {
        val connection = (URL(urlString).openConnection() as HttpURLConnection).apply {
            requestMethod = "POST"
            connectTimeout = connectTimeoutMs
            readTimeout = readTimeoutMs
            doOutput = true
            setRequestProperty("Content-Type", "application/json; charset=UTF-8")
            setRequestProperty("x-goog-api-key", apiKey)
        }
        return try {
            connection.outputStream.use { os ->
                os.write(jsonBody.toByteArray(StandardCharsets.UTF_8))
            }
            val code = connection.responseCode
            val stream = if (code in 200..299) connection.inputStream else connection.errorStream
            HttpResponse(code, readStream(stream))
        } finally {
            connection.disconnect()
        }
    }

    private fun executeGet(urlString: String, apiKey: String): HttpResponse {
        val connection = (URL(urlString).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            connectTimeout = connectTimeoutMs
            readTimeout = readTimeoutMs
            setRequestProperty("x-goog-api-key", apiKey)
        }
        return try {
            val code = connection.responseCode
            val stream = if (code in 200..299) connection.inputStream else connection.errorStream
            HttpResponse(code, readStream(stream))
        } finally {
            connection.disconnect()
        }
    }

    private fun readStream(stream: InputStream?): String {
        if (stream == null) return ""
        return BufferedReader(InputStreamReader(stream, StandardCharsets.UTF_8)).use { it.readText() }
    }

    private data class HttpResponse(val code: Int, val body: String)

    companion object {
        const val DEFAULT_BASE_URL = "https://generativelanguage.googleapis.com/v1beta"
        const val SILENCE_TOKEN = "[SILENCE]"
        private const val DEFAULT_TIMEOUT_MS = 30_000

        internal fun buildPayloadJson(
            base64Wav: String,
            includeOptionalConfig: Boolean
        ): String {
            val inlineData = JSONObject()
                .put("mimeType", "audio/wav")
                .put("data", base64Wav)

            val part = JSONObject().put("inlineData", inlineData)
            val content = JSONObject()
                .put("role", "user")
                .put("parts", JSONArray().put(part))

            val root = JSONObject().put("contents", JSONArray().put(content))

            if (includeOptionalConfig) {
                val transcriptionConfig = JSONObject().put("mode", "smart")
                val generationConfig = JSONObject().put("audioTranscriptionConfig", transcriptionConfig)
                root.put("generationConfig", generationConfig)
            }

            return root.toString()
        }

        internal fun parseTranscriptionResponse(jsonBody: String): String {
            if (jsonBody.isBlank()) return ""

            return try {
                val root = JSONObject(jsonBody)
                val candidates = root.optJSONArray("candidates") ?: return ""
                if (candidates.length() == 0) return ""

                val firstCandidate = candidates.optJSONObject(0) ?: return ""
                val content = firstCandidate.optJSONObject("content") ?: return ""
                val parts = content.optJSONArray("parts") ?: return ""

                val sb = StringBuilder()
                for (i in 0 until parts.length()) {
                    val part = parts.optJSONObject(i) ?: continue
                    val text = part.optString("text", "")
                    if (text.isNotEmpty()) {
                        sb.append(text)
                    }
                }

                val result = sb.toString().trim()
                if (result.equals(SILENCE_TOKEN, ignoreCase = true)) "" else result
            } catch (_: Exception) {
                ""
            }
        }

        internal fun formatApiError(
            statusCode: Int,
            responseBody: String,
            modelId: String
        ): String {
            val apiMessage = extractApiMessage(responseBody)
            return when (statusCode) {
                401, 403 ->
                    "Invalid API key or insufficient permissions ($statusCode). ${apiMessage.orEmpty()}".trim()
                404 ->
                    "Model '$modelId' was not found (404). ${apiMessage.orEmpty()}".trim()
                429 ->
                    "Rate limit exceeded (429). Please wait a moment and try again. ${apiMessage.orEmpty()}".trim()
                else ->
                    "Gemini API error ($statusCode): ${apiMessage?.takeIf { it.isNotBlank() } ?: "Request failed."}"
            }
        }

        private fun extractApiMessage(body: String): String? {
            if (body.isBlank()) return null
            return try {
                val root = JSONObject(body)
                root.optJSONObject("error")?.optString("message")?.takeIf { it.isNotBlank() }
            } catch (_: Exception) {
                null
            }
        }
    }
}
