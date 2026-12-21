namespace PulseVox.Core;

public sealed class DictationOrchestrator : IDisposable
{
    private const int MaxHistoryEntries = 100;

    private readonly SettingsStore _settingsStore;
    private readonly IInputHook _inputHook;
    private readonly IAudioRecorder _audioRecorder;
    private readonly ITranscriptionClient _transcriptionClient;
    private readonly ITextInjector _textInjector;
    private readonly IChimePlayer _chimePlayer;
    private readonly Func<ILiveTranscriptionSession> _liveSessionFactory;

    private readonly object _stateSync = new();
    private AppSettings _settings;
    private DictationState _currentState = DictationState.Idle;
    private bool _isPaused;
    private bool _started;
    private bool _disposed;

    private CancellationTokenSource? _activeCts;
    private CancellationTokenSource? _pendingHoldCts;
    private ILiveTranscriptionSession? _activeLiveSession;
    private bool _hasPendingHold;
    private string _activeWindowTitle = string.Empty;

    public AppSettings Settings => _settings;
    public bool IsLiveMode => GeminiClient.IsLiveModel(_settings.ModelId);

    public DictationState CurrentState
    {
        get
        {
            lock (_stateSync)
            {
                return _currentState;
            }
        }
    }

    public bool IsPaused
    {
        get
        {
            lock (_stateSync)
            {
                return _isPaused;
            }
        }
        set
        {
            bool shouldCancel = false;
            lock (_stateSync)
            {
                _isPaused = value;
                _inputHook.IsPaused = value;
                if (value && _currentState == DictationState.Listening)
                {
                    shouldCancel = true;
                }
            }

            if (shouldCancel)
            {
                CancelActiveDictation();
            }

            try
            {
                _audioRecorder.SetPreWarm(!value && _settings.KeepMicWarm, _settings.AudioDeviceNumber);
            }
            catch
            {
                // Non-critical pre-warm failure; StartRecording will reopen on demand.
            }
        }
    }

    public event Action<DictationState, string?>? StateChanged;
    public event Action<float>? AudioLevelChanged;
    public event Action<string>? LiveTranscriptChanged;
    public event Action<HistoryEntry>? TranscriptionCompleted;

    public DictationOrchestrator()
        : this(
            new SettingsStore(),
            new GlobalInputHook(),
            new AudioRecorder(),
            new GeminiClient(),
            new TextInjector(),
            new ChimePlayer(),
            () => new GeminiLiveSession())
    {
    }

    internal DictationOrchestrator(
        SettingsStore settingsStore,
        IInputHook inputHook,
        IAudioRecorder audioRecorder,
        ITranscriptionClient transcriptionClient,
        ITextInjector textInjector,
        IChimePlayer chimePlayer,
        Func<ILiveTranscriptionSession>? liveSessionFactory = null)
    {
        _settingsStore = settingsStore;
        _inputHook = inputHook;
        _audioRecorder = audioRecorder;
        _transcriptionClient = transcriptionClient;
        _textInjector = textInjector;
        _chimePlayer = chimePlayer;
        _liveSessionFactory = liveSessionFactory ?? (() => new GeminiLiveSession());

        _settings = _settingsStore.Load();
        _chimePlayer.VolumePercent = Math.Clamp(_settings.ChimeVolume, 0, 100);
        _chimePlayer.Preset = _settings.ChimePreset;
        _inputHook.IsPaused = _isPaused;
        ApplySettingsToHook(_settings);

        _inputHook.TriggerPressed += OnTriggerPressed;
        _inputHook.TriggerReleased += OnTriggerReleased;
        _inputHook.CancelPressed += OnCancelPressed;
        _audioRecorder.LevelChanged += OnAudioLevelChanged;
        _audioRecorder.PcmChunkAvailable += OnPcmChunkAvailable;
    }

