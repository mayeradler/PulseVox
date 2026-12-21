using System.IO;
using PulseVox.Core;
using Xunit;

namespace PulseVox.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public SettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PulseVoxTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    [Fact]
    public void SaveAndLoad_EncryptsApiKeyWithDpapi_AndNeverWritesPlaintext()
    {
        const string secretKey = "AIzaSy-SUPER-SECRET-TEST-KEY-987654";
        var store = new SettingsStore(_settingsPath);

        var original = new AppSettings
        {
            ApiKey = secretKey,
            ModelId = "gemini-transcribe-live-1",
            Trigger = new TriggerBinding
            {
                IsMouseButton = true,
                MouseButton = 1,
                DisplayName = "Mouse 4"
            },
            TriggerMode = TriggerMode.SmartToggle,
            AudioDeviceNumber = 2,
            Style = DictationStyle.Professional,
            CustomVocabulary = "Kubernetes, gRPC, Antigravity",
            UseAppContext = false,
            PlayChimes = false,
            StartWithWindows = true,
            SuppressTriggerKey = false,
            History = new List<HistoryEntry>
            {
                new()
                {
                    Timestamp = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc),
                    Text = "Hello world.",
                    TargetApp = "Visual Studio Code",
                    ModelUsed = "gemini-3.8-flash"
                }
            }
        };

        store.Save(original);

        string rawJson = File.ReadAllText(_settingsPath);
        Assert.DoesNotContain(secretKey, rawJson, StringComparison.Ordinal);
        Assert.Contains("EncryptedApiKey", rawJson, StringComparison.Ordinal);

        var loaded = store.Load();
        Assert.Equal(secretKey, loaded.ApiKey);
        Assert.Equal("gemini-transcribe-live-1", loaded.ModelId);
        Assert.True(loaded.Trigger.IsMouseButton);
        Assert.Equal(1, loaded.Trigger.MouseButton);
        Assert.Equal("Mouse 4", loaded.Trigger.DisplayName);
        Assert.Equal(TriggerMode.SmartToggle, loaded.TriggerMode);
        Assert.Equal(2, loaded.AudioDeviceNumber);
        Assert.Equal(DictationStyle.Professional, loaded.Style);
        Assert.Equal("Kubernetes, gRPC, Antigravity", loaded.CustomVocabulary);
        Assert.False(loaded.UseAppContext);
        Assert.False(loaded.PlayChimes);
        Assert.True(loaded.StartWithWindows);
        Assert.False(loaded.SuppressTriggerKey);
        Assert.Single(loaded.History);
        Assert.Equal("Hello world.", loaded.History[0].Text);
    }

    [Fact]
    public void Load_WhenFileMissing_ReturnsDefaults()
    {
        var store = new SettingsStore(Path.Combine(_tempDir, "nonexistent.json"));
        var loaded = store.Load();

        Assert.Equal("gemini-transcribe-1", loaded.ModelId);
        Assert.Equal(0x81, loaded.Trigger.VirtualKeyCode);
        Assert.Equal("F18", loaded.Trigger.DisplayName);
        Assert.Equal(TriggerMode.PushToTalk, loaded.TriggerMode);
        Assert.Equal(DictationStyle.NaturalClean, loaded.Style);
        Assert.Equal(string.Empty, loaded.ApiKey);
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
}
