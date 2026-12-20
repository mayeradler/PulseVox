package com.airdictate.android.core

import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.sqrt

object WavEncoder {
    const val DEFAULT_SAMPLE_RATE = 16_000
    const val CHANNELS = 1
    const val BITS_PER_SAMPLE = 16
    const val HEADER_SIZE_BYTES = 44

    fun encodePcm16MonoToWav(
        pcmBytes: ByteArray,
        sampleRate: Int = DEFAULT_SAMPLE_RATE
    ): ByteArray {
        val dataSize = pcmBytes.size
        val byteRate = sampleRate * CHANNELS * (BITS_PER_SAMPLE / 8)
        val blockAlign = (CHANNELS * (BITS_PER_SAMPLE / 8)).toShort()
        val riffChunkSize = 36 + dataSize

        val buffer = ByteBuffer.allocate(HEADER_SIZE_BYTES + dataSize).order(ByteOrder.LITTLE_ENDIAN)
        buffer.put('R'.code.toByte())
        buffer.put('I'.code.toByte())
        buffer.put('F'.code.toByte())
        buffer.put('F'.code.toByte())
        buffer.putInt(riffChunkSize)
        buffer.put('W'.code.toByte())
        buffer.put('A'.code.toByte())
        buffer.put('V'.code.toByte())
        buffer.put('E'.code.toByte())

        // fmt sub-chunk
        buffer.put('f'.code.toByte())
        buffer.put('m'.code.toByte())
        buffer.put('t'.code.toByte())
        buffer.put(' '.code.toByte())
        buffer.putInt(16) // PCM sub-chunk size
        buffer.putShort(1) // AudioFormat 1 = PCM
        buffer.putShort(CHANNELS.toShort())
        buffer.putInt(sampleRate)
        buffer.putInt(byteRate)
        buffer.putShort(blockAlign)
        buffer.putShort(BITS_PER_SAMPLE.toShort())

        // data sub-chunk
        buffer.put('d'.code.toByte())
        buffer.put('a'.code.toByte())
        buffer.put('t'.code.toByte())
        buffer.put('a'.code.toByte())
        buffer.putInt(dataSize)
        buffer.put(pcmBytes)

        return buffer.array()
    }

    fun computeNormalizedRms(samples: ShortArray, count: Int): Float {
        if (count <= 0) return 0f
        var sumSquares = 0.0
        val safeCount = count.coerceAtMost(samples.size)
        for (i in 0 until safeCount) {
            val normalized = samples[i] / 32768.0
            sumSquares += normalized * normalized
        }
        val rms = sqrt(sumSquares / safeCount).toFloat()
        // Boost quiet speech slightly for a responsive waveform visual.
        return (rms * 4.5f).coerceIn(0f, 1f)
    }
}
