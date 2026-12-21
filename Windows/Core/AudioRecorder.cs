using System.Diagnostics;
using System.IO;
using NAudio.Wave;

namespace PulseVox.Core;

internal sealed class PcmRingBuffer
{
    private readonly byte[] _buffer;
    private int _writePos;
    private int _count;

    public int Capacity => _buffer.Length;
    public int Count => _count;

    public PcmRingBuffer(int capacityBytes)
    {
        if (capacityBytes <= 0 || capacityBytes % 2 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacityBytes), "Capacity must be a positive even number of bytes.");
        }

        _buffer = new byte[capacityBytes];
    }

    public void Write(byte[] src, int offset, int count)
    {
        if (count <= 0)
        {
            return;
        }

        if (count >= _buffer.Length)
        {
            int start = offset + (count - _buffer.Length);
            Buffer.BlockCopy(src, start, _buffer, 0, _buffer.Length);
            _writePos = 0;
            _count = _buffer.Length;
            return;
        }

        int firstPart = Math.Min(count, _buffer.Length - _writePos);
        Buffer.BlockCopy(src, offset, _buffer, _writePos, firstPart);

        int remaining = count - firstPart;
        if (remaining > 0)
        {
            Buffer.BlockCopy(src, offset + firstPart, _buffer, 0, remaining);
        }

        _writePos = (_writePos + count) % _buffer.Length;
        _count = Math.Min(_buffer.Length, _count + count);
    }

    public byte[] ToArray()
    {
        if (_count == 0)
        {
            return Array.Empty<byte>();
        }

        var result = new byte[_count];
        int start = (_writePos - _count + _buffer.Length) % _buffer.Length;
        int firstPart = Math.Min(_count, _buffer.Length - start);
        Buffer.BlockCopy(_buffer, start, result, 0, firstPart);

        int remaining = _count - firstPart;
        if (remaining > 0)
        {
            Buffer.BlockCopy(_buffer, 0, result, firstPart, remaining);
        }

        return result;
    }

    public void Clear()
    {
        _writePos = 0;
        _count = 0;
    }
}

internal sealed class AudioRecorder : IAudioRecorder
{
    public const int SampleRate = 16000;
    public const int BitsPerSample = 16;
    public const int Channels = 1;
    public const int PreRollBufferMs = 120;
    public const int PreRollCapacityBytes = SampleRate * (BitsPerSample / 8) * Channels * PreRollBufferMs / 1000; // 3840 bytes
    public const int TailBufferMs = 200;
    public const double MinDurationMs = 300.0;
    public const float SilenceRmsThreshold = 0.008f;

    private readonly object _sync = new();
    private readonly PcmRingBuffer _preRollBuffer = new(PreRollCapacityBytes);

    private WaveInEvent? _waveIn;
    private int _openDeviceNumber = int.MinValue;
    private bool _keepWarm;
    private int _warmDeviceNumber = -1;

    private MemoryStream? _wavStream;
    private WaveFileWriter? _wavWriter;
    private Stopwatch? _stopwatch;
    private float _peakRms;
    private float _smoothedLevel;
    private bool _isRecording;

    private WaveInEvent? _micTestWaveIn;
    private Action<float>? _micTestCallback;
    private float _micTestSmoothed;
    private bool _isMicTesting;

    public event Action<float>? LevelChanged;
    public event Action<byte[]>? PcmChunkAvailable;

    public bool IsRecording
    {
        get
        {
            lock (_sync)
            {
                return _isRecording;
            }
        }
    }

    public static bool EvaluateIsSilence(TimeSpan duration, float peakRms, bool checkMinDuration = true)
    {
        if (checkMinDuration && duration.TotalMilliseconds < MinDurationMs)
        {
            return true;
        }

        return peakRms < SilenceRmsThreshold;
    }

    public IReadOnlyList<AudioDeviceInfo> GetInputDevices()
    {
        var devices = new List<AudioDeviceInfo>
        {
            new(-1, "Default Input Device")
        };

        try
        {
            int count = WaveInEvent.DeviceCount;
            for (int i = 0; i < count; i++)
            {
                var caps = WaveInEvent.GetCapabilities(i);
                devices.Add(new AudioDeviceInfo(i, caps.ProductName));
            }
        }
        catch
        {
            // Return default entry if enumeration fails.
        }

        return devices;
    }

    public void SetPreWarm(bool enabled, int deviceNumber)
    {
        lock (_sync)
        {
            _keepWarm = enabled;
            _warmDeviceNumber = deviceNumber;

            if (_isRecording || _isMicTesting)
            {
                return;
            }

            if (enabled)
            {
                if (_waveIn is not null && _openDeviceNumber == deviceNumber)
                {
                    return;
                }

                DisposeWaveInLocked();
                _preRollBuffer.Clear();
                OpenWaveInLocked(deviceNumber);
            }
            else
            {
                DisposeWaveInLocked();
                _preRollBuffer.Clear();
            }
        }
    }

