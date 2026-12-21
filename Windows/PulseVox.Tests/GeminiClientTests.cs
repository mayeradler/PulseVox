using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using PulseVox.Core;
using Xunit;

namespace PulseVox.Tests;

public sealed class GeminiClientTests
{
    private static readonly byte[] SampleWav = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x01, 0x02, 0x03 };

    [Fact]
    public void BuildPayload_ForFlashModel_IncludesSystemInstructionAndThinkingBudget()
    {
        var payload = GeminiClient.BuildGenerateContentPayload(
            SampleWav,
            "gemini-flash-latest",
            DictationStyle.Professional,
            "NAudio, WPF",
            "Rider - Program.cs",
            useAppContext: true,
            includeOptionalConfig: true);

        Assert.NotNull(payload["systemInstruction"]);
        string instruction = payload["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("Professional", instruction);
        Assert.Contains("NAudio, WPF", instruction);
        Assert.Contains("Rider - Program.cs", instruction);
        Assert.Contains("[SILENCE]", instruction);

        var genConfig = payload["generationConfig"]!.AsObject();
        Assert.Equal(0.1, genConfig["temperature"]!.GetValue<double>(), precision: 4);
        Assert.Equal(0, genConfig["thinkingConfig"]!["thinkingBudget"]!.GetValue<int>());

        var inlineData = payload["contents"]![0]!["parts"]![0]!["inlineData"]!.AsObject();
        Assert.Equal("audio/wav", inlineData["mimeType"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(SampleWav), inlineData["data"]!.GetValue<string>());
    }

    [Fact]
    public void BuildPayload_ForFlashModel_OmitsAppContextWhenDisabled()
    {
        var payload = GeminiClient.BuildGenerateContentPayload(
            SampleWav,
            "gemini-3.8-flash",
            DictationStyle.NaturalClean,
            "",
            "Secret Window Title",
            useAppContext: false,
            includeOptionalConfig: false);

        string instruction = payload["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>();
        Assert.DoesNotContain("Secret Window Title", instruction);
        Assert.Null(payload["generationConfig"]!["thinkingConfig"]);
    }

    [Theory]
    [InlineData("gemini-transcribe-1")]
    [InlineData("gemini-3.5-transcribe")]
    public void BuildPayload_ForTranscribeModel_UsesAudioTranscriptionConfig(string modelId)
    {
        var payload = GeminiClient.BuildGenerateContentPayload(
            SampleWav,
            modelId,
            DictationStyle.NaturalClean,
            "",
            null,
            useAppContext: false,
            includeOptionalConfig: true);

        Assert.Null(payload["systemInstruction"]);
        var genConfig = payload["generationConfig"]!.AsObject();
        Assert.Equal("smart", genConfig["audioTranscriptionConfig"]!["mode"]!.GetValue<string>());
        Assert.Null(genConfig["thinkingConfig"]);
    }

    [Theory]
    [InlineData("""{"candidates":[{"content":{"parts":[{"text":"Hello world."}]}}]}""", "Hello world.")]
    [InlineData("""{"candidates":[{"content":{"parts":[{"text":"  [SILENCE]  "}]}}]}""", "")]
    [InlineData("""{"candidates":[{"content":{"parts":[{"text":"[silence]"}]}}]}""", "")]
    [InlineData("""{"candidates":[]}""", "")]
    [InlineData("""{}""", "")]
    public void ParseTranscriptionResponse_HandlesTextAndSilence(string json, string expected)
    {
        Assert.Equal(expected, GeminiClient.ParseTranscriptionResponse(json));
    }

    [Fact]
    public async Task TranscribeAsync_FlashModel_RetriesWithoutThinkingConfigOnHttp400()
    {
        var capturedBodies = new List<string>();
        var capturedHeaders = new List<string?>();
        var capturedUrls = new List<string>();
        int callCount = 0;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            callCount++;
            capturedUrls.Add(req.RequestUri!.ToString());
            capturedHeaders.Add(req.Headers.TryGetValues("x-goog-api-key", out var vals) ? vals.FirstOrDefault() : null);
            capturedBodies.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());

            if (callCount == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"thinkingConfig not supported"}}""", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"candidates":[{"content":{"parts":[{"text":"Retried ok."}]}}]}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        using var client = new GeminiClient(http);

        string result = await client.TranscribeAsync(
            SampleWav,
            "gemini-flash-latest",
            "test-key-123",
            DictationStyle.NaturalClean,
            "",
            null,
            useAppContext: false);

        Assert.Equal("Retried ok.", result);
        Assert.Equal(2, callCount);
        Assert.All(capturedHeaders, h => Assert.Equal("test-key-123", h));
        Assert.All(capturedUrls, u => Assert.DoesNotContain("test-key-123", u));
        Assert.Contains("thinkingConfig", capturedBodies[0]);
        Assert.DoesNotContain("thinkingConfig", capturedBodies[1]);
    }

    [Fact]
    public async Task TranscribeAsync_TranscribeModel_RetriesWithoutAudioTranscriptionConfigOnHttp400()
    {
        var capturedBodies = new List<string>();
        int callCount = 0;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            callCount++;
            capturedBodies.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());

            if (callCount == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"audioTranscriptionConfig invalid"}}""", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"candidates":[{"content":{"parts":[{"text":"Fallback ok."}]}}]}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        using var client = new GeminiClient(http);

        string result = await client.TranscribeAsync(
            SampleWav,
            "gemini-transcribe-1",
            "test-key-456",
            DictationStyle.NaturalClean,
            "",
            null,
            useAppContext: false);

        Assert.Equal("Fallback ok.", result);
        Assert.Equal(2, callCount);
        Assert.Contains("audioTranscriptionConfig", capturedBodies[0]);
        Assert.DoesNotContain("audioTranscriptionConfig", capturedBodies[1]);
    }

    [Fact]
    public void ParseAvailableModels_FiltersToCuratedModelsOnly()
    {
        const string json = """
        {
          "models": [
            { "name": "models/text-embedding-004", "supportedGenerationMethods": ["embedContent"] },
            { "name": "models/gemini-2.5-pro", "supportedGenerationMethods": ["generateContent"] },
            { "name": "models/gemini-flash-latest", "supportedGenerationMethods": ["generateContent"] },
            { "name": "models/gemini-transcribe-live-1", "supportedGenerationMethods": ["generateContent"] },
            { "name": "models/gemini-transcribe-1", "supportedGenerationMethods": ["generateContent"] }
          ]
        }
        """;

        var models = GeminiClient.ParseAvailableModels(json);
        Assert.Equal(2, models.Count);
        Assert.Equal("gemini-transcribe-1", models[0]);
        Assert.Equal("gemini-transcribe-live-1", models[1]);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request, cancellationToken));
        }
    }
}