    public void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _inputHook.Install();
        try
        {
            _audioRecorder.SetPreWarm(!_isPaused && _settings.KeepMicWarm, _settings.AudioDeviceNumber);
        }
        catch
        {
            // Non-critical pre-warm failure; StartRecording will reopen on demand.
        }
        SetState(DictationState.Idle, null);
    }

    public void UpdateSettings(AppSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        _settings = updated;
        _chimePlayer.VolumePercent = Math.Clamp(_settings.ChimeVolume, 0, 100);
        _chimePlayer.Preset = _settings.ChimePreset;
        ApplySettingsToHook(_settings);
        _settingsStore.Save(_settings);
        _settingsStore.ApplyStartWithWindows(_settings.StartWithWindows);
        try
        {
            _audioRecorder.SetPreWarm(!_isPaused && _settings.KeepMicWarm, _settings.AudioDeviceNumber);
        }
        catch
        {
            // Non-critical pre-warm failure; StartRecording will reopen on demand.
        }
    }

    public void BeginCaptureTrigger(Action<TriggerBinding> onCaptured)
    {
        ArgumentNullException.ThrowIfNull(onCaptured);
        _inputHook.BeginCapture(onCaptured);
    }

    public void CancelCaptureTrigger()
    {
        _inputHook.CancelCapture();
    }

    public void CancelActiveDictation()
    {
        CancellationTokenSource? ctsToCancel;
        CancellationTokenSource? holdCtsToCancel;
        ILiveTranscriptionSession? liveToCancel;
        bool wasActive;

        lock (_stateSync)
        {
            wasActive = _currentState is DictationState.Listening or DictationState.Processing;
            ctsToCancel = _activeCts;
            _activeCts = null;
            holdCtsToCancel = _pendingHoldCts;
            _pendingHoldCts = null;
            _hasPendingHold = false;
            liveToCancel = _activeLiveSession;
            _activeLiveSession = null;
            _inputHook.IsRecordingActive = false;
        }

        if (liveToCancel is not null)
        {
            liveToCancel.TranscriptUpdated -= OnLiveTranscriptUpdated;
            liveToCancel.Dispose();
        }
        holdCtsToCancel?.Cancel();
        holdCtsToCancel?.Dispose();
        ctsToCancel?.Cancel();
        ctsToCancel?.Dispose();
        _audioRecorder.CancelRecording();

        if (wasActive)
        {
            SetState(DictationState.Idle, null);
        }
    }

    public IReadOnlyList<AudioDeviceInfo> GetInputDevices()
    {
        return _audioRecorder.GetInputDevices();
    }

    public Task<(bool Ok, string Message)> TestApiConnectionAsync(
        string apiKey,
        string modelId,
        CancellationToken ct = default)
    {
        return _transcriptionClient.TestApiConnectionAsync(apiKey, modelId, ct);
    }

    public Task<IReadOnlyList<string>> FetchAvailableModelsAsync(
        string apiKey,
        CancellationToken ct = default)
    {
        return _transcriptionClient.FetchAvailableModelsAsync(apiKey, ct);
    }

    public void StartMicTest(int deviceNumber, Action<float> onLevel)
    {
        _audioRecorder.StartMicTest(deviceNumber, onLevel);
    }

    public void StopMicTest()
    {
        _audioRecorder.StopMicTest();
    }

    public void PreviewChime(int volumePercent)
    {
        PreviewChime(volumePercent, _settings.ChimePreset, includeStop: false);
    }

    public void PreviewChime(int volumePercent, ChimePreset preset, bool includeStop = false)
    {
        _chimePlayer.PlayPreview(Math.Clamp(volumePercent, 0, 100), preset, includeStop);
    }

    private void OnTriggerPressed()
    {
        if (_disposed || IsPaused)
        {
            return;
        }

        DictationState state = CurrentState;
        if (_settings.TriggerMode == TriggerMode.SmartToggle && state == DictationState.Listening)
        {
            _ = StopAndTranscribeAsync(applyTailBuffer: false);
            return;
        }

        if (state is DictationState.Idle or DictationState.Done or DictationState.Error)
        {
            int holdMs = Math.Clamp(_settings.HoldDelayMs, 0, 600);
            if (holdMs == 0)
            {
                TryStartListening();
                return;
            }

            CancellationTokenSource holdCts;
            CancellationTokenSource? oldHoldCts;
            lock (_stateSync)
            {
                oldHoldCts = _pendingHoldCts;
                holdCts = new CancellationTokenSource();
                _pendingHoldCts = holdCts;
                _hasPendingHold = true;
            }

            oldHoldCts?.Cancel();
            oldHoldCts?.Dispose();

            _ = WaitHoldDelayThenStartAsync(holdCts, holdMs);
        }
    }

    private async Task WaitHoldDelayThenStartAsync(CancellationTokenSource holdCts, int holdMs)
    {
        try
        {
            await Task.Delay(holdMs, holdCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_stateSync)
        {
            if (!ReferenceEquals(_pendingHoldCts, holdCts))
            {
                return;
            }

            _pendingHoldCts = null;
            _hasPendingHold = false;
        }

        holdCts.Dispose();

        if (!_disposed && !IsPaused)
        {
            TryStartListening();
        }
    }

    private void OnTriggerReleased()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource? holdCtsToCancel = null;
        bool wasPendingHold = false;

        lock (_stateSync)
        {
            if (_hasPendingHold)
            {
                wasPendingHold = true;
                holdCtsToCancel = _pendingHoldCts;
                _pendingHoldCts = null;
                _hasPendingHold = false;
            }
        }

        if (wasPendingHold)
        {
            holdCtsToCancel?.Cancel();
            holdCtsToCancel?.Dispose();
            _inputHook.ReplayLastSuppressedTrigger();
            return;
        }

        if (_settings.TriggerMode == TriggerMode.PushToTalk && CurrentState == DictationState.Listening)
        {
            _ = StopAndTranscribeAsync(applyTailBuffer: true);
        }
    }

    private void OnCancelPressed()
    {
        CancelActiveDictation();
    }

    private void OnAudioLevelChanged(float level)
    {
        if (CurrentState == DictationState.Listening)
        {
            AudioLevelChanged?.Invoke(level);
        }
    }

    private void OnPcmChunkAvailable(byte[] pcmBytes)
    {
        ILiveTranscriptionSession? session;
        lock (_stateSync)
        {
            session = _activeLiveSession;
        }

        session?.EnqueuePcmChunk(pcmBytes);
    }

    private void OnLiveTranscriptUpdated(string transcript)
    {
        if (CurrentState == DictationState.Listening)
        {
            LiveTranscriptChanged?.Invoke(transcript);
        }
    }

    private void TryStartListening()
    {
        if (IsPaused)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            if (_settings.PlayChimes)
            {
                _chimePlayer.PlayError();
            }
            SetState(DictationState.Error, "Add your Gemini API key in Settings.");
            return;
        }

        CancellationTokenSource cts;
        ILiveTranscriptionSession? liveSession = null;
        AppSettings snapshot;
        lock (_stateSync)
        {
            if (_currentState is DictationState.Listening or DictationState.Processing)
            {
                return;
            }

            snapshot = _settings.Clone();
            _activeCts?.Dispose();
            cts = new CancellationTokenSource();
            _activeCts = cts;
            _activeWindowTitle = _textInjector.CaptureForegroundWindowTitle();
            _inputHook.IsRecordingActive = true;
            _currentState = DictationState.Listening;

            if (GeminiClient.IsLiveModel(snapshot.ModelId))
            {
                liveSession = _liveSessionFactory();
                liveSession.TranscriptUpdated += OnLiveTranscriptUpdated;
                _activeLiveSession = liveSession;
            }
        }

        try
        {
            liveSession?.Start(
                snapshot.ModelId,
                snapshot.ApiKey,
                snapshot.Style,
                snapshot.CustomVocabulary,
                cts.Token);

            _audioRecorder.StartRecording(snapshot.AudioDeviceNumber);
            if (snapshot.PlayChimes)
            {
                _chimePlayer.PlayStart();
            }
            StateChanged?.Invoke(DictationState.Listening, null);
        }
        catch (Exception ex)
        {
            lock (_stateSync)
            {
                _inputHook.IsRecordingActive = false;
                if (ReferenceEquals(_activeCts, cts))
                {
                    _activeCts = null;
                }
                if (ReferenceEquals(_activeLiveSession, liveSession))
                {
                    _activeLiveSession = null;
                }
            }
            if (liveSession is not null)
            {
                liveSession.TranscriptUpdated -= OnLiveTranscriptUpdated;
                liveSession.Dispose();
            }
            cts.Dispose();

            if (snapshot.PlayChimes)
            {
                _chimePlayer.PlayError();
            }
            SetState(DictationState.Error, $"Microphone error: {ex.Message}");
        }
    }

    private async Task StopAndTranscribeAsync(bool applyTailBuffer)
    {
        CancellationTokenSource? cts;
        ILiveTranscriptionSession? liveSession;
        string targetWindow;
        AppSettings snapshot;

        lock (_stateSync)
        {
            if (_currentState != DictationState.Listening)
            {
                return;
            }

            cts = _activeCts;
            liveSession = _activeLiveSession;
            _activeLiveSession = null;
            targetWindow = _activeWindowTitle;
            snapshot = _settings.Clone();
            _inputHook.IsRecordingActive = false;
            _currentState = DictationState.Processing;
        }

        if (cts is null)
        {
            SetState(DictationState.Idle, null);
            return;
        }

        if (snapshot.PlayChimes)
        {
            _chimePlayer.PlayStop();
        }

        StateChanged?.Invoke(DictationState.Processing, null);

        try
        {
            RecordedAudio recorded = await _audioRecorder.StopRecordingAsync(applyTailBuffer, cts.Token)
                .ConfigureAwait(false);

            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (recorded.IsSilence || recorded.WavBytes.Length == 0)
            {
                if (liveSession is not null)
                {
                    liveSession.TranscriptUpdated -= OnLiveTranscriptUpdated;
                    liveSession.Dispose();
                    liveSession = null;
                }
                ClearActiveCts(cts);
                SetState(DictationState.Idle, null);
                return;
            }

            string text;
            if (liveSession is not null)
            {
                liveSession.TranscriptUpdated -= OnLiveTranscriptUpdated;
                try
                {
                    text = await liveSession.FinishAsync(cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    liveSession.Dispose();
                    liveSession = null;
                }
            }
            else
            {
                text = await _transcriptionClient.TranscribeAsync(
                    recorded.WavBytes,
                    snapshot.ModelId,
                    snapshot.ApiKey,
                    snapshot.Style,
                    snapshot.CustomVocabulary,
                    targetWindow,
                    snapshot.UseAppContext,
                    cts.Token).ConfigureAwait(false);
            }

            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                ClearActiveCts(cts);
                SetState(DictationState.Idle, null);
                return;
            }

            await _textInjector.InjectTextAsync(text, cts.Token).ConfigureAwait(false);

            var entry = new HistoryEntry
            {
                Timestamp = DateTime.UtcNow,
                Text = text,
                TargetApp = targetWindow,
                ModelUsed = snapshot.ModelId
            };

            lock (_stateSync)
            {
                _settings.History.Insert(0, entry);
                if (_settings.History.Count > MaxHistoryEntries)
                {
                    _settings.History.RemoveRange(MaxHistoryEntries, _settings.History.Count - MaxHistoryEntries);
                }
            }

            _settingsStore.Save(_settings);
            ClearActiveCts(cts);

            TranscriptionCompleted?.Invoke(entry);
            SetState(DictationState.Done, text);
        }
        catch (OperationCanceledException)
        {
            if (liveSession is not null)
            {
                liveSession.TranscriptUpdated -= OnLiveTranscriptUpdated;
                liveSession.Dispose();
            }
            ClearActiveCts(cts);
            SetState(DictationState.Idle, null);
        }
        catch (Exception ex)
        {
            if (liveSession is not null)
            {
                liveSession.TranscriptUpdated -= OnLiveTranscriptUpdated;
                liveSession.Dispose();
            }
            ClearActiveCts(cts);
            if (snapshot.PlayChimes)
            {
                _chimePlayer.PlayError();
            }
            SetState(DictationState.Error, ex.Message);
        }
    }

    private void ClearActiveCts(CancellationTokenSource cts)
    {
        lock (_stateSync)
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                _activeCts = null;
            }
        }
        cts.Dispose();
    }

    private void ApplySettingsToHook(AppSettings settings)
    {
        _inputHook.Trigger = settings.Trigger?.Clone() ?? new TriggerBinding();
        _inputHook.SuppressTriggerKey = settings.SuppressTriggerKey;
    }

    private void SetState(DictationState state, string? message)
    {
        lock (_stateSync)
        {
            _currentState = state;
        }
        StateChanged?.Invoke(state, message);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _inputHook.TriggerPressed -= OnTriggerPressed;
        _inputHook.TriggerReleased -= OnTriggerReleased;
        _inputHook.CancelPressed -= OnCancelPressed;
        _audioRecorder.LevelChanged -= OnAudioLevelChanged;
        _audioRecorder.PcmChunkAvailable -= OnPcmChunkAvailable;

        CancelActiveDictation();
        _audioRecorder.Dispose();
        _inputHook.Dispose();
        _transcriptionClient.Dispose();
    }
}
