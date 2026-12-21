using System.Text.Json.Serialization;

namespace PulseVox.Core;

public enum DictationState
{
    Idle,
    Listening,
    Processing,
    Done,
    Error
}

public enum TriggerMode
{
    PushToTalk,
    SmartToggle
}

public enum DictationStyle
{
    NaturalClean,
    Professional,
    Casual,
    Verbatim
}

public enum ChimePreset
{
    SoftGlide,
    BubblePop,
    GlassBell,
    WoodTap,
    TwoToneChime,
    SubtleClick
}

public sealed class TriggerBinding
{
    public bool IsMouseButton { get; set; }
    public int VirtualKeyCode { get; set; } = 0x81; // VK_F18
    public int MouseButton { get; set; } // 0=None, 1=XButton1, 2=XButton2, 3=Middle
    public bool RequireCtrl { get; set; }
    public bool RequireAlt { get; set; }
    public bool RequireShift { get; set; }
    public bool RequireWin { get; set; }
    public string DisplayName { get; set; } = "F18";

    public TriggerBinding Clone() => new()
    {
        IsMouseButton = IsMouseButton,
        VirtualKeyCode = VirtualKeyCode,
        MouseButton = MouseButton,
        RequireCtrl = RequireCtrl,
        RequireAlt = RequireAlt,
        RequireShift = RequireShift,
        RequireWin = RequireWin,
        DisplayName = DisplayName
    };
}

public sealed class HistoryEntry
{
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string Text { get; set; } = string.Empty;
    public string TargetApp { get; set; } = string.Empty;
    public string ModelUsed { get; set; } = string.Empty;
}

public sealed record AudioDeviceInfo(int DeviceNumber, string Name);

public sealed class AppSettings
{
    [JsonIgnore]
    public string ApiKey { get; set; } = string.Empty;

    public string EncryptedApiKey { get; set; } = string.Empty;
    public string ModelId { get; set; } = GeminiClient.DefaultModelId;
    public TriggerBinding Trigger { get; set; } = new();
    public TriggerMode TriggerMode { get; set; } = TriggerMode.PushToTalk;
    public int AudioDeviceNumber { get; set; } = -1; // -1 = Default
    public DictationStyle Style { get; set; } = DictationStyle.NaturalClean;
    public string CustomVocabulary { get; set; } = string.Empty;
    public bool UseAppContext { get; set; } = true;
    public bool PlayChimes { get; set; } = true;
    public ChimePreset ChimePreset { get; set; } = ChimePreset.SoftGlide;
    private int _chimeVolume = 25;
    public int ChimeVolume
    {
        get => _chimeVolume;
        set => _chimeVolume = Math.Clamp(value, 0, 100);
    }
    public bool KeepMicWarm { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool SuppressTriggerKey { get; set; } = true;
    private int _holdDelayMs = 200;
    public int HoldDelayMs
    {
        get => _holdDelayMs;
        set => _holdDelayMs = Math.Clamp(value, 0, 600);
    }
    public List<HistoryEntry> History { get; set; } = new();

    public AppSettings Clone() => new()
    {
        ApiKey = ApiKey,
        EncryptedApiKey = EncryptedApiKey,
        ModelId = ModelId,
        Trigger = Trigger?.Clone() ?? new TriggerBinding(),
        TriggerMode = TriggerMode,
        AudioDeviceNumber = AudioDeviceNumber,
        Style = Style,
        CustomVocabulary = CustomVocabulary,
        UseAppContext = UseAppContext,
        PlayChimes = PlayChimes,
        ChimePreset = ChimePreset,
        ChimeVolume = ChimeVolume,
        KeepMicWarm = KeepMicWarm,
        StartWithWindows = StartWithWindows,
        SuppressTriggerKey = SuppressTriggerKey,
        HoldDelayMs = HoldDelayMs,
        History = History?.Select(h => new HistoryEntry
        {
            Timestamp = h.Timestamp,
            Text = h.Text,
            TargetApp = h.TargetApp,
            ModelUsed = h.ModelUsed
        }).ToList() ?? new List<HistoryEntry>()
    };
}