    public void StartRecording(int deviceNumber)
    {
        StopMicTest();

        byte[]? preRollToEmit = null;
        lock (_sync)
        {
            FinalizeWriterLocked();

            _wavStream = new MemoryStream();
            var format = new WaveFormat(SampleRate, BitsPerSample, Channels);
            _wavWriter = new WaveFileWriter(_wavStream, format);
            _peakRms = 0f;
            _smoothedLevel = 0f;

            bool reusingWarm = _waveIn is not null && _openDeviceNumber == deviceNumber;
            if (reusingWarm)
            {
                byte[] preRoll = _preRollBuffer.ToArray();
                _preRollBuffer.Clear();

                if (preRoll.Length > 0)
                {
                    _wavWriter.Write(preRoll, 0, preRoll.Length);
                    preRollToEmit = preRoll;
                    float preRollRms = CalculateRms(preRoll, preRoll.Length);
                    if (preRollRms > _peakRms)
                    {
                        _peakRms = preRollRms;
                    }
                }
            }
            else
            {
                DisposeWaveInLocked();
                _preRollBuffer.Clear();
            }

            _stopwatch = Stopwatch.StartNew();
            _isRecording = true;

            if (!reusingWarm)
            {
                OpenWaveInLocked(deviceNumber);
            }
        }

        if (preRollToEmit is { Length: > 0 })
        {
            PcmChunkAvailable?.Invoke(preRollToEmit);
        }
    }

    public async Task<RecordedAudio> StopRecordingAsync(bool applyTailBuffer, CancellationToken ct = default)
    {
        if (applyTailBuffer)
        {
            try
            {
                await Task.Delay(TailBufferMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Proceed to stop and clean up even if canceled.
            }
        }

        byte[] wavBytes;
        TimeSpan duration;
        float peakRms;

        lock (_sync)
        {
            if (!_isRecording && _wavStream is null)
            {
                return new RecordedAudio(Array.Empty<byte>(), TimeSpan.Zero, 0f, true);
            }

            _isRecording = false;
            _stopwatch?.Stop();
            duration = _stopwatch?.Elapsed ?? TimeSpan.Zero;
            peakRms = _peakRms;

            bool keepAlive = _keepWarm && _waveIn is not null && _openDeviceNumber == _warmDeviceNumber;
            if (!keepAlive)
            {
                DisposeWaveInLocked();
            }

            _preRollBuffer.Clear();
            wavBytes = FinalizeWriterAndGetBytesLocked();
        }

        bool isSilence = wavBytes.Length <= 44 || EvaluateIsSilence(duration, peakRms, checkMinDuration: applyTailBuffer);
        return new RecordedAudio(wavBytes, duration, peakRms, isSilence);
    }

    public void CancelRecording()
    {
        lock (_sync)
        {
            _isRecording = false;
            _stopwatch?.Stop();
            _stopwatch = null;

            bool keepAlive = _keepWarm && _waveIn is not null && _openDeviceNumber == _warmDeviceNumber;
            if (!keepAlive)
            {
                DisposeWaveInLocked();
            }

            _preRollBuffer.Clear();
            FinalizeWriterLocked();
        }
    }

    public void StartMicTest(int deviceNumber, Action<float> onLevel)
    {
        ArgumentNullException.ThrowIfNull(onLevel);
        StopMicTest();

        lock (_sync)
        {
            if (_isRecording)
            {
                return;
            }

            // Release any warm capture stream before opening mic test.
            DisposeWaveInLocked();
            _preRollBuffer.Clear();

            _isMicTesting = true;
            _micTestCallback = onLevel;
            _micTestSmoothed = 0f;
            _micTestWaveIn = new WaveInEvent
            {
                DeviceNumber = deviceNumber,
                WaveFormat = new WaveFormat(SampleRate, BitsPerSample, Channels),
                BufferMilliseconds = 20
            };
            _micTestWaveIn.DataAvailable += OnMicTestDataAvailable;
            _micTestWaveIn.StartRecording();
        }
    }

    public void StopMicTest()
    {
        bool shouldRestoreWarm;
        int warmDevice;

        lock (_sync)
        {
            if (_micTestWaveIn is not null)
            {
                _micTestWaveIn.DataAvailable -= OnMicTestDataAvailable;
                try
                {
                    _micTestWaveIn.StopRecording();
                }
                catch
                {
                }
                _micTestWaveIn.Dispose();
                _micTestWaveIn = null;
            }

            _micTestCallback = null;
            _micTestSmoothed = 0f;
            _isMicTesting = false;

            shouldRestoreWarm = _keepWarm && !_isRecording;
            warmDevice = _warmDeviceNumber;
        }

        if (shouldRestoreWarm)
        {
            try
            {
                SetPreWarm(true, warmDevice);
            }
            catch
            {
                // Ignore if device is unavailable after mic test.
            }
        }
    }

    private void OpenWaveInLocked(int deviceNumber)
    {
        var format = new WaveFormat(SampleRate, BitsPerSample, Channels);
        var waveIn = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = format,
            BufferMilliseconds = 20
        };
        waveIn.DataAvailable += OnDataAvailable;
        waveIn.RecordingStopped += OnRecordingStopped;

        _waveIn = waveIn;
        _openDeviceNumber = deviceNumber;
        waveIn.StartRecording();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0)
        {
            return;
        }

