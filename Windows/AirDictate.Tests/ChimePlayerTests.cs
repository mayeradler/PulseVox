using AirDictate.Core;
using Xunit;

namespace AirDictate.Tests;

public sealed class ChimePlayerTests
{
    [Fact]
    public void ComputePeakAmplitude_IsCalibratedAtDefault_AndMonotonic()
    {
        float v0 = ChimePlayer.ComputePeakAmplitude(0);
        float v25 = ChimePlayer.ComputePeakAmplitude(25);
        float v100 = ChimePlayer.ComputePeakAmplitude(100);

        Assert.Equal(0f, v0);
        Assert.InRange(v25, 0.03f, 0.05f);
        Assert.True(v0 < v25);
        Assert.True(v25 < v100);
        Assert.Equal(0.22f, v100, precision: 5);
    }

    [Fact]
    public void SynthesizeGlide_ProducesValidStereoWavWithLeadingSilenceAndNormalizedPeak()
    {
        float targetAmp = ChimePlayer.ComputePeakAmplitude(25);
        byte[] wav = ChimePlayer.SynthesizeGlide(440.0, 600.0, 110, targetAmp);

        AssertValidChimeWav(wav, minPeak: 0.02f, maxPeak: 0.05f);
    }

    [Fact]
    public void BuildPresetWavs_AllSixPresets_AreValidDistinctAndAudiblyQuietAt25Percent()
    {
        var allPresets = Enum.GetValues<ChimePreset>();
        Assert.Equal(6, allPresets.Length);

        var startPayloads = new HashSet<string>();

        foreach (var preset in allPresets)
        {
            var (start, stop, error) = ChimePlayer.BuildPresetWavs(preset, 25);

            AssertValidChimeWav(start, minPeak: 0.02f, maxPeak: 0.05f);
            AssertValidChimeWav(stop, minPeak: 0.02f, maxPeak: 0.05f);
            AssertValidChimeWav(error, minPeak: 0.02f, maxPeak: 0.05f);

            string signature = Convert.ToBase64String(start);
            Assert.True(startPayloads.Add(signature), $"Preset {preset} should be distinct from other presets.");
        }
    }

    [Fact]
    public void BuildPresetWavs_AtZeroVolume_ReturnsEmptyBuffers()
    {
        var (start, stop, error) = ChimePlayer.BuildPresetWavs(ChimePreset.GlassBell, 0);
        Assert.Empty(start);
        Assert.Empty(stop);
        Assert.Empty(error);
    }

    private static void AssertValidChimeWav(byte[] wav, float minPeak, float maxPeak)
    {
        Assert.True(wav.Length > 44);
        Assert.Equal((byte)'R', wav[0]);
        Assert.Equal((byte)'I', wav[1]);
        Assert.Equal((byte)'F', wav[2]);
        Assert.Equal((byte)'F', wav[3]);
        Assert.Equal((byte)'W', wav[8]);
        Assert.Equal((byte)'A', wav[9]);
        Assert.Equal((byte)'V', wav[10]);
        Assert.Equal((byte)'E', wav[11]);

        // Assert 44100 Hz stereo 16-bit PCM format
        short channels = BitConverter.ToInt16(wav, 22);
        int sampleRate = BitConverter.ToInt32(wav, 24);
        short bitsPerSample = BitConverter.ToInt16(wav, 34);
        Assert.Equal(ChimePlayer.Channels, channels);
        Assert.Equal(ChimePlayer.SampleRate, sampleRate);
        Assert.Equal(ChimePlayer.BitsPerSample, bitsPerSample);

        // Verify leading silence padding for DAC wake-up
        int leadInBytes = (int)(ChimePlayer.SampleRate * (ChimePlayer.LeadInSilenceMs / 1000.0)) * channels * (bitsPerSample / 8);
        Assert.True(wav.Length > 44 + leadInBytes);
        for (int i = 44; i < 44 + leadInBytes; i += 2)
        {
            Assert.Equal((short)0, BitConverter.ToInt16(wav, i));
        }

        short maxSample = 0;
        for (int i = 44; i < wav.Length - 1; i += 2)
        {
            short sample = BitConverter.ToInt16(wav, i);
            short abs = Math.Abs(sample == short.MinValue ? short.MaxValue : sample);
            if (abs > maxSample) maxSample = abs;
        }

        float measuredPeak = maxSample / 32768f;
        Assert.True(measuredPeak >= minPeak, $"Expected peak >= {minPeak}, got {measuredPeak}");
        Assert.True(measuredPeak <= maxPeak, $"Expected peak <= {maxPeak}, got {measuredPeak}");
    }
}
