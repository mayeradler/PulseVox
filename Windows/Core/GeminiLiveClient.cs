using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace PulseVox.Core;

internal interface ILiveTranscriptionSession : IDisposable
{
    event Action<string>? TranscriptUpdated;

    void Start(string modelId, string apiKey, DictationStyle style, string customVocabulary, CancellationToken ct);
    void EnqueuePcmChunk(byte[] pcmBytes);
    Task<string> FinishAsync(CancellationToken ct);
    void Abort();
}

internal sealed class GeminiLiveSession : ILiveTranscriptionSession
{
    private const string BaseWebSocketUrl =
        "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

    // Cap coalesced PCM payload per WebSocket frame (~160 ms at 16 kHz / 16-bit / mono = 5120 bytes).
    private const int MaxBatchPcmBytes = 5120;

    private readonly Channel<byte[]> _audioChannel = Channel.CreateUnbounded<byte[]>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private readonly object _transcriptSync = new();
    private readonly TaskCompletionSource<bool> _setupCompleteTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _turnCompleteTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ClientWebSocket? _webSocket;
    private CancellationTokenSource? _sessionCts;
    private Task? _runTask;
    private Task? _receiveTask;

    private string _finalizedTranscript = string.Empty;
    private string _interimTranscript = string.Empty;
    private string _modelTurnFallback = string.Empty;
    private bool _sawTranscriptionEvent;
    private string? _sessionError;
    private bool _finishing;
    private bool _disposed;

    public event Action<string>? TranscriptUpdated;

    public void Start(string modelId, string apiKey, DictationStyle style, string customVocabulary, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _sessionError = "Gemini API key is not configured.";
            _setupCompleteTcs.TrySetResult(false);
            return;
        }