        float normalizedLevel;
        bool emitLevel = false;
        byte[]? pcmChunk = null;
        bool wantChunk = PcmChunkAvailable is not null;

        lock (_sync)
        {
            if (!_isRecording || _wavWriter is null)
            {
                if (_keepWarm && !_isMicTesting)
                {
                    _preRollBuffer.Write(e.Buffer, 0, e.BytesRecorded);
                }
                return;
            }

            float rms = CalculateRms(e.Buffer, e.BytesRecorded);
            _wavWriter.Write(e.Buffer, 0, e.BytesRecorded);
            if (wantChunk)
            {
                pcmChunk = new byte[e.BytesRecorded];
                Buffer.BlockCopy(e.Buffer, 0, pcmChunk, 0, e.BytesRecorded);
            }
            if (rms > _peakRms)
            {
                _peakRms = rms;
            }

            float target = Math.Clamp(rms * 5.0f, 0f, 1f);
            _smoothedLevel = (_smoothedLevel * 0.65f) + (target * 0.35f);
            normalizedLevel = _smoothedLevel;
            emitLevel = true;
        }

        if (pcmChunk is not null)
        {
            PcmChunkAvailable?.Invoke(pcmChunk);
        }

        if (emitLevel)
        {
            LevelChanged?.Invoke(normalizedLevel);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_sync)
        {
            if (ReferenceEquals(sender, _waveIn) && !_isRecording)
            {
                DisposeWaveInLocked();
                _preRollBuffer.Clear();
            }
        }
    }

    private void OnMicTestDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0)
        {
            return;
        }

        float rms = CalculateRms(e.Buffer, e.BytesRecorded);
        Action<float>? callback;
        float level;

        lock (_sync)
        {
            callback = _micTestCallback;
            float target = Math.Clamp(rms * 5.0f, 0f, 1f);
            _micTestSmoothed = (_micTestSmoothed * 0.65f) + (target * 0.35f);
            level = _micTestSmoothed;
        }

        callback?.Invoke(level);
    }

    private static float CalculateRms(byte[] buffer, int bytesRecorded)
    {
        int sampleCount = bytesRecorded / 2;
        if (sampleCount == 0)
        {
            return 0f;
        }

        double sumSquares = 0;
        for (int i = 0; i < bytesRecorded - 1; i += 2)
        {
            short sample = (short)(buffer[i] | (buffer[i + 1] << 8));
            double normalized = sample / 32768.0;
            sumSquares += normalized * normalized;
        }

        return (float)Math.Sqrt(sumSquares / sampleCount);
    }

    private byte[] FinalizeWriterAndGetBytesLocked()
    {
        if (_wavWriter is null)
        {
            return Array.Empty<byte>();
        }

        _wavWriter.Flush();
        byte[] captured = Array.Empty<byte>();
        if (_wavStream is not null)
        {
            _wavWriter.Dispose();
            _wavWriter = null;
            captured = _wavStream.ToArray();
            _wavStream.Dispose();
            _wavStream = null;
        }
        else
        {
            _wavWriter.Dispose();
            _wavWriter = null;
        }

        return captured;
    }

    private void FinalizeWriterLocked()
    {
        _wavWriter?.Dispose();
        _wavWriter = null;

        _wavStream?.Dispose();
        _wavStream = null;
    }

    private void DisposeWaveInLocked()
    {
        if (_waveIn is not null)
        {
            var waveIn = _waveIn;
            _waveIn = null;
            _openDeviceNumber = int.MinValue;

            waveIn.DataAvailable -= OnDataAvailable;
            waveIn.RecordingStopped -= OnRecordingStopped;
            try
            {
                waveIn.StopRecording();
            }
            catch
            {
            }
            waveIn.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _keepWarm = false;
            _isRecording = false;
        }

        StopMicTest();

        lock (_sync)
        {
            _stopwatch?.Stop();
            _stopwatch = null;
            DisposeWaveInLocked();
            _preRollBuffer.Clear();
            FinalizeWriterLocked();
        }
    }
}
