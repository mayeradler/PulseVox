package com.pulsevox.android.core

import kotlinx.coroutines.test.runTest
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Base64

class GeminiLiveClientTest {

    @Test
    fun buildSetupPayloadIncludesModelTextModalityAndSmartMode() {
        val json = GeminiLiveSession.buildSetupPayload("gemini-transcribe-live-1")
        val setup = JSONObject(json).getJSONObject("setup")

        assertEquals("models/gemini-transcribe-live-1", setup.getString("model"))
        assertEquals(
            "TEXT",
            setup.getJSONObject("generationConfig")
                .getJSONArray("responseModalities")
                .getString(0)
        )

        val tx = setup.getJSONObject("inputAudioTranscription")
        assertEquals("SMART", tx.getString("mode"))
        assertFalse(tx.has("customVocabulary"))

        // Already-prefixed model ID must not be double-prefixed.
        val prefixed = GeminiLiveSession.buildSetupPayload("models/gemini-transcribe-live-1")
        assertEquals(
            "models/gemini-transcribe-live-1",
            JSONObject(prefixed).getJSONObject("setup").getString("model")
        )
    }

    @Test
    fun buildAudioChunkPayloadUsesPcm16kMimeTypeAndBase64() {
        val pcm = byteArrayOf(0x01, 0x02, 0x03, 0x04)
        val json = GeminiLiveSession.buildAudioChunkPayload(pcm)

        val chunk = JSONObject(json)
            .getJSONObject("realtimeInput")
            .getJSONArray("mediaChunks")
            .getJSONObject(0)

        assertEquals("audio/pcm;rate=16000", chunk.getString("mimeType"))
        assertEquals(Base64.getEncoder().encodeToString(pcm), chunk.getString("data"))
    }

    @Test
    fun buildAudioStreamEndPayloadMatchesProtocol() {
        val json = GeminiLiveSession.buildAudioStreamEndPayload()
        assertTrue(
            JSONObject(json)
                .getJSONObject("realtimeInput")
                .getBoolean("audioStreamEnd")
        )
    }

    @Test
    fun parseServerMessageExtractsFinalInterimAndTurnComplete() {
        val json = """
            {
              "serverContent": {
                "inputTranscription": { "text": "Hello world" },
                "interimInputTranscription": { "text": "Hello world how" },
                "turnComplete": true
              }
            }
        """.trimIndent()

        val parsed = GeminiLiveSession.parseServerMessage(json)
        assertFalse(parsed.setupComplete)
        assertEquals("Hello world", parsed.finalText)
        assertEquals("Hello world how", parsed.interimText)
        assertTrue(parsed.turnComplete)
        assertNull(parsed.errorMessage)
    }

    @Test
    fun parseServerMessageHandlesSetupCompleteAndErrors() {
        val setup = GeminiLiveSession.parseServerMessage("""{"setupComplete":{}}""")
        assertTrue(setup.setupComplete)
        assertNull(setup.errorMessage)

        val err = GeminiLiveSession.parseServerMessage("""{"error":{"message":"Quota exceeded"}}""")
        assertEquals("Quota exceeded", err.errorMessage)
        assertTrue(err.turnComplete)
    }

    @Test
    fun mergeFinalizedTranscriptDeduplicatesRevisionsAndPunctuation() {
        assertEquals("Hello", GeminiLiveSession.mergeFinalizedTranscript("", "Hello"))
        assertEquals("Hello, world.", GeminiLiveSession.mergeFinalizedTranscript("hello world", "Hello, world."))
        assertEquals("Hello, world! Next.", GeminiLiveSession.mergeFinalizedTranscript("hello world", "Hello, world! Next."))
        assertEquals("Hello, world!", GeminiLiveSession.mergeFinalizedTranscript("Hello, world!", "hello world"))

        // Exact real-world regression: prepended opening word must replace, not duplicate.
        assertEquals(
            "This is me trying again. I guess that's slightly better.",
            GeminiLiveSession.mergeFinalizedTranscript(
                "is me trying again.",
                "This is me trying again. I guess that's slightly better."
            )
        )

        // Cumulative sequence must never snowball.
        var acc = ""
        acc = GeminiLiveSession.mergeFinalizedTranscript(acc, "is me trying again.")
        acc = GeminiLiveSession.mergeFinalizedTranscript(acc, "This is me trying again. I guess that's slightly better.")
        acc = GeminiLiveSession.mergeFinalizedTranscript(acc, "This is me trying again. I guess that's slightly better. But one thing I want to do.")
        assertEquals("This is me trying again. I guess that's slightly better. But one thing I want to do.", acc)
    }

    @Test
    fun handleServerMessageReplacesInterimAndIgnoresDuplicateModelTurn() = runTest {
        val session = GeminiLiveSession()
        val updates = mutableListOf<String>()
        session.onTranscriptUpdatedCallback = { updates.add(it) }

        session.handleServerMessage("""{"serverContent":{"interimInputTranscription":{"text":"testing one"}}}""")
        session.handleServerMessage("""{"serverContent":{"interimInputTranscription":{"text":"testing one two"}}}""")
        session.handleServerMessage("""{"serverContent":{"inputTranscription":{"text":"Testing, one, two."}}}""")
        // ModelTurn echo should NOT duplicate the transcript.
        session.handleServerMessage("""{"serverContent":{"modelTurn":{"parts":[{"text":"Testing, one, two."}]}}}""")

        assertEquals(3, updates.size)
        assertEquals("testing one", updates[0])
        assertEquals("testing one two", updates[1])
        assertEquals("Testing, one, two.", updates[2])

        val finalResult = session.finish()
        assertTrue(finalResult.isSuccess)
        assertEquals("Testing, one, two.", finalResult.getOrNull())
    }

    @Test
    fun handleServerMessageErrorCausesFinishToFail() = runTest {
        val session = GeminiLiveSession()
        session.handleServerMessage("""{"error":{"message":"API key not valid"}}""")

        val finalResult = session.finish()
        assertTrue(finalResult.isFailure)
        assertEquals("API key not valid", finalResult.exceptionOrNull()?.message)
    }

    @Test
    fun midSessionTurnCompleteBeforeAudioStreamEndDoesNotEndDrain() = runTest {
        val session = GeminiLiveSession()
        session.handleServerMessage("""{"serverContent":{"inputTranscription":{"text":"First sentence."},"turnComplete":true}}""")

        assertFalse(session.isTurnCompleteSignaled())

        session.handleServerMessage("""{"serverContent":{"inputTranscription":{"text":"First sentence. Second sentence."}}}""")
        val finalResult = session.finish()
        assertTrue(finalResult.isSuccess)
        assertEquals("First sentence. Second sentence.", finalResult.getOrNull())
    }
}
