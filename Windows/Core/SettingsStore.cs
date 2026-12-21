using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace PulseVox.Core;

internal sealed class SettingsStore
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "PulseVox";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PulseVox.DPAPI.v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;

    public SettingsStore(string? settingsPath = null)
    {
        if (!string.IsNullOrWhiteSpace(settingsPath))
        {
            _settingsPath = settingsPath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _settingsPath = Path.Combine(appData, "PulseVox", "settings.json");
        }
    }

    public string SettingsPath => _settingsPath;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(_settingsPath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            settings.Trigger ??= new TriggerBinding();
            settings.History ??= new List<HistoryEntry>();
            if (string.IsNullOrWhiteSpace(settings.ModelId) ||
                !GeminiClient.CuratedModels.Contains(settings.ModelId, StringComparer.OrdinalIgnoreCase))
            {
                settings.ModelId = GeminiClient.DefaultModelId;
            }

            if (!string.IsNullOrWhiteSpace(settings.EncryptedApiKey))
            {
                settings.ApiKey = UnprotectString(settings.EncryptedApiKey);
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string? dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Create a snapshot so we never expose plaintext ApiKey on disk.
        var toPersist = settings.Clone();
        toPersist.EncryptedApiKey = string.IsNullOrEmpty(settings.ApiKey)
            ? string.Empty
            : ProtectString(settings.ApiKey);

        string json = JsonSerializer.Serialize(toPersist, JsonOptions);
        string tempPath = _settingsPath + ".tmp";
        File.WriteAllText(tempPath, json, Encoding.UTF8);
        File.Move(tempPath, _settingsPath, overwrite: true);

        // Keep in-memory EncryptedApiKey synced.
        settings.EncryptedApiKey = toPersist.EncryptedApiKey;
    }

    public void ApplyStartWithWindows(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry errors in restricted environments.
        }
    }

    internal static string ProtectString(string plaintext)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    internal static string UnprotectString(string base64Encrypted)
    {
        try
        {
            byte[] encrypted = Convert.FromBase64String(base64Encrypted);
            byte[] decrypted = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch
        {
            return string.Empty;
        }
    }
}
