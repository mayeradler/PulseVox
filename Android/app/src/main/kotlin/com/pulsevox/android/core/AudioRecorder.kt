package com.pulsevox.android.core

import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.atomic.AtomicBoolean

data class RecordedAudio(
    val wavBytes: ByteArray,
    val durationMs: Long,
    val peakRms: Float,
    val pcmByteCount: Long = wavBytes.size.toLong()
)

class AudioRecorder(
    private val sampleRate: Int = WavEncoder.DEFAULT_SAMPLE_RATE
) {
    private class RecordingSession(
        val record: AudioRecord,
        val recordWavBuffer: Boolean,
        val startTimeMs: Long
    ) {
        val pcmBuffer = ByteArrayOutputStream()
        val bufferLock = Any()
        val recordLock = Any()
        val released = AtomicBoolean(false)
        @Volatile
        var totalPcmBytes: Long = 0L
        @Volatile
        var peakRms: Float = 0f
        @Volatile
        var readJob: Job? = null
    }

    private val stateLock = Any()
    private val isRecordingFlag = AtomicBoolean(false)
    @Volatile
    private var activeSession: RecordingSession? = null

    val isRecording: Boolean
        get() = isRecordingFlag.get()

    @SuppressLint("MissingPermission")
    fun start(
        scope: CoroutineScope,
        recordWavBuffer: Boolean = true,
        maxDurationMs: Long = DEFAULT_MAX_DURATION_MS,
        onPcmChunk: ((ByteArray) -> Unit)? = null,
        onMaxDurationReached: (() -> Unit)? = null,
        onAmplitude: (Float) -> Unit
    ): Boolean {
        synchronized(stateLock) {
            if (isRecordingFlag.get()) return true

            val minBufSize = AudioRecord.getMinBufferSize(
                sampleRate,
                AudioFormat.CHANNEL_IN_MONO,
                AudioFormat.ENCODING_PCM_16BIT
            )
            if (minBufSize <= 0) return false

            val bufferSize = maxOf(minBufSize * 2, sampleRate / 5 * 2)
            val record = createAudioRecord(bufferSize) ?: return false
            val session = RecordingSession(
                record = record,
                recordWavBuffer = recordWavBuffer,
                startTimeMs = System.currentTimeMillis()
            )
            activeSession = session

            return try {
                record.startRecording()
                if (record.recordingState != AudioRecord.RECORDSTATE_RECORDING) {
                    activeSession = null
                    releaseSessionRecord(session)
                    return false
                }

                isRecordingFlag.set(true)
                session.readJob = scope.launch(Dispatchers.IO) {
                    val shortBuf = ShortArray(READ_CHUNK_SAMPLES)
                    val byteBuf = ByteArray(READ_CHUNK_SAMPLES * 2)

                    var hitMaxDuration = false
                    try {
                        while (isActive && isRecordingFlag.get() && activeSession === session) {
                            if (System.currentTimeMillis() - session.startTimeMs >= maxDurationMs) {
                                hitMaxDuration = true
                                break
                            }
                            val readCount = record.read(shortBuf, 0, shortBuf.size)
                            if (!isActive || !isRecordingFlag.get() || activeSession !== session) {
                                break
                            }
                            if (readCount > 0) {
                                val rms = WavEncoder.computeNormalizedRms(shortBuf, readCount)
                                if (rms > session.peakRms) session.peakRms = rms
                                onAmplitude(rms)

                                val bb = ByteBuffer.wrap(byteBuf).order(ByteOrder.LITTLE_ENDIAN)
                                bb.clear()
                                for (i in 0 until readCount) {
                                    bb.putShort(shortBuf[i])
                                }
                                val byteCount = readCount * 2
                                session.totalPcmBytes += byteCount
                                if (session.recordWavBuffer) {
                                    synchronized(session.bufferLock) {
                                        session.pcmBuffer.write(byteBuf, 0, byteCount)
                                    }
                                }
                                if (onPcmChunk != null) {
                                    onPcmChunk(byteBuf.copyOf(byteCount))
                                }
                            }
                        }
                    } finally {
                        releaseSessionRecord(session)
                    }
                    if (hitMaxDuration && isRecordingFlag.get() && activeSession === session) {
                        onMaxDurationReached?.invoke()
                    }
                }
                true
            } catch (_: Exception) {
                isRecordingFlag.set(false)
                if (activeSession === session) {
                    activeSession = null
                }
                releaseSessionRecord(session)
                false
            }
        }
    }

    suspend fun stopAndGetWav(): RecordedAudio {
        val session: RecordingSession?
        synchronized(stateLock) {
            isRecordingFlag.set(false)
            session = activeSession
            activeSession = null
        }

        if (session == null) {
            return RecordedAudio(ByteArray(0), 0L, 0f, 0L)
        }

        withContext(Dispatchers.IO) {
            stopSessionRecord(session)
            val job = session.readJob
            if (job != null) {
                job.join()
            } else {
                releaseSessionRecord(session)
            }
        }

        val pcmBytes = synchronized(session.bufferLock) {
            val out = if (session.recordWavBuffer) session.pcmBuffer.toByteArray() else ByteArray(0)
            session.pcmBuffer.reset()
            out
        }
        val durationMs = (System.currentTimeMillis() - session.startTimeMs).coerceAtLeast(0L)
        val wavBytes = if (session.recordWavBuffer && pcmBytes.isNotEmpty()) {
            WavEncoder.encodePcm16MonoToWav(pcmBytes, sampleRate)
        } else {
            ByteArray(0)
        }
        return RecordedAudio(
            wavBytes = wavBytes,
            durationMs = durationMs,
            peakRms = session.peakRms,
            pcmByteCount = session.totalPcmBytes
        )
    }

    fun cancel() {
        val session: RecordingSession?
        synchronized(stateLock) {
            isRecordingFlag.set(false)
            session = activeSession
            activeSession = null
        }

        if (session == null) return

        val job = session.readJob
        if (job != null) {
            job.cancel()
        } else {
            releaseSessionRecord(session)
        }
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

    private fun stopRecordOnly(record: AudioRecord) {
        try {
            if (record.recordingState == AudioRecord.RECORDSTATE_RECORDING) {
                record.stop()
            }
        } catch (_: Exception) {
            // Ignore stop failures when tearing down
        }
    }

    private fun stopSessionRecord(session: RecordingSession) {
        synchronized(session.recordLock) {
            if (!session.released.get()) {
                stopRecordOnly(session.record)
            }
        }
    }

    private fun releaseSessionRecord(session: RecordingSession) {
        synchronized(session.recordLock) {
            if (!session.released.compareAndSet(false, true)) return
            stopRecordOnly(session.record)
            try {
                session.record.release()
            } catch (_: Exception) {
                // Ignore release failures when tearing down
            }
        }
    }

    companion object {
        const val SAMPLE_RATE = WavEncoder.DEFAULT_SAMPLE_RATE
        const val DEFAULT_MAX_DURATION_MS = 5 * 60 * 1000L // 5 minutes
        private const val READ_CHUNK_SAMPLES = 512 // ~32 ms at 16 kHz
    }
}
