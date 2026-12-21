using System.IO;
using PulseVox.Core;
using Xunit;

namespace PulseVox.Tests;

public sealed class DictationOrchestratorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SettingsStore _settingsStore;

    public DictationOrchestratorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PulseVoxOrchTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _settingsStore = new SettingsStore(Path.Combine(_tempDir, "settings.json"));
    }

    private DictationOrchestrator CreateOrchestrator(
        AppSettings initialSettings,
        FakeInputHook hook,
        FakeAudioRecorder recorder,
        FakeTranscriptionClient client,
        FakeTextInjector injector,
        FakeChimePlayer? chime = null)
    {
        _settingsStore.Save(initialSettings);
        return new DictationOrchestrator(
            _settingsStore,
            hook,
            recorder,
            client,
            injector,
            chime ?? new FakeChimePlayer());
    }

    [Fact]
    public async Task PushToTalk_HappyPath_TransitionsThroughStatesAndInjectsText()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient { NextResult = "Dictated sentence." };
        var injector = new FakeTextInjector { ForegroundTitle = "Notepad" };
        var states = new List<DictationState>();
        var completedTcs = new TaskCompletionSource<HistoryEntry>();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.PushToTalk, HoldDelayMs = 0 },
            hook, recorder, client, injector);

        orchestrator.StateChanged += (s, _) => states.Add(s);
        orchestrator.TranscriptionCompleted += entry => completedTcs.TrySetResult(entry);
        orchestrator.Start();

        hook.FireTriggerPressed();
        Assert.Equal(DictationState.Listening, orchestrator.CurrentState);
        Assert.True(recorder.StartCalled);
        Assert.True(hook.IsRecordingActive);

        hook.FireTriggerReleased();
        var entry = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("Dictated sentence.", entry.Text);
        Assert.Equal("Notepad", entry.TargetApp);
        Assert.Equal("Dictated sentence.", injector.LastInjectedText);
        Assert.Equal(DictationState.Done, orchestrator.CurrentState);
        Assert.True(recorder.LastApplyTailBuffer);
        Assert.Contains(DictationState.Listening, states);
        Assert.Contains(DictationState.Processing, states);
        Assert.Contains(DictationState.Done, states);
    }

    [Fact]
    public async Task PushToTalk_Silence_SkipsApiAndReturnsIdle()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder
        {
            NextRecorded = new RecordedAudio(new byte[100], TimeSpan.FromMilliseconds(150), 0.001f, true)
        };
        var client = new FakeTranscriptionClient();
        var injector = new FakeTextInjector();
        var idleTcs = new TaskCompletionSource();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.PushToTalk, HoldDelayMs = 0 },
            hook, recorder, client, injector);

        orchestrator.StateChanged += (s, _) =>
        {
            if (s == DictationState.Idle && recorder.StopCalled)
            {
                idleTcs.TrySetResult();
            }
        };
        orchestrator.Start();

        hook.FireTriggerPressed();
        hook.FireTriggerReleased();
        await idleTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, client.TranscribeCallCount);
        Assert.Null(injector.LastInjectedText);
        Assert.Equal(DictationState.Idle, orchestrator.CurrentState);
    }

    [Fact]
    public async Task SmartToggle_IgnoresRelease_StopsOnSecondPress()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient { NextResult = "Toggle result." };
        var injector = new FakeTextInjector();
        var completedTcs = new TaskCompletionSource<HistoryEntry>();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.SmartToggle, HoldDelayMs = 0 },
            hook, recorder, client, injector);

        orchestrator.TranscriptionCompleted += entry => completedTcs.TrySetResult(entry);
        orchestrator.Start();

        hook.FireTriggerPressed();
        Assert.Equal(DictationState.Listening, orchestrator.CurrentState);

        hook.FireTriggerReleased();
        Assert.Equal(DictationState.Listening, orchestrator.CurrentState);
        Assert.False(recorder.StopCalled);

        hook.FireTriggerPressed();
        var entry = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("Toggle result.", entry.Text);
        Assert.False(recorder.LastApplyTailBuffer);
        Assert.Equal(DictationState.Done, orchestrator.CurrentState);
    }

    [Fact]
    public void CancelPressed_AbortsListeningAndResetsToIdle()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient();
        var injector = new FakeTextInjector();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.PushToTalk, HoldDelayMs = 0 },
            hook, recorder, client, injector);

        orchestrator.Start();
        hook.FireTriggerPressed();
        Assert.Equal(DictationState.Listening, orchestrator.CurrentState);

        hook.FireCancelPressed();
        Assert.True(recorder.CancelCalled);
        Assert.False(hook.IsRecordingActive);
        Assert.Equal(DictationState.Idle, orchestrator.CurrentState);
        Assert.Equal(0, client.TranscribeCallCount);
    }

    [Fact]
    public void TriggerPressed_WithoutApiKey_EntersErrorState()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient();
        var injector = new FakeTextInjector();
        string? errorMsg = null;

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "", TriggerMode = TriggerMode.PushToTalk, HoldDelayMs = 0 },
            hook, recorder, client, injector);

        orchestrator.StateChanged += (s, msg) =>
        {
            if (s == DictationState.Error) errorMsg = msg;
        };
        orchestrator.Start();

        hook.FireTriggerPressed();
        Assert.Equal(DictationState.Error, orchestrator.CurrentState);
        Assert.NotNull(errorMsg);
        Assert.False(recorder.StartCalled);
    }

    [Fact]
    public void TriggerPressed_WhenPaused_DoesNothing()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient();
        var injector = new FakeTextInjector();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.PushToTalk, HoldDelayMs = 0 },
            hook, recorder, client, injector);

        orchestrator.Start();
        orchestrator.IsPaused = true;

        hook.FireTriggerPressed();
        Assert.Equal(DictationState.Idle, orchestrator.CurrentState);
        Assert.False(recorder.StartCalled);
    }

    [Fact]
    public void PreWarm_TracksStartPauseAndUpdateSettings_AndUpdatesChimeVolume()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient();
        var injector = new FakeTextInjector();
        var chime = new FakeChimePlayer();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", KeepMicWarm = true, AudioDeviceNumber = 1, ChimeVolume = 25 },
            hook, recorder, client, injector, chime);

        Assert.Equal(25, chime.VolumePercent);

        orchestrator.Start();
        Assert.Equal((true, 1), recorder.PreWarmCalls.Last());

        orchestrator.IsPaused = true;
        Assert.Equal((false, 1), recorder.PreWarmCalls.Last());

        orchestrator.IsPaused = false;
        Assert.Equal((true, 1), recorder.PreWarmCalls.Last());

        var updated = orchestrator.Settings.Clone();
        updated.KeepMicWarm = false;
        updated.AudioDeviceNumber = 2;
        updated.ChimeVolume = 60;
        updated.ChimePreset = ChimePreset.GlassBell;
        orchestrator.UpdateSettings(updated);

        Assert.Equal(60, chime.VolumePercent);
        Assert.Equal(ChimePreset.GlassBell, chime.Preset);
        Assert.Equal((false, 2), recorder.PreWarmCalls.Last());

        orchestrator.PreviewChime(40);
        Assert.Equal(40, chime.LastPreviewVolume);
        Assert.Equal(ChimePreset.GlassBell, chime.LastPreviewPreset);
        Assert.False(chime.LastPreviewIncludeStop);

        orchestrator.PreviewChime(35, ChimePreset.WoodTap, includeStop: true);
        Assert.Equal(35, chime.LastPreviewVolume);
        Assert.Equal(ChimePreset.WoodTap, chime.LastPreviewPreset);
        Assert.True(chime.LastPreviewIncludeStop);
    }

    [Fact]
    public async Task QuickTap_ShorterThanHoldDelay_DoesNotStartListeningAndReplaysTrigger()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient();
        var injector = new FakeTextInjector();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.SmartToggle, HoldDelayMs = 150 },
            hook, recorder, client, injector);

        orchestrator.Start();
        hook.FireTriggerPressed();
        hook.FireTriggerReleased();

        await Task.Delay(200);

        Assert.Equal(DictationState.Idle, orchestrator.CurrentState);
        Assert.False(recorder.StartCalled);
        Assert.Equal(1, hook.ReplayCallCount);
    }

    [Fact]
    public async Task Hold_LongerThanHoldDelay_StartsListeningAndDoesNotReplayTrigger()
    {
        var hook = new FakeInputHook();
        var recorder = new FakeAudioRecorder();
        var client = new FakeTranscriptionClient { NextResult = "Held ok." };
        var injector = new FakeTextInjector();
        var listeningTcs = new TaskCompletionSource();
        var completedTcs = new TaskCompletionSource<HistoryEntry>();

        using var orchestrator = CreateOrchestrator(
            new AppSettings { ApiKey = "key-123", TriggerMode = TriggerMode.SmartToggle, HoldDelayMs = 40 },
            hook, recorder, client, injector);

        orchestrator.StateChanged += (s, _) =>
        {
            if (s == DictationState.Listening) listeningTcs.TrySetResult();
        };
        orchestrator.TranscriptionCompleted += entry => completedTcs.TrySetResult(entry);
        orchestrator.Start();

        hook.FireTriggerPressed();
        await listeningTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(DictationState.Listening, orchestrator.CurrentState);
        Assert.True(recorder.StartCalled);
        Assert.Equal(0, hook.ReplayCallCount);

        // Releasing in SmartToggle keeps listening.
        hook.FireTriggerReleased();
        Assert.Equal(DictationState.Listening, orchestrator.CurrentState);
        Assert.Equal(0, hook.ReplayCallCount);

        // Second press stops immediately and transcribes without replay.
        hook.FireTriggerPressed();
        var entry = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("Held ok.", entry.Text);
        Assert.Equal(0, hook.ReplayCallCount);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class FakeInputHook : IInputHook
    {
        public TriggerBinding Trigger { get; set; } = new();
        public bool SuppressTriggerKey { get; set; } = true;
        public bool IsRecordingActive { get; set; }
        public bool IsPaused { get; set; }
        public int ReplayCallCount { get; private set; }

        public event Action? TriggerPressed;
        public event Action? TriggerReleased;
        public event Action? CancelPressed;

        public void Install() { }
        public void BeginCapture(Action<TriggerBinding> onCaptured) { }
        public void CancelCapture() { }
        public void ReplayLastSuppressedTrigger() => ReplayCallCount++;
        public void Dispose() { }

        public void FireTriggerPressed() => TriggerPressed?.Invoke();
        public void FireTriggerReleased() => TriggerReleased?.Invoke();
        public void FireCancelPressed() => CancelPressed?.Invoke();
    }

    private sealed class FakeAudioRecorder : IAudioRecorder
    {
        public event Action<float>? LevelChanged { add { } remove { } }
        public event Action<byte[]>? PcmChunkAvailable { add { } remove { } }
        public bool IsRecording { get; private set; }
        public bool StartCalled { get; private set; }
        public bool StopCalled { get; private set; }
        public bool CancelCalled { get; private set; }
        public bool LastApplyTailBuffer { get; private set; }
        public List<(bool Enabled, int DeviceNumber)> PreWarmCalls { get; } = new();

        public RecordedAudio NextRecorded { get; set; } =
            new(new byte[200], TimeSpan.FromSeconds(1), 0.1f, false);

        public void SetPreWarm(bool enabled, int deviceNumber)
        {
            PreWarmCalls.Add((enabled, deviceNumber));
        }

        public void StartRecording(int deviceNumber)
        {
            StartCalled = true;
            IsRecording = true;
        }

        public Task<RecordedAudio> StopRecordingAsync(bool applyTailBuffer, CancellationToken ct = default)
        {
            StopCalled = true;
            LastApplyTailBuffer = applyTailBuffer;
            IsRecording = false;
            return Task.FromResult(NextRecorded);
        }

        public void CancelRecording()
        {
            CancelCalled = true;
            IsRecording = false;
        }

        public IReadOnlyList<AudioDeviceInfo> GetInputDevices() =>
            new[] { new AudioDeviceInfo(-1, "Default Input Device") };

        public void StartMicTest(int deviceNumber, Action<float> onLevel) { }
        public void StopMicTest() { }
        public void Dispose() { }
    }

    private sealed class FakeTranscriptionClient : ITranscriptionClient
    {
        public int TranscribeCallCount { get; private set; }
        public string NextResult { get; set; } = string.Empty;

        public Task<string> TranscribeAsync(
            byte[] wavBytes,
            string modelId,
            string apiKey,
            DictationStyle style,
            string customVocabulary,
            string? activeWindowTitle,
            bool useAppContext,
            CancellationToken ct = default)
        {
            TranscribeCallCount++;
            return Task.FromResult(NextResult);
        }

        public Task<(bool Ok, string Message)> TestApiConnectionAsync(string apiKey, string modelId, CancellationToken ct = default)
            => Task.FromResult((true, "OK"));

        public Task<IReadOnlyList<string>> FetchAvailableModelsAsync(string apiKey, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(new[] { "gemini-flash-latest" });

        public void Dispose() { }
    }

    private sealed class FakeTextInjector : ITextInjector
    {
        public string ForegroundTitle { get; set; } = "Test App";
        public string? LastInjectedText { get; private set; }

        public string CaptureForegroundWindowTitle() => ForegroundTitle;

        public Task InjectTextAsync(string text, CancellationToken ct = default)
        {
            LastInjectedText = text;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeChimePlayer : IChimePlayer
    {
        public int VolumePercent { get; set; } = 25;
        public ChimePreset Preset { get; set; } = ChimePreset.SoftGlide;
        public int? LastPreviewVolume { get; private set; }
        public ChimePreset? LastPreviewPreset { get; private set; }
        public bool LastPreviewIncludeStop { get; private set; }
        public void PlayStart() { }
        public void PlayStop() { }
        public void PlayError() { }
        public void PlayPreview(int volumePercent, ChimePreset preset, bool includeStop = false)
        {
            LastPreviewVolume = volumePercent;
            LastPreviewPreset = preset;
            LastPreviewIncludeStop = includeStop;
        }
    }
}
