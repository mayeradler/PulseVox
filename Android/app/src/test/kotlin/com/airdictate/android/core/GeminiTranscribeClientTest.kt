package com.airdictate.android.core

import com.sun.net.httpserver.HttpServer
import kotlinx.coroutines.test.runTest
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetSocketAddress
import java.util.concurrent.atomic.AtomicInteger

class GeminiTranscribeClientTest {

    @Test
    fun buildPayloadJson_includesAndOmitsOptionalConfig() {
        val withConfig = JSONObject(GeminiTranscribeClient.buildPayloadJson("AAAA", includeOptionalConfig = true))
        val part = withConfig
            .getJSONArray("contents")
            .getJSONObject(0)
            .getJSONArray("parts")
            .getJSONObject(0)
            .getJSONObject("inlineData")

        assertEquals("audio/wav", part.getString("mimeType"))
        assertEquals("AAAA", part.getString("data"))
        assertEquals(
            "smart",
            withConfig.getJSONObject("generationConfig")
                .getJSONObject("audioTranscriptionConfig")
                .getString("mode")
        )

        val withoutConfig = JSONObject(GeminiTranscribeClient.buildPayloadJson("AAAA", includeOptionalConfig = false))
        assertFalse(withoutConfig.has("generationConfig"))
    }

    @Test
    fun parseTranscriptionResponse_extractsTextAndHandlesSilence() {
        val normalJson = """
            {
              "candidates": [{
                "content": {
                  "parts": [
                    { "text": "Hello " },
                    { "text": "world." }
                  ]
                }
              }]
            }
        """.trimIndent()
        assertEquals("Hello world.", GeminiTranscribeClient.parseTranscriptionResponse(normalJson))

        val silenceJson = """
            { "candidates": [{ "content": { "parts": [{ "text": "[SILENCE]" }] } }] }
        """.trimIndent()
        assertEquals("", GeminiTranscribeClient.parseTranscriptionResponse(silenceJson))
        assertEquals("", GeminiTranscribeClient.parseTranscriptionResponse(""))
    }

    @Test
    fun formatApiError_mapsCommonStatusCodes() {
        val body = """{"error":{"message":"Quota exceeded"}}"""
        assertTrue(GeminiTranscribeClient.formatApiError(401, body, "gemini-transcribe-1").contains("Invalid API key"))
        assertTrue(GeminiTranscribeClient.formatApiError(403, body, "gemini-transcribe-1").contains("403"))
        assertTrue(GeminiTranscribeClient.formatApiError(404, body, "gemini-transcribe-1").contains("not found"))
        assertTrue(GeminiTranscribeClient.formatApiError(429, body, "gemini-transcribe-1").contains("Rate limit"))
        assertTrue(GeminiTranscribeClient.formatApiError(500, body, "gemini-transcribe-1").contains("Quota exceeded"))
    }

    @Test
    fun transcribe_retriesOnceWithoutOptionalConfigOnHttp400() = runTest {
        val callCount = AtomicInteger(0)
        val receivedBodies = mutableListOf<String>()

        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/v1beta/models/gemini-transcribe-1:generateContent") { exchange ->
            val requestBody = exchange.requestBody.bufferedReader().use { it.readText() }
            synchronized(receivedBodies) { receivedBodies.add(requestBody) }

            val attempt = callCount.incrementAndGet()
            val (code, responseText) = if (attempt == 1) {
                400 to """{"error":{"message":"Unsupported field"}}"""
            } else {
                200 to """{"candidates":[{"content":{"parts":[{"text":"Retried OK"}]}}]}"""
            }
            val bytes = responseText.toByteArray(Charsets.UTF_8)
            exchange.sendResponseHeaders(code, bytes.size.toLong())
            exchange.responseBody.use { it.write(bytes) }
        }
        server.start()

        try {
            val client = GeminiTranscribeClient(baseUrl = "http://127.0.0.1:${server.address.port}/v1beta")
            val result = client.transcribe(byteArrayOf(1, 2, 3, 4), apiKey = "test-key")

            assertTrue(result.isSuccess)
            assertEquals("Retried OK", result.getOrNull())
            assertEquals(2, callCount.get())
            assertTrue(receivedBodies[0].contains("audioTranscriptionConfig"))
            assertFalse(receivedBodies[1].contains("audioTranscriptionConfig"))
        } finally {
            server.stop(0)
        }
    }
}