        _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string effectiveModel = string.IsNullOrWhiteSpace(modelId) ? GeminiClient.LiveModelId : modelId.Trim();
        _runTask = Task.Run(() => RunSessionAsync(effectiveModel, apiKey.Trim(), style, customVocabulary, _sessionCts.Token));
    }

    public void EnqueuePcmChunk(byte[] pcmBytes)
    {
        if (pcmBytes.Length == 0 || _finishing || _disposed)
        {
            return;
        }

        _audioChannel.Writer.TryWrite(pcmBytes);
    }

    public async Task<string> FinishAsync(CancellationToken ct)
    {
        _finishing = true;
        _audioChannel.Writer.TryComplete();

        if (_runTask is not null)
        {
            try
            {
                await _runTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Proceed with whatever transcript we have.
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Surface _sessionError below if no transcript was received.
            }
        }

        string finalText;
        string? error;
        lock (_transcriptSync)
        {
            string combined = CombineTranscript(_finalizedTranscript, _interimTranscript);
            finalText = !string.IsNullOrWhiteSpace(combined)
                ? combined.Trim()
                : _modelTurnFallback.Trim();
            error = _sessionError;
        }

        if (string.IsNullOrWhiteSpace(finalText) && !string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException(error);
        }

        return finalText;
    }

    public void Abort()
    {
        _finishing = true;
        _audioChannel.Writer.TryComplete();
        try
        {
            _sessionCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation race.
        }
    }

    private async Task RunSessionAsync(
        string modelId,
        string apiKey,
        DictationStyle style,
        string customVocabulary,
        CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        _webSocket = ws;

        try
        {
            var uri = new Uri($"{BaseWebSocketUrl}?key={Uri.EscapeDataString(apiKey)}");
            await ws.ConnectAsync(uri, ct).ConfigureAwait(false);

            string setupJson = BuildSetupPayload(modelId, style, customVocabulary);
            await SendTextAsync(ws, setupJson, ct).ConfigureAwait(false);

            _receiveTask = ReceiveLoopAsync(ws, ct);

            // Wait briefly for server setupComplete before flushing buffered audio.
            try
            {
                await _setupCompleteTcs.Task.WaitAsync(TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Continue anyway in case the server expects audio immediately.
            }

            // Stream queued PCM chunks continuously, coalescing already-queued chunks to reduce WS overhead.
            using var batchStream = new MemoryStream(MaxBatchPcmBytes);
            while (await _audioChannel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                if (ws.State != WebSocketState.Open)
                {
                    break;
                }

                batchStream.SetLength(0);
                while (batchStream.Length < MaxBatchPcmBytes && _audioChannel.Reader.TryRead(out byte[]? chunk))
                {
                    batchStream.Write(chunk, 0, chunk.Length);
                }

                if (batchStream.Length > 0)
                {
                    byte[] payloadBytes = batchStream.ToArray();
                    string audioJson = BuildAudioChunkPayload(payloadBytes);
                    await SendTextAsync(ws, audioJson, ct).ConfigureAwait(false);
                }
            }

            if (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                await SendTextAsync(ws, BuildAudioStreamEndPayload(), ct).ConfigureAwait(false);

                // Give the server a short window to flush trailing transcription text.
                try
                {
                    await _turnCompleteTcs.Task.WaitAsync(TimeSpan.FromMilliseconds(1500), ct).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // Trailing grace period elapsed.
                }
            }

            if (ws.State == WebSocketState.Open)
            {
                try
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", closeCts.Token)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Ignore close handshake errors.
                }
            }

            if (_receiveTask is not null)
            {
                try
                {
                    await _receiveTask.WaitAsync(TimeSpan.FromMilliseconds(400)).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore receive teardown errors.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on cancel.
        }
        catch (Exception ex)
        {
            lock (_transcriptSync)
            {
                _sessionError ??= $"Live transcription error: {ex.Message}";
            }
            _setupCompleteTcs.TrySetResult(false);
            _turnCompleteTcs.TrySetResult(false);
        }
        finally
        {
            ws.Dispose();
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[16 * 1024];
        using var messageStream = new MemoryStream();

        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                messageStream.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        _turnCompleteTcs.TrySetResult(true);
                        return;
                    }

                    if (result.Count > 0)
                    {
                        messageStream.Write(buffer, 0, result.Count);
                    }
                } while (!result.EndOfMessage);

                if (messageStream.Length == 0)
                {
                    continue;
                }

                string json = Encoding.UTF8.GetString(messageStream.GetBuffer(), 0, (int)messageStream.Length);
                HandleServerMessage(json);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on cancel.
        }
        catch (WebSocketException ex)
        {
            lock (_transcriptSync)
            {
                _sessionError ??= $"Live connection closed: {ex.Message}";
            }
            _turnCompleteTcs.TrySetResult(false);
        }
    }

    internal void HandleServerMessage(string json)
    {
        var parsed = ParseServerMessage(json);

        if (parsed.SetupComplete)
        {
            _setupCompleteTcs.TrySetResult(true);
        }

        if (!string.IsNullOrWhiteSpace(parsed.ErrorMessage))
        {
            lock (_transcriptSync)
            {
                _sessionError = parsed.ErrorMessage;
            }
            _setupCompleteTcs.TrySetResult(false);
            _turnCompleteTcs.TrySetResult(false);
            return;
        }

        string? updated = null;
        lock (_transcriptSync)
        {
            if (!string.IsNullOrEmpty(parsed.FinalText))
            {
                _sawTranscriptionEvent = true;
                _finalizedTranscript = MergeFinalizedTranscript(_finalizedTranscript, parsed.FinalText);
                _interimTranscript = string.Empty;
                updated = CombineTranscript(_finalizedTranscript, _interimTranscript);
            }
            else if (!string.IsNullOrEmpty(parsed.InterimText))
            {
                _sawTranscriptionEvent = true;
                _interimTranscript = parsed.InterimText;
                updated = CombineTranscript(_finalizedTranscript, _interimTranscript);
            }
            else if (!string.IsNullOrEmpty(parsed.ModelTurnText))
            {
                // Keep modelTurn strictly as a fallback so it never duplicates inputTranscription.
                _modelTurnFallback = MergeFinalizedTranscript(_modelTurnFallback, parsed.ModelTurnText);
                if (!_sawTranscriptionEvent)
                {
                    updated = _modelTurnFallback;
                }
            }
        }

        if (!string.IsNullOrEmpty(updated))
        {
            TranscriptUpdated?.Invoke(updated);
        }

        if (parsed.TurnComplete)
        {
            _turnCompleteTcs.TrySetResult(true);
        }
    }

    internal static string BuildSetupPayload(string modelId, DictationStyle style, string customVocabulary)
    {
        string normalizedModel = modelId.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? modelId
            : $"models/{modelId}";

        var transcriptionConfig = new JsonObject
        {
            ["mode"] = style == DictationStyle.Verbatim ? "VERBATIM" : "SMART"
        };

        if (!string.IsNullOrWhiteSpace(customVocabulary))
        {
            var terms = customVocabulary
                .Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => t.Length > 0)
                .Take(1000)
                .ToList();

            if (terms.Count > 0)
            {
                var vocabArray = new JsonArray();
                foreach (var term in terms)
                {
                    vocabArray.Add(term);
                }
                transcriptionConfig["customVocabulary"] = vocabArray;
            }
        }

        var root = new JsonObject
        {
            ["setup"] = new JsonObject
            {
                ["model"] = normalizedModel,
                ["generationConfig"] = new JsonObject
                {
                    ["responseModalities"] = new JsonArray { "TEXT" }
                },
                ["inputAudioTranscription"] = transcriptionConfig
            }
        };

        return root.ToJsonString();
    }

    internal static string BuildAudioChunkPayload(byte[] pcmBytes)
    {
        var root = new JsonObject
        {
            ["realtimeInput"] = new JsonObject
            {
                ["mediaChunks"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["mimeType"] = $"audio/pcm;rate={AudioRecorder.SampleRate}",
                        ["data"] = Convert.ToBase64String(pcmBytes)
                    }
                }
            }
        };

        return root.ToJsonString();
    }

    internal static string BuildAudioStreamEndPayload() =>
        """{"realtimeInput":{"audioStreamEnd":true}}""";

    internal sealed record LiveServerMessage(
        bool SetupComplete,
        string? FinalText,
        string? InterimText,
        string? ModelTurnText,
        bool TurnComplete,
        string? ErrorMessage);

    internal static LiveServerMessage ParseServerMessage(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new LiveServerMessage(false, null, null, null, false, null);
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        bool setupComplete = root.TryGetProperty("setupComplete", out _) ||
                             root.TryGetProperty("bidiGenerateContentSetupComplete", out _);

        if (root.TryGetProperty("error", out var errorEl) &&
            errorEl.ValueKind == JsonValueKind.Object &&
            errorEl.TryGetProperty("message", out var msgEl) &&
            msgEl.ValueKind == JsonValueKind.String)
        {
            return new LiveServerMessage(setupComplete, null, null, null, true, msgEl.GetString());
        }

        bool turnComplete = false;
        string? finalText = null;
        string? interimText = null;
        string? modelTurnText = null;

        if (root.TryGetProperty("serverContent", out var contentEl) &&
            contentEl.ValueKind == JsonValueKind.Object)
        {
            if (contentEl.TryGetProperty("turnComplete", out var tcEl) &&
                tcEl.ValueKind == JsonValueKind.True)
            {
                turnComplete = true;
            }

            if (contentEl.TryGetProperty("inputTranscription", out var txEl) &&
                txEl.ValueKind == JsonValueKind.Object &&
                txEl.TryGetProperty("text", out var txTextEl) &&
                txTextEl.ValueKind == JsonValueKind.String)
            {
                finalText = txTextEl.GetString();
            }

            if (contentEl.TryGetProperty("interimInputTranscription", out var itxEl) &&
                itxEl.ValueKind == JsonValueKind.Object &&
                itxEl.TryGetProperty("text", out var itxTextEl) &&
                itxTextEl.ValueKind == JsonValueKind.String)
            {
                interimText = itxTextEl.GetString();
            }

            if (contentEl.TryGetProperty("modelTurn", out var modelTurnEl) &&
                modelTurnEl.ValueKind == JsonValueKind.Object &&
                modelTurnEl.TryGetProperty("parts", out var partsEl) &&
                partsEl.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var part in partsEl.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out var pTextEl) && pTextEl.ValueKind == JsonValueKind.String)
                    {
                        sb.Append(pTextEl.GetString());
                    }
                }
                if (sb.Length > 0)
                {
                    modelTurnText = sb.ToString();
                }
            }
        }

        return new LiveServerMessage(setupComplete, finalText, interimText, modelTurnText, turnComplete, null);
    }

    internal static string MergeFinalizedTranscript(string existing, string incoming)
    {
        if (string.IsNullOrEmpty(incoming))
        {
            return existing;
        }

        if (string.IsNullOrEmpty(existing))
        {
            return incoming;
        }

        string normExisting = NormalizeForCompare(existing);
        string normIncoming = NormalizeForCompare(incoming);

        if (string.Equals(normExisting, normIncoming, StringComparison.Ordinal))
        {
            return incoming.Length >= existing.Length ? incoming : existing;
        }

        // Cumulative update (including prepended/revised opening words like "is me..." -> "This is me...").
        if (normIncoming.Contains(normExisting, StringComparison.Ordinal))
        {
            return incoming;
        }

        // Stale shorter replay already covered by existing transcript.
        if (normExisting.Contains(normIncoming, StringComparison.Ordinal))
        {
            return existing;
        }

        // Cumulative revision where a word near the start/middle changed.
        if (SharesCumulativePrefix(normExisting, normIncoming))
        {
            return incoming;
        }

        return CombineTranscript(existing, incoming);
    }

    internal static string CombineTranscript(string finalized, string interim)
    {
        if (string.IsNullOrWhiteSpace(finalized))
        {
            return interim.TrimStart();
        }

        if (string.IsNullOrWhiteSpace(interim))
        {
            return finalized;
        }

        // If the interim text already starts with the finalized prefix (normalized), avoid duplicating.
        string normFinal = NormalizeForCompare(finalized);
        string normInterim = NormalizeForCompare(interim);
        if (normInterim.StartsWith(normFinal, StringComparison.Ordinal))
        {
            return interim;
        }

        string trimmedInterim = interim.TrimStart();
        bool needsSpace = !char.IsWhiteSpace(finalized[^1]) &&
                          !char.IsPunctuation(trimmedInterim[0]);

        return needsSpace ? $"{finalized} {trimmedInterim}" : $"{finalized}{trimmedInterim}";
    }

    private static bool SharesCumulativePrefix(string normExisting, string normIncoming)
    {
        string[] existingWords = normExisting.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] incomingWords = normIncoming.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (existingWords.Length < 2 || incomingWords.Length < 2)
        {
            return false;
        }

        // If the first 2 words match verbatim, treat as a revised cumulative transcript.
        int checkCount = Math.Min(3, Math.Min(existingWords.Length, incomingWords.Length));
        int matches = 0;
        for (int i = 0; i < checkCount; i++)
        {
            if (string.Equals(existingWords[i], incomingWords[i], StringComparison.Ordinal))
            {
                matches++;
            }
        }

        return matches >= 2;
    }

    private static string NormalizeForCompare(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool lastWasSpace = false;

        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
                lastWasSpace = false;
            }
            else if (char.IsWhiteSpace(c) && sb.Length > 0 && !lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private static async Task SendTextAsync(ClientWebSocket ws, string json, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, ct)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Abort();
        _sessionCts?.Dispose();
        _webSocket?.Dispose();
    }
}
