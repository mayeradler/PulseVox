package com.airdictate.android.core

import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.atomic.AtomicBoolean

data class RecordedAudio(
    val wavBytes: ByteArray,
    val durationMs: Long,
    val peakRms: Float
)

class AudioRecorder(
    private val sampleRate: Int = WavEncoder.DEFAULT_SAMPLE_RATE
) {
    private val isRecordingFlag = AtomicBoolean(false)
    private var audioRecord: AudioRecord? = null
    private var readJob: Job? = null
    private val pcmBuffer = ByteArrayOutputStream()
    private val bufferLock = Any()
    private var startTimeMs: Long = 0L
    @Volatile
    private var peakRms: Float = 0f

    val isRecording: Boolean
        get() = isRecordingFlag.get()

    @SuppressLint("MissingPermission")
    fun start(
        scope: CoroutineScope,
        onAmplitude: (Float) -> Unit
    ): Boolean {
        if (isRecordingFlag.get()) return true

        val minBufSize = AudioRecord.getMinBufferSize(
            sampleRate,
            AudioFormat.CHANNEL_IN_MONO,
            AudioFormat.ENCODING_PCM_16BIT
        )
        if (minBufSize <= 0) return false

        val bufferSize = maxOf(minBufSize * 2, sampleRate / 5 * 2)
        val record = createAudioRecord(bufferSize) ?: return false

        synchronized(bufferLock) {
            pcmBuffer.reset()
        }
        peakRms = 0f
        startTimeMs = System.currentTimeMillis()
        audioRecord = record

        return try {
            record.startRecording()
            if (record.recordingState != AudioRecord.RECORDSTATE_RECORDING) {
                releaseRecord(record)
                audioRecord = null
                return false
            }

            isRecordingFlag.set(true)
            readJob = scope.launch(Dispatchers.IO) {
                val shortBuf = ShortArray(READ_CHUNK_SAMPLES)
                val byteBuf = ByteArray(READ_CHUNK_SAMPLES * 2)

                while (isActive && isRecordingFlag.get()) {
                    val readCount = record.read(shortBuf, 0, shortBuf.size)
                    if (readCount > 0) {
                        val rms = WavEncoder.computeNormalizedRms(shortBuf, readCount)
                        if (rms > peakRms) peakRms = rms
                        onAmplitude(rms)

                        val bb = ByteBuffer.wrap(byteBuf).order(ByteOrder.LITTLE_ENDIAN)
                        bb.clear()
                        for (i in 0 until readCount) {
                            bb.putShort(shortBuf[i])
                        }
                        synchronized(bufferLock) {
                            pcmBuffer.write(byteBuf, 0, readCount * 2)
                        }
                    }
                }
            }
            true
        } catch (_: Exception) {
            isRecordingFlag.set(false)
            releaseRecord(record)
            audioRecord = null
            false
        }
    }

    suspend fun stopAndGetWav(): RecordedAudio {
        isRecordingFlag.set(false)
        val record = audioRecord
        audioRecord = null

        val job = readJob
        readJob = null
        releaseRecord(record)
        job?.join()

        val pcmBytes = synchronized(bufferLock) {
            val out = pcmBuffer.toByteArray()
            pcmBuffer.reset()
            out
        }
        val durationMs = (System.currentTimeMillis() - startTimeMs).coerceAtLeast(0L)
        val wavBytes = if (pcmBytes.isNotEmpty()) {
            WavEncoder.encodePcm16MonoToWav(pcmBytes, sampleRate)
        } else {
            ByteArray(0)
        }
        return RecordedAudio(
            wavBytes = wavBytes,
            durationMs = durationMs,
            peakRms = peakRms
        )
    }

    fun cancel() {
        isRecordingFlag.set(false)
        val job = readJob
        readJob = null
        job?.cancel()
        val record = audioRecord
        audioRecord = null
        releaseRecord(record)
        synchronized(bufferLock) {
            pcmBuffer.reset()
        }
        peakRms = 0f
    }

    @SuppressLint("MissingPermission")
    private fun createAudioRecord(bufferSize: Int): AudioRecord? {
        val sources = intArrayOf(
            MediaRecorder.AudioSource.VOICE_RECOGNITION,
            MediaRecorder.AudioSource.MIC
        )
        for (source in sources) {
            val candidate = try {
                AudioRecord(
                    source,
                    sampleRate,
                    AudioFormat.CHANNEL_IN_MONO,
                    AudioFormat.ENCODING_PCM_16BIT,
                    bufferSize
                )
            } catch (_: Exception) {
                null
            }
            if (candidate != null && candidate.state == AudioRecord.STATE_INITIALIZED) {
                return candidate
            }
            candidate?.release()
        }
        return null
    }

    private fun releaseRecord(record: AudioRecord?) {
        if (record == null) return
        try {
            if (record.recordingState == AudioRecord.RECORDSTATE_RECORDING) {
                record.stop()
            }
        } catch (_: Exception) {
            // Ignore stop failures when tearing down
        }
        try {
            record.release()
        } catch (_: Exception) {
            // Ignore release failures when tearing down
        }
    }

    companion object {
        private const val READ_CHUNK_SAMPLES = 512 // ~32 ms at 16 kHz
    }
}
