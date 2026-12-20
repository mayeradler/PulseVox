using System.IO;
using NAudio.Wave;

namespace AirDictate.Core;

internal sealed class ChimePlayer : IChimePlayer
{
    private const float MaxBaseAmplitude = 0.22f;
    internal const int SampleRate = 44100;
    internal const short BitsPerSample = 16;
    internal const short Channels = 2; // Stereo native Windows mixer format
    internal const int LeadInSilenceMs = 95; // Wake sleeping wired-earbud / USB-C DAC before tone starts
    internal const int TrailOutSilenceMs = 80; // Let tone decay cleanly before device closes

    private readonly object _sync = new();
    private int _volumePercent = 25;
    private ChimePreset _preset = ChimePreset.SoftGlide;
    private byte[] _startWav = Array.Empty<byte>();
    private byte[] _stopWav = Array.Empty<byte>();
    private byte[] _errorWav = Array.Empty<byte>();

    public ChimePlayer()
    {
        RebuildCachedWavs(_preset, _volumePercent);
    }

    public int VolumePercent
    {
        get
        {
            lock (_sync)
            {
                return _volumePercent;
            }
        }
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            lock (_sync)
            {
                if (_volumePercent == clamped)
                {
                    return;
                }

                _volumePercent = clamped;
                RebuildCachedWavs(_preset, _volumePercent);
            }
        }
    }

    public ChimePreset Preset
    {
        get
        {
            lock (_sync)
            {
                return _preset;
            }
        }
        set
        {
            lock (_sync)
            {
                if (_preset == value)
                {
                    return;
                }

                _preset = value;
                RebuildCachedWavs(_preset, _volumePercent);
            }
        }
    }

    public void PlayStart()
    {
        byte[]? wav;
        lock (_sync)
        {
            wav = _volumePercent > 0 ? _startWav : null;
        }
        if (wav is not null) PlayAsync(wav);
    }

    public void PlayStop()
    {
        byte[]? wav;
        lock (_sync)
        {
            wav = _volumePercent > 0 ? _stopWav : null;
        }
        if (wav is not null) PlayAsync(wav);
    }

    public void PlayError()
    {
        byte[]? wav;
        lock (_sync)
        {
            wav = _volumePercent > 0 ? _errorWav : null;
        }
        if (wav is not null) PlayAsync(wav);
    }

    public void PlayPreview(int volumePercent, ChimePreset preset, bool includeStop = false)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        if (clamped == 0)
        {
            return;
        }

        var (startWav, stopWav, _) = BuildPresetWavs(preset, clamped);
        if (startWav.Length <= 44)
        {
            return;
        }

        Task.Run(async () =>
        {
            PlaySyncSafe(startWav);
            if (includeStop && stopWav.Length > 44)
            {
                await Task.Delay(180).ConfigureAwait(false);
                PlaySyncSafe(stopWav);
            }
        });
    }

    internal static float ComputePeakAmplitude(int volumePercent)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        if (clamped == 0)
        {
            return 0f;
        }

        float scale = MathF.Pow(clamped / 100f, 1.25f);
        return MaxBaseAmplitude * scale;
    }

    internal static (byte[] Start, byte[] Stop, byte[] Error) BuildPresetWavs(ChimePreset preset, int volumePercent)
    {
        float baseAmp = ComputePeakAmplitude(volumePercent);
        if (baseAmp <= 0f)
        {
            return (Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>());
        }

        return preset switch
        {
            ChimePreset.BubblePop => (
                SynthesizeGlide(300.0, 820.0, 85, baseAmp, attackMs: 4.0, decayRate: 26.0),
                SynthesizeGlide(660.0, 270.0, 75, baseAmp * 0.85f, attackMs: 4.0, decayRate: 26.0),
                SynthesizeConcat(
                    SynthesizeGlideSamples(280.0, 190.0, 65, baseAmp * 0.9f, attackMs: 4.0, decayRate: 28.0),
                    SilenceSamples(35),
                    SynthesizeGlideSamples(240.0, 165.0, 70, baseAmp * 0.85f, attackMs: 4.0, decayRate: 28.0))
            ),

            ChimePreset.GlassBell => (
                SynthesizeHarmonics(880.0, new[] { (1.0, 1.0), (2.0, 0.22), (3.0, 0.08) }, 160, baseAmp * 0.85f, attackMs: 4.0, decayRate: 15.0),
                SynthesizeHarmonics(659.25, new[] { (1.0, 1.0), (2.0, 0.18) }, 140, baseAmp * 0.75f, attackMs: 4.0, decayRate: 15.0),
                SynthesizeChord(new[] { 370.0, 349.23 }, 160, baseAmp * 0.75f, attackMs: 4.0, decayRate: 15.0)
            ),

            ChimePreset.WoodTap => (
                SynthesizeHarmonics(680.0, new[] { (1.0, 1.0), (2.0, 0.18) }, 65, baseAmp, attackMs: 2.0, decayRate: 45.0),
                SynthesizeHarmonics(490.0, new[] { (1.0, 1.0) }, 60, baseAmp * 0.85f, attackMs: 2.0, decayRate: 48.0),
                SynthesizeConcat(
                    SynthesizeHarmonicsSamples(320.0, new[] { (1.0, 1.0) }, 55, baseAmp * 0.9f, attackMs: 2.0, decayRate: 45.0),
                    SilenceSamples(35),
                    SynthesizeHarmonicsSamples(250.0, new[] { (1.0, 1.0) }, 60, baseAmp * 0.85f, attackMs: 2.0, decayRate: 45.0))
            ),

            ChimePreset.TwoToneChime => (
                SynthesizeConcat(
                    SynthesizeHarmonicsSamples(523.25, new[] { (1.0, 1.0) }, 75, baseAmp * 0.9f, attackMs: 5.0, decayRate: 22.0),
                    SilenceSamples(15),
                    SynthesizeHarmonicsSamples(783.99, new[] { (1.0, 1.0) }, 115, baseAmp * 0.9f, attackMs: 5.0, decayRate: 18.0)),
                SynthesizeConcat(
                    SynthesizeHarmonicsSamples(783.99, new[] { (1.0, 1.0) }, 65, baseAmp * 0.8f, attackMs: 5.0, decayRate: 24.0),
                    SilenceSamples(15),
                    SynthesizeHarmonicsSamples(523.25, new[] { (1.0, 1.0) }, 95, baseAmp * 0.8f, attackMs: 5.0, decayRate: 20.0)),
                SynthesizeConcat(
                    SynthesizeHarmonicsSamples(349.23, new[] { (1.0, 1.0) }, 80, baseAmp * 0.9f, attackMs: 5.0, decayRate: 22.0),
                    SilenceSamples(18),
                    SynthesizeHarmonicsSamples(293.66, new[] { (1.0, 1.0) }, 115, baseAmp * 0.9f, attackMs: 5.0, decayRate: 18.0))
            ),

            ChimePreset.SubtleClick => (
                SynthesizeClickWithBody(1100.0, 660.0, 45, baseAmp, decayRate: 75.0),
                SynthesizeClickWithBody(820.0, 520.0, 40, baseAmp * 0.85f, decayRate: 80.0),
                SynthesizeConcat(
                    SynthesizeClickWithBodySamples(440.0, 320.0, 40, baseAmp * 0.9f, decayRate: 75.0),
                    SilenceSamples(35),
                    SynthesizeClickWithBodySamples(440.0, 320.0, 40, baseAmp * 0.85f, decayRate: 75.0))
            ),

            _ => ( // SoftGlide
                SynthesizeGlide(440.0, 600.0, 110, baseAmp, attackMs: 8.0, decayRate: 18.0),
                SynthesizeGlide(520.0, 360.0, 95, baseAmp * 0.85f, attackMs: 8.0, decayRate: 18.0),
                SynthesizeGlide(280.0, 210.0, 140, baseAmp, attackMs: 8.0, decayRate: 18.0)
            )
        };
    }

    internal static byte[] SynthesizeGlide(
        double startHz,
        double endHz,
        int durationMs,
        float amplitude,
        double attackMs = 8.0,
        double decayRate = 18.0)
    {
        return WrapWav(SynthesizeGlideSamples(startHz, endHz, durationMs, amplitude, attackMs, decayRate));
    }

    private static short[] SynthesizeGlideSamples(
        double startHz,
        double endHz,
        int durationMs,
        float amplitude,
        double attackMs,
        double decayRate)
    {
        int count = Math.Max(1, (int)(SampleRate * (durationMs / 1000.0)));
        int fadeInSamples = Math.Min(count, Math.Max(1, (int)(SampleRate * (attackMs / 1000.0))));

        var raw = new double[count];
        double phase = 0.0;

        for (int i = 0; i < count; i++)
        {
            double t = i / (double)SampleRate;
            double progress = count > 1 ? i / (double)(count - 1) : 1.0;
            double freq = startHz + ((endHz - startHz) * progress);

            phase += 2.0 * Math.PI * freq / SampleRate;

            double fadeIn = 1.0;
            if (i < fadeInSamples)
            {
                double s = Math.Sin(0.5 * Math.PI * i / fadeInSamples);
                fadeIn = s * s;
            }

            double decay = Math.Exp(-t * decayRate);
            raw[i] = Math.Sin(phase) * fadeIn * decay;
        }

        return NormalizeAndQuantize(raw, amplitude);
    }

    private static byte[] SynthesizeHarmonics(
        double baseHz,
        (double Ratio, double Weight)[] harmonics,
        int durationMs,
        float amplitude,
        double attackMs,
        double decayRate)
    {
        return WrapWav(SynthesizeHarmonicsSamples(baseHz, harmonics, durationMs, amplitude, attackMs, decayRate));
    }

    private static short[] SynthesizeHarmonicsSamples(
        double baseHz,
        (double Ratio, double Weight)[] harmonics,
        int durationMs,
        float amplitude,
        double attackMs,
        double decayRate)
    {
        int count = Math.Max(1, (int)(SampleRate * (durationMs / 1000.0)));
        int fadeInSamples = Math.Min(count, Math.Max(1, (int)(SampleRate * (attackMs / 1000.0))));

        double totalWeight = 0.0;
        foreach (var (_, weight) in harmonics) totalWeight += weight;
        if (totalWeight <= 0.0) totalWeight = 1.0;

        var raw = new double[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)SampleRate;
            double wave = 0.0;
            foreach (var (ratio, weight) in harmonics)
            {
                wave += Math.Sin(2.0 * Math.PI * (baseHz * ratio) * t) * weight;
            }
            wave /= totalWeight;

            double fadeIn = 1.0;
            if (i < fadeInSamples)
            {
                double s = Math.Sin(0.5 * Math.PI * i / fadeInSamples);
                fadeIn = s * s;
            }

            double decay = Math.Exp(-t * decayRate);
            raw[i] = wave * fadeIn * decay;
        }

        return NormalizeAndQuantize(raw, amplitude);
    }

    private static byte[] SynthesizeChord(
        double[] frequencies,
        int durationMs,
        float amplitude,
        double attackMs,
        double decayRate)
    {
        int count = Math.Max(1, (int)(SampleRate * (durationMs / 1000.0)));
        int fadeInSamples = Math.Min(count, Math.Max(1, (int)(SampleRate * (attackMs / 1000.0))));
        double divisor = Math.Max(1, frequencies.Length);

        var raw = new double[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)SampleRate;
            double wave = 0.0;
            foreach (double freq in frequencies)
            {
                wave += Math.Sin(2.0 * Math.PI * freq * t);
            }
            wave /= divisor;

            double fadeIn = 1.0;
            if (i < fadeInSamples)
            {
                double s = Math.Sin(0.5 * Math.PI * i / fadeInSamples);
                fadeIn = s * s;
            }

            double decay = Math.Exp(-t * decayRate);
            raw[i] = wave * fadeIn * decay;
        }

        return WrapWav(NormalizeAndQuantize(raw, amplitude));
    }

    private static byte[] SynthesizeClickWithBody(
        double clickHz,
        double bodyHz,
        int durationMs,
        float amplitude,
        double decayRate)
    {
        return WrapWav(SynthesizeClickWithBodySamples(clickHz, bodyHz, durationMs, amplitude, decayRate));
    }

    private static short[] SynthesizeClickWithBodySamples(
        double clickHz,
        double bodyHz,
        int durationMs,
        float amplitude,
        double decayRate)
    {
        int count = Math.Max(1, (int)(SampleRate * (durationMs / 1000.0)));
        var raw = new double[count];

        for (int i = 0; i < count; i++)
        {
            double t = i / (double)SampleRate;
            double impulse = Math.Cos(2.0 * Math.PI * clickHz * t) * Math.Exp(-t * (decayRate * 2.2)) * 0.7;
            double body = Math.Sin(2.0 * Math.PI * bodyHz * t) * Math.Exp(-t * decayRate) * 0.45;
            raw[i] = impulse + body;
        }

        return NormalizeAndQuantize(raw, amplitude);
    }

    private static short[] NormalizeAndQuantize(double[] raw, float amplitude)
    {
        double peak = 0.0;
        for (int i = 0; i < raw.Length; i++)
        {
            double abs = Math.Abs(raw[i]);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        double norm = peak > 1e-9 ? (1.0 / peak) : 0.0;
        var samples = new short[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            double value = raw[i] * norm * amplitude;
            samples[i] = (short)Math.Clamp(value * short.MaxValue, short.MinValue, short.MaxValue);
        }

        return samples;
    }

    private static short[] SilenceSamples(int durationMs)
    {
        int count = Math.Max(0, (int)(SampleRate * (durationMs / 1000.0)));
        return new short[count];
    }

    private static byte[] SynthesizeConcat(params short[][] segments)
    {
        int totalLength = 0;
        foreach (var seg in segments) totalLength += seg.Length;

        var combined = new short[totalLength];
        int offset = 0;
        foreach (var seg in segments)
        {
            Array.Copy(seg, 0, combined, offset, seg.Length);
            offset += seg.Length;
        }

        return WrapWav(combined);
    }

    private static byte[] WrapWav(short[] monoSamples)
    {
        int leadInFrames = (int)(SampleRate * (LeadInSilenceMs / 1000.0));
        int trailOutFrames = (int)(SampleRate * (TrailOutSilenceMs / 1000.0));
        int totalFrames = leadInFrames + monoSamples.Length + trailOutFrames;
        int bytesPerSample = BitsPerSample / 8;
        int blockAlign = Channels * bytesPerSample;
        int dataLength = totalFrames * blockAlign;

        using var ms = new MemoryStream(44 + dataLength);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataLength);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write(Channels);
        bw.Write(SampleRate);
        bw.Write(SampleRate * blockAlign);
        bw.Write((short)blockAlign);
        bw.Write(BitsPerSample);
        bw.Write("data"u8);
        bw.Write(dataLength);

        // Leading silence to wake sleeping wired-earbud / USB-C DAC
        for (int i = 0; i < leadInFrames; i++)
        {
            bw.Write((short)0);
            bw.Write((short)0);
        }

        // Stereo frames (L = R)
        foreach (short sample in monoSamples)
        {
            bw.Write(sample);
            bw.Write(sample);
        }

        // Trailing silence so playback finishes cleanly without end pop
        for (int i = 0; i < trailOutFrames; i++)
        {
            bw.Write((short)0);
            bw.Write((short)0);
        }

        return ms.ToArray();
    }

    private void RebuildCachedWavs(ChimePreset preset, int volumePercent)
    {
        var (start, stop, error) = BuildPresetWavs(preset, volumePercent);
        _startWav = start;
        _stopWav = stop;
        _errorWav = error;
    }

    private static void PlayAsync(byte[] wavData)
    {
        if (wavData.Length <= 44)
        {
            return;
        }

        Task.Run(() => PlaySyncSafe(wavData));
    }

    private static void PlaySyncSafe(byte[] wavData)
    {
        try
        {
            using var ms = new MemoryStream(wavData, writable: false);
            using var reader = new WaveFileReader(ms);
            using var waveOut = new WaveOutEvent { DesiredLatency = 80 };
            using var done = new ManualResetEventSlim(false);

            waveOut.PlaybackStopped += (_, _) => done.Set();
            waveOut.Init(reader);
            waveOut.Play();
            done.Wait(TimeSpan.FromMilliseconds(2500));
        }
        catch
        {
            // Non-critical feedback sound; ignore audio device errors.
        }
    }
}
