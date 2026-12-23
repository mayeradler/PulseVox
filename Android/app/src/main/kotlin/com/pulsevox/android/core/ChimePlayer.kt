package com.pulsevox.android.core

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.PI
import kotlin.math.sin

class ChimePlayer {
    fun playStart(scope: CoroutineScope, volumePercent: Int) {
        playTone(scope, volumePercent, startHz = 520.0, endHz = 740.0, durationMs = 95)
    }

    fun playStop(scope: CoroutineScope, volumePercent: Int) {
        playTone(scope, volumePercent, startHz = 680.0, endHz = 460.0, durationMs = 90)
    }

    fun playError(scope: CoroutineScope, volumePercent: Int) {
        playTone(scope, volumePercent, startHz = 320.0, endHz = 220.0, durationMs = 130)
    }

    private fun playTone(
        scope: CoroutineScope,
        volumePercent: Int,
        startHz: Double,
        endHz: Double,
        durationMs: Int
    ) {
        val clamped = volumePercent.coerceIn(0, 100)
        if (clamped == 0) return

        scope.launch(Dispatchers.IO) {
            try {
                val sampleRate = 44_100
                val sampleCount = (sampleRate * durationMs) / 1000
                val pcm = ShortArray(sampleCount)
                val maxAmp = 0.22 * (clamped / 100.0)
                var phase = 0.0

                for (i in 0 until sampleCount) {
                    val t = i.toDouble() / sampleCount
                    val freq = startHz + (endHz - startHz) * t
                    // Smooth sine fade in/out envelope
                    val env = sin(PI * t)
                    phase += (2.0 * PI * freq) / sampleRate
                    val sample = sin(phase) * maxAmp * env
                    pcm[i] = (sample * Short.MAX_VALUE).toInt().coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()
                }

                val byteSize = pcm.size * 2
                val track = AudioTrack.Builder()
                    .setAudioAttributes(
                        AudioAttributes.Builder()
                            .setUsage(AudioAttributes.USAGE_MEDIA)
                            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                            .build()
                    )
                    .setAudioFormat(
                        AudioFormat.Builder()
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setSampleRate(sampleRate)
                            .setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
                            .build()
                    )
                    .setBufferSizeInBytes(byteSize)
                    .setTransferMode(AudioTrack.MODE_STATIC)
                    .build()

                try {
                    track.write(pcm, 0, pcm.size)
                    track.play()
                    delay(durationMs.toLong() + 60L)
                } finally {
                    runCatching { track.stop() }
                    runCatching { track.release() }
                }
            } catch (e: CancellationException) {
                throw e
            } catch (_: Exception) {
                // Keep chimes completely failure-safe
            }
        }
    }
}
