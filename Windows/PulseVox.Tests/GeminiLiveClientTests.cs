using System.Text.Json;
using PulseVox.Core;
using Xunit;

namespace PulseVox.Tests;

public sealed class GeminiLiveClientTests
{
    [Fact]
    public void BuildSetupPayload_IncludesModelTextModalityAndVocabulary()
    {
        string json = GeminiLiveSession.BuildSetupPayload(
            "gemini-transcribe-live-1",
            DictationStyle.NaturalClean,
            "PulseVox, NAudio; WPF");

        using var doc = JsonDocument.Parse(json);
        var setup = doc.RootElement.GetProperty("setup");
        Assert.Equal("models/gemini-transcribe-live-1", setup.GetProperty("model").GetString());
        Assert.Equal(
            "TEXT",
            setup.GetProperty("generationConfig").GetProperty("responseModalities")[0].GetString());

        var tx = setup.GetProperty("inputAudioTranscription");
        Assert.Equal("SMART", tx.GetProperty("mode").GetString());
        var vocab = tx.GetProperty("customVocabulary");
        Assert.Equal(3, vocab.GetArrayLength());
        Assert.Equal("PulseVox", vocab[0].GetString());
        Assert.Equal("NAudio", vocab[1].GetString());
        Assert.Equal("WPF", vocab[2].GetString());
    }

    [Fact]
    public void BuildSetupPayload_UsesVerbatimModeWhenRequested()
    {
        string json = GeminiLiveSession.BuildSetupPayload(
            "gemini-transcribe-live-1",
            DictationStyle.Verbatim,
            "");

        using var doc = JsonDocument.Parse(json);
        var tx = doc.RootElement.GetProperty("setup").GetProperty("inputAudioTranscription");
        Assert.Equal("VERBATIM", tx.GetProperty("mode").GetString());
        Assert.False(tx.TryGetProperty("customVocabulary", out _));
    }

    [Fact]
    public void BuildAudioChunkPayload_UsesPcm16kMimeTypeAndBase64()
    {
        byte[] pcm = [0x01, 0x02, 0x03, 0x04];
        string json = GeminiLiveSession.BuildAudioChunkPayload(pcm);

        using var doc = JsonDocument.Parse(json);
        var chunk = doc.RootElement.GetProperty("realtimeInput").GetProperty("mediaChunks")[0];
        Assert.Equal("audio/pcm;rate=16000", chunk.GetProperty("mimeType").GetString());
        Assert.Equal(Convert.ToBase64String(pcm), chunk.GetProperty("data").GetString());
    }

    [Fact]
    public void ParseServerMessage_ExtractsFinalInterimAndTurnComplete()
    {
        const string json = """
        {
          "serverContent": {
            "inputTranscription": { "text": "Hello world" },
            "interimInputTranscription": { "text": "Hello world how" },
            "turnComplete": true
          }
        }
        """;

        var parsed = GeminiLiveSession.ParseServerMessage(json);
        Assert.False(parsed.SetupComplete);
        Assert.Equal("Hello world", parsed.FinalText);
        Assert.Equal("Hello world how", parsed.InterimText);
        Assert.True(parsed.TurnComplete);
        Assert.Null(parsed.ErrorMessage);
    }

    [Fact]
    public void ParseServerMessage_HandlesSetupCompleteAndErrors()
    {
        var setup = GeminiLiveSession.ParseServerMessage("""{"setupComplete":{}}""");
        Assert.True(setup.SetupComplete);
        Assert.Null(setup.ErrorMessage);

        var err = GeminiLiveSession.ParseServerMessage("""{"error":{"message":"Quota exceeded"}}""");
        Assert.Equal("Quota exceeded", err.ErrorMessage);
        Assert.True(err.TurnComplete);
    }

    [Fact]
    public void MergeFinalizedTranscript_DeduplicatesRevisionsAndPunctuation()
    {
        Assert.Equal("Hello", GeminiLiveSession.MergeFinalizedTranscript("", "Hello"));
        Assert.Equal("Hello, world.", GeminiLiveSession.MergeFinalizedTranscript("hello world", "Hello, world."));
        Assert.Equal("Hello, world! Next.", GeminiLiveSession.MergeFinalizedTranscript("hello world", "Hello, world! Next."));
        Assert.Equal("Hello, world!", GeminiLiveSession.MergeFinalizedTranscript("Hello, world!", "hello world"));

        // Exact real-world regression: prepended opening word must replace, not duplicate.
        Assert.Equal(
            "This is me trying again. I guess that's slightly better.",
            GeminiLiveSession.MergeFinalizedTranscript(
                "is me trying again.",
                "This is me trying again. I guess that's slightly better."));

        // Cumulative sequence must never snowball.
        string acc = "";
        acc = GeminiLiveSession.MergeFinalizedTranscript(acc, "is me trying again.");
        acc = GeminiLiveSession.MergeFinalizedTranscript(acc, "This is me trying again. I guess that's slightly better.");
        acc = GeminiLiveSession.MergeFinalizedTranscript(acc, "This is me trying again. I guess that's slightly better. But one thing I want to do.");
        Assert.Equal("This is me trying again. I guess that's slightly better. But one thing I want to do.", acc);
    }

    [Fact]
    public async Task HandleServerMessage_ReplacesInterimAndIgnoresDuplicateModelTurn()
    {
        using var session = new GeminiLiveSession();
        var updates = new List<string>();
        session.TranscriptUpdated += updates.Add;

        session.HandleServerMessage("""{"serverContent":{"interimInputTranscription":{"text":"testing one"}}}""");
        session.HandleServerMessage("""{"serverContent":{"interimInputTranscription":{"text":"testing one two"}}}""");
        session.HandleServerMessage("""{"serverContent":{"inputTranscription":{"text":"Testing, one, two."}}}""");
        // ModelTurn echo should NOT duplicate the transcript.
        session.HandleServerMessage("""{"serverContent":{"modelTurn":{"parts":[{"text":"Testing, one, two."}]}}}""");

        Assert.Equal(3, updates.Count);
        Assert.Equal("testing one", updates[0]);
        Assert.Equal("testing one two", updates[1]);
        Assert.Equal("Testing, one, two.", updates[2]);

        string finalResult = await session.FinishAsync(CancellationToken.None);
        Assert.Equal("Testing, one, two.", finalResult);
    }
}
