using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using PulseVox.Core;

namespace PulseVox.UI;

public partial class SettingsWindow : Window
{
    private static readonly string[] DefaultModels =
    [
        "gemini-flash-latest",
        "gemini-3.8-flash",
        "gemini-transcribe-1"
    ];

    private readonly DictationOrchestrator _orchestrator;
    private readonly ObservableCollection<HistoryDisplayItem> _historyItems = new();
    private readonly DispatcherTimer _feedbackTimer;

    private TriggerBinding _workingTrigger = new();
    private bool _isCapturingTrigger;
    private bool _isTestingMic;
    private bool _allowClose;
    private bool _suppressApiKeyEvent;
    private bool _isRefreshing;

    public SettingsWindow(DictationOrchestrator orchestrator)
    {
        _orchestrator = orchestrator;
        InitializeComponent();

        HistoryList.ItemsSource = _historyItems;
        AppVersionText.Text = $"v{FeedbackLinks.GetAppVersion()}";

        _feedbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2.5)
        };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            SaveFeedbackText.Text = string.Empty;
        };

        RefreshFromSettings();
    }

    public void RefreshFromSettings()
    {
        _isRefreshing = true;
        try
        {
            var s = _orchestrator.Settings;

            _suppressApiKeyEvent = true;
            ApiKeyBox.Password = s.ApiKey ?? string.Empty;
            _suppressApiKeyEvent = false;

            // Models
            var existingModels = ModelComboBox.Items.Cast<object>().Select(x => x.ToString() ?? string.Empty).ToList();
            if (existingModels.Count == 0)
            {
                foreach (var model in DefaultModels)
                {
                    ModelComboBox.Items.Add(model);
                }
            }

            string currentModel = string.IsNullOrWhiteSpace(s.ModelId) ? DefaultModels[0] : s.ModelId;
            if (!ModelComboBox.Items.Cast<object>().Any(x => string.Equals(x.ToString(), currentModel, StringComparison.OrdinalIgnoreCase)))
            {
                ModelComboBox.Items.Insert(0, currentModel);
            }
            ModelComboBox.Text = currentModel;

            // Trigger
            _workingTrigger = CloneTrigger(s.Trigger);
            KeycapText.Text = string.IsNullOrWhiteSpace(_workingTrigger.DisplayName) ? "F18" : _workingTrigger.DisplayName;
            SelectComboByTag(TriggerModeComboBox, s.TriggerMode.ToString());
            int holdMs = Math.Clamp(s.HoldDelayMs, 0, 500);
            HoldDelaySlider.Value = holdMs;
            UpdateHoldDelayText(holdMs);

            // Audio devices
            PopulateAudioDevices(s.AudioDeviceNumber);
            KeepMicWarmToggle.IsChecked = s.KeepMicWarm;

            // Dictation quality & behavior
            SelectComboByTag(StyleComboBox, s.Style.ToString());
            VocabularyBox.Text = s.CustomVocabulary ?? string.Empty;
            AppContextToggle.IsChecked = s.UseAppContext;
            PlayChimesToggle.IsChecked = s.PlayChimes;
            SelectComboByTag(ChimeSoundComboBox, s.ChimePreset.ToString());
            int vol = Math.Clamp(s.ChimeVolume, 0, 100);
            ChimeVolumeSlider.Value = vol;
            ChimeVolumeText.Text = $"{vol}%";
            UpdateChimeVolumePanelState();
            SuppressKeyToggle.IsChecked = s.SuppressTriggerKey;
            StartWithWindowsToggle.IsChecked = s.StartWithWindows;

            UpdateHeaderStatus();
            RefreshHistoryList(s.History);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    public void OnTranscriptionCompleted(HistoryEntry entry)
    {
        RefreshHistoryList(_orchestrator.Settings.History);
    }

    public void ForceClose()
    {
        StopMicTestIfRunning();
        CancelTriggerCaptureIfRunning();
        _allowClose = true;
        Close();
    }

    private void PopulateAudioDevices(int selectedDeviceNumber)
    {
        IReadOnlyList<AudioDeviceInfo> devices;
        try
        {
            devices = _orchestrator.GetInputDevices();
        }
        catch
        {
            devices = [new AudioDeviceInfo(-1, "System Default Microphone")];
        }

        MicComboBox.ItemsSource = devices;

        var match = devices.FirstOrDefault(d => d.DeviceNumber == selectedDeviceNumber);
        MicComboBox.SelectedItem = match ?? devices.FirstOrDefault();
    }

    private void RefreshHistoryList(IList<HistoryEntry>? history)
    {
        _historyItems.Clear();

        if (history is null || history.Count == 0)
        {
            NoHistoryText.Visibility = Visibility.Visible;
            return;
        }

        NoHistoryText.Visibility = Visibility.Collapsed;

        foreach (var entry in history.OrderByDescending(h => h.Timestamp).Take(25))
        {
            _historyItems.Add(new HistoryDisplayItem(entry));
        }
    }

    private void UpdateHeaderStatus()
    {
        if (_orchestrator.IsPaused)
        {
            HeaderStatusBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x1F, 0xF5, 0x9E, 0x0B));
            HeaderStatusBadge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0xF5, 0x9E, 0x0B));
            HeaderStatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B));
            HeaderStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFC, 0xD3, 0x4D));
            HeaderStatusText.Text = "Paused";
        }
        else if (string.IsNullOrWhiteSpace(_orchestrator.Settings.ApiKey))
        {
            HeaderStatusBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x1F, 0x63, 0x66, 0xF1));
            HeaderStatusBadge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0x63, 0x66, 0xF1));
            HeaderStatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x81, 0x8C, 0xF8));
            HeaderStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC7, 0xD2, 0xFE));
            HeaderStatusText.Text = "Setup Required";
        }
        else
        {
            HeaderStatusBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x1A, 0x22, 0xC5, 0x5E));
            HeaderStatusBadge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x44, 0x22, 0xC5, 0x5E));
            HeaderStatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E));
            HeaderStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x86, 0xEF, 0xAC));
            HeaderStatusText.Text = "Ready";
        }
    }

    private void OnGetApiKeyNavigate(object sender, RequestNavigateEventArgs e)
    {
        FeedbackLinks.OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void OnReportBugClick(object sender, RoutedEventArgs e)
    {
        string modelId = ModelComboBox.Text.Trim();
        FeedbackLinks.OpenUrl(FeedbackLinks.BuildBugReportUrl(modelId: modelId));
    }

    private void OnSendFeedbackClick(object sender, RoutedEventArgs e)
    {
        FeedbackLinks.OpenUrl(FeedbackLinks.BuildFeedbackUrl());
    }

    private void OnApiKeyChanged(object sender, RoutedEventArgs e)
    {
        if (!_suppressApiKeyEvent)
        {
            ConnectionStatusBanner.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnTestConnectionClick(object sender, RoutedEventArgs e)
    {
        string apiKey = ApiKeyBox.Password.Trim();
        string modelId = ModelComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(modelId))
        {
            modelId = DefaultModels[0];
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            ShowConnectionStatus(false, "Please enter your Google AI Studio API key first.");
            return;
        }

        TestConnectionButton.IsEnabled = false;
        TestConnectionButton.Content = "Testing...";
        ConnectionStatusBanner.Visibility = Visibility.Collapsed;

        try
        {
            var (ok, message) = await _orchestrator.TestApiConnectionAsync(apiKey, modelId);
            ShowConnectionStatus(ok, message);
        }
        catch (Exception ex)
        {
            ShowConnectionStatus(false, ex.Message);
        }
        finally
        {
            TestConnectionButton.IsEnabled = true;
            TestConnectionButton.Content = "Test Connection";
        }
    }

    private void ShowConnectionStatus(bool ok, string message)
    {
        ConnectionStatusBanner.Visibility = Visibility.Visible;
        if (ok)
        {
            ConnectionStatusBanner.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x1C, 0x22, 0xC5, 0x5E));
            ConnectionStatusBanner.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0x22, 0xC5, 0x5E));
            ConnectionStatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0x80));
            ConnectionStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xBB, 0xF7, 0xD0));
        }
        else
        {
            ConnectionStatusBanner.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x20, 0xF8, 0x71, 0x71));
            ConnectionStatusBanner.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0xF8, 0x71, 0x71));
            ConnectionStatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF8, 0x71, 0x71));
            ConnectionStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFE, 0xCA, 0xCA));
        }

        ConnectionStatusText.Text = string.IsNullOrWhiteSpace(message)
            ? (ok ? "Connected to Gemini API." : "Connection failed.")
            : message;
    }

    private async void OnRefreshModelsClick(object sender, RoutedEventArgs e)
    {
        string apiKey = ApiKeyBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            ShowConnectionStatus(false, "Enter an API key to fetch available models.");
            return;
        }

        RefreshModelsButton.IsEnabled = false;
        RefreshModelsButton.Content = "Loading...";
        string currentSelection = ModelComboBox.Text.Trim();

        try
        {
            var models = await _orchestrator.FetchAvailableModelsAsync(apiKey);
            if (models.Count > 0)
            {
                ModelComboBox.Items.Clear();
                foreach (var m in models)
                {
                    ModelComboBox.Items.Add(m);
                }

                ModelComboBox.Text = models.Contains(currentSelection)
                    ? currentSelection
                    : models[0];

                ShowConnectionStatus(true, $"Loaded {models.Count} models from Google AI Studio.");
            }
            else
            {
                ShowConnectionStatus(false, "No compatible models returned by the API.");
            }
        }
        catch (Exception ex)
        {
            ShowConnectionStatus(false, $"Could not fetch models: {ex.Message}");
        }
        finally
        {
            RefreshModelsButton.IsEnabled = true;
            RefreshModelsButton.Content = "Refresh Models";
        }
    }

    private void OnChangeTriggerClick(object sender, RoutedEventArgs e)
    {
        if (_isCapturingTrigger)
        {
            CancelTriggerCaptureIfRunning();
            return;
        }

        _isCapturingTrigger = true;
        ChangeTriggerButton.Content = "Cancel Capture";
        CaptureHintText.Text = "Press any key or mouse button... (Esc to cancel)";
        CaptureHintText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA5, 0xB4, 0xFC));
        KeycapBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x63, 0x66, 0xF1));
        KeycapText.Text = "...";

        _orchestrator.BeginCaptureTrigger(binding =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _isCapturingTrigger = false;
                _workingTrigger = CloneTrigger(binding);
                KeycapText.Text = string.IsNullOrWhiteSpace(_workingTrigger.DisplayName)
                    ? "F18"
                    : _workingTrigger.DisplayName;
                ResetCaptureVisuals();
            });
        });
    }

    private void CancelTriggerCaptureIfRunning()
    {
        if (!_isCapturingTrigger)
        {
            return;
        }

        _isCapturingTrigger = false;
        _orchestrator.CancelCaptureTrigger();
        KeycapText.Text = string.IsNullOrWhiteSpace(_workingTrigger.DisplayName)
            ? "F18"
            : _workingTrigger.DisplayName;
        ResetCaptureVisuals();
    }

    private void ResetCaptureVisuals()
    {
        ChangeTriggerButton.Content = "Change Trigger";
        CaptureHintText.Text = "Click to bind any key, F13–F24, or mouse button.";
        CaptureHintText.Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
        KeycapBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3D, 0x46, 0x63));
    }

    private void OnTestMicClick(object sender, RoutedEventArgs e)
    {
        if (_isTestingMic)
        {
            StopMicTestIfRunning();
            return;
        }

        int deviceNumber = MicComboBox.SelectedItem is AudioDeviceInfo info ? info.DeviceNumber : -1;
        _isTestingMic = true;
        TestMicButton.Content = "Stop Test";
        MicStatusText.Text = "Listening to microphone... speak to check levels.";

        try
        {
            _orchestrator.StartMicTest(deviceNumber, level =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_isTestingMic)
                    {
                        return;
                    }

                    double trackWidth = MicMeterTrack.ActualWidth;
                    double normalized = Math.Clamp(Math.Pow(level, 0.65) * 1.15, 0.0, 1.0);
                    MicMeterFill.Width = trackWidth * normalized;
                });
            });
        }
        catch (Exception ex)
        {
            StopMicTestIfRunning();
            MicStatusText.Text = $"Mic test failed: {ex.Message}";
        }
    }

    private void StopMicTestIfRunning()
    {
        if (!_isTestingMic)
        {
            return;
        }

        _isTestingMic = false;
        try
        {
            _orchestrator.StopMicTest();
        }
        catch
        {
            // Ignore cleanup errors.
        }

        TestMicButton.Content = "Test Mic";
        MicMeterFill.Width = 0;
        MicStatusText.Text = "Click Test Mic to verify your input level.";
    }

    private async void OnCopyHistoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string text)
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(text);
            btn.Content = "Copied!";
            await Task.Delay(1200);
            btn.Content = "Copy";
        }
        catch
        {
            btn.Content = "Error";
            await Task.Delay(1200);
            btn.Content = "Copy";
        }
    }

    private void OnHoldDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HoldDelayText is null)
        {
            return;
        }

        int holdMs = Math.Clamp((int)Math.Round(e.NewValue), 0, 500);
        UpdateHoldDelayText(holdMs);
    }

    private void UpdateHoldDelayText(int holdMs)
    {
        HoldDelayText.Text = holdMs == 0 ? "Off (Instant)" : $"{holdMs} ms";
    }

    private void OnPlayChimesToggled(object sender, RoutedEventArgs e)
    {
        UpdateChimeVolumePanelState();
    }

    private void UpdateChimeVolumePanelState()
    {
        if (ChimeVolumePanel is null || PlayChimesToggle is null)
        {
            return;
        }

        bool enabled = PlayChimesToggle.IsChecked == true;
        ChimeVolumePanel.IsEnabled = enabled;
        ChimeVolumePanel.Opacity = enabled ? 1.0 : 0.45;
    }

    private void OnChimeVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ChimeVolumeText is null)
        {
            return;
        }

        int vol = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        ChimeVolumeText.Text = $"{vol}%";
    }

    private void OnChimeSoundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing || !IsLoaded || _orchestrator is null || ChimeVolumeSlider is null)
        {
            return;
        }

        int vol = Math.Clamp((int)Math.Round(ChimeVolumeSlider.Value), 0, 100);
        _orchestrator.PreviewChime(vol, GetSelectedChimePreset(), includeStop: false);
    }

    private void OnTestChimeClick(object sender, RoutedEventArgs e)
    {
        int vol = Math.Clamp((int)Math.Round(ChimeVolumeSlider.Value), 0, 100);
        _orchestrator.PreviewChime(vol, GetSelectedChimePreset(), includeStop: true);
    }

    private ChimePreset GetSelectedChimePreset() =>
        ParseEnumTag(ChimeSoundComboBox, ChimePreset.SoftGlide);

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        CancelTriggerCaptureIfRunning();

        var existing = _orchestrator.Settings;
        var updated = new AppSettings
        {
            ApiKey = ApiKeyBox.Password.Trim(),
            ModelId = string.IsNullOrWhiteSpace(ModelComboBox.Text) ? DefaultModels[0] : ModelComboBox.Text.Trim(),
            Trigger = CloneTrigger(_workingTrigger),
            TriggerMode = ParseEnumTag(TriggerModeComboBox, TriggerMode.PushToTalk),
            HoldDelayMs = Math.Clamp((int)Math.Round(HoldDelaySlider.Value), 0, 500),
            AudioDeviceNumber = MicComboBox.SelectedItem is AudioDeviceInfo info ? info.DeviceNumber : -1,
            KeepMicWarm = KeepMicWarmToggle.IsChecked == true,
            Style = ParseEnumTag(StyleComboBox, DictationStyle.NaturalClean),
            CustomVocabulary = VocabularyBox.Text.Trim(),
            UseAppContext = AppContextToggle.IsChecked == true,
            PlayChimes = PlayChimesToggle.IsChecked == true,
            ChimePreset = GetSelectedChimePreset(),
            ChimeVolume = Math.Clamp((int)Math.Round(ChimeVolumeSlider.Value), 0, 100),
            SuppressTriggerKey = SuppressKeyToggle.IsChecked == true,
            StartWithWindows = StartWithWindowsToggle.IsChecked == true,
            History = existing.History?.ToList() ?? new List<HistoryEntry>()
        };

        _orchestrator.UpdateSettings(updated);
        UpdateHeaderStatus();

        SaveFeedbackText.Text = "✓ Settings saved";
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void OnHideClick(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            StopMicTestIfRunning();
            CancelTriggerCaptureIfRunning();
            Hide();
            return;
        }

        StopMicTestIfRunning();
        CancelTriggerCaptureIfRunning();
        base.OnClosing(e);
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private static TEnum ParseEnumTag<TEnum>(System.Windows.Controls.ComboBox combo, TEnum fallback) where TEnum : struct, Enum
    {
        if (combo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<TEnum>(item.Tag?.ToString(), ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return fallback;
    }

    private static TriggerBinding CloneTrigger(TriggerBinding? source)
    {
        if (source is null)
        {
            return new TriggerBinding();
        }

        return new TriggerBinding
        {
            IsMouseButton = source.IsMouseButton,
            VirtualKeyCode = source.VirtualKeyCode,
            MouseButton = source.MouseButton,
            RequireCtrl = source.RequireCtrl,
            RequireAlt = source.RequireAlt,
            RequireShift = source.RequireShift,
            RequireWin = source.RequireWin,
            DisplayName = string.IsNullOrWhiteSpace(source.DisplayName) ? "F18" : source.DisplayName
        };
    }

    private sealed class HistoryDisplayItem
    {
        public HistoryDisplayItem(HistoryEntry entry)
        {
            FullText = entry.Text ?? string.Empty;
            string compact = FullText.Replace("\r", " ").Replace("\n", " ").Trim();
            TextPreview = compact.Length > 180 ? compact[..177] + "..." : compact;

            string app = string.IsNullOrWhiteSpace(entry.TargetApp) ? "Unknown app" : entry.TargetApp.Trim();
            MetaLine = $"{app}  •  {entry.Timestamp:g}";
        }

        public string FullText { get; }
        public string TextPreview { get; }
        public string MetaLine { get; }
    }
}
