namespace PulseVox.Core;

internal sealed record RecordedAudio(
    byte[] WavBytes,
    TimeSpan Duration,
    float PeakRms,
    bool IsSilence);

internal interface IInputHook : IDisposable
{
    TriggerBinding Trigger { get; set; }
    bool SuppressTriggerKey { get; set; }
    bool IsRecordingActive { get; set; }
    bool IsPaused { get; set; }

    event Action? TriggerPressed;
    event Action? TriggerReleased;
    event Action? CancelPressed;

    void Install();
    void BeginCapture(Action<TriggerBinding> onCaptured);
    void CancelCapture();
    void ReplayLastSuppressedTrigger();
}

internal interface IAudioRecorder : IDisposable
{
    event Action<float>? LevelChanged;
    event Action<byte[]>? PcmChunkAvailable;
    bool IsRecording { get; }

    void StartRecording(int deviceNumber);
    Task<RecordedAudio> StopRecordingAsync(bool applyTailBuffer, CancellationToken ct = default);
    void CancelRecording();
    void SetPreWarm(bool enabled, int deviceNumber);
    IReadOnlyList<AudioDeviceInfo> GetInputDevices();
    void StartMicTest(int deviceNumber, Action<float> onLevel);
    void StopMicTest();
}

internal interface ITranscriptionClient : IDisposable
{
    Task<string> TranscribeAsync(
        byte[] wavBytes,
        string modelId,
        string apiKey,
        DictationStyle style,
        string customVocabulary,
        string? activeWindowTitle,
        bool useAppContext,
        CancellationToken ct = default);

    Task<(bool Ok, string Message)> TestApiConnectionAsync(
        string apiKey,
        string modelId,
        CancellationToken ct = default);

    Task<IReadOnlyList<string>> FetchAvailableModelsAsync(
        string apiKey,
        CancellationToken ct = default);
}

internal interface ITextInjector
{
    string CaptureForegroundWindowTitle();
    Task InjectTextAsync(string text, CancellationToken ct = default);
}

internal interface IChimePlayer
{
    int VolumePercent { get; set; }
    ChimePreset Preset { get; set; }
    void PlayStart();
    void PlayStop();
    void PlayError();
    void PlayPreview(int volumePercent, ChimePreset preset, bool includeStop = false);
}
