using AirDictate.Core;
using Xunit;

namespace AirDictate.Tests;

public sealed class AudioRecorderTests
{
    [Theory]
    [InlineData(100, 0.5f, true, true)]    // Too short for push-to-talk
    [InlineData(299, 0.9f, true, true)]    // Just under 300ms
    [InlineData(100, 0.5f, false, false)]  // Min duration skipped
    [InlineData(500, 0.007f, true, true)]  // Below RMS threshold
    [InlineData(500, 0.008f, true, false)] // At RMS threshold & valid duration
    [InlineData(1200, 0.12f, true, false)] // Normal speech
    public void EvaluateIsSilence_DetectsDurationAndRmsThresholds(
        int durationMs,
        float peakRms,
        bool checkMinDuration,
        bool expectedIsSilence)
    {
        bool actual = AudioRecorder.EvaluateIsSilence(
            TimeSpan.FromMilliseconds(durationMs),
            peakRms,
            checkMinDuration);

        Assert.Equal(expectedIsSilence, actual);
    }

    [Fact]
    public void PcmRingBuffer_WrapAround_PreservesMostRecentBytesInFifoOrder()
    {
        var ring = new PcmRingBuffer(8);

        ring.Write(new byte[] { 1, 2, 3, 4, 5, 6 }, 0, 6);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, ring.ToArray());

        // Overwrite oldest 2 bytes by writing 4 more bytes (wraps around).
        ring.Write(new byte[] { 7, 8, 9, 10 }, 0, 4);
        Assert.Equal(8, ring.Count);
        Assert.Equal(new byte[] { 3, 4, 5, 6, 7, 8, 9, 10 }, ring.ToArray());

        // Write larger than capacity retains only trailing 8 bytes.
        ring.Write(new byte[] { 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 }, 0, 10);
        Assert.Equal(new byte[] { 13, 14, 15, 16, 17, 18, 19, 20 }, ring.ToArray());

        ring.Clear();
        Assert.Equal(0, ring.Count);
        Assert.Empty(ring.ToArray());
    }
}
