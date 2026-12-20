package com.airdictate.android.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.sin

class WavEncoderTest {

    @Test
    fun encodePcm16MonoToWav_writesValidRiffHeaderAndPayload() {
        val pcm = ByteArray(320) { (it % 127).toByte() }
        val wav = WavEncoder.encodePcm16MonoToWav(pcm, sampleRate = 16_000)

        assertEquals(44 + pcm.size, wav.size)
        assertEquals("RIFF", String(wav, 0, 4, Charsets.US_ASCII))
        assertEquals("WAVE", String(wav, 8, 4, Charsets.US_ASCII))
        assertEquals("fmt ", String(wav, 12, 4, Charsets.US_ASCII))
        assertEquals("data", String(wav, 36, 4, Charsets.US_ASCII))

        val bb = ByteBuffer.wrap(wav).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(36 + pcm.size, bb.getInt(4))
        assertEquals(16, bb.getInt(16)) // PCM sub-chunk size
        assertEquals(1.toShort(), bb.getShort(20)) // Audio format = PCM
        assertEquals(1.toShort(), bb.getShort(22)) // Mono
        assertEquals(16_000, bb.getInt(24)) // Sample rate
        assertEquals(32_000, bb.getInt(28)) // Byte rate
        assertEquals(2.toShort(), bb.getShort(32)) // Block align
        assertEquals(16.toShort(), bb.getShort(34)) // Bits per sample
        assertEquals(pcm.size, bb.getInt(40)) // Data size
    }

    @Test
    fun computeNormalizedRms_handlesSilenceAndTone() {
        val silence = ShortArray(160)
        assertEquals(0f, WavEncoder.computeNormalizedRms(silence, silence.size), 0.0001f)

        val tone = ShortArray(160) { i ->
            (sin(2.0 * PI * i / 40.0) * 16_000).toInt().toShort()
        }
        val rms = WavEncoder.computeNormalizedRms(tone, tone.size)
        assertTrue("Expected positive RMS for sine wave, got $rms", rms > 0.2f && rms <= 1.0f)
    }
}
