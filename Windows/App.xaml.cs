using System;
using System.Linq;
using System.Threading;
using System.Windows;
using PulseVox.Core;
using PulseVox.UI;

namespace PulseVox;

public partial class App : System.Windows.Application
{
    private const string MutexName = "PulseVox_SingleInstance_Mutex";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private DictationOrchestrator? _orchestrator;
    private FloatingPillWindow? _pillWindow;
    private SettingsWindow? _settingsWindow;
    private TrayIconManager? _trayManager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? Array.Empty<string>();
        bool demoPill = args.Any(a => string.Equals(a, "--demo-pill", StringComparison.OrdinalIgnoreCase));
        bool openSettings = args.Any(a => string.Equals(a, "--open-settings", StringComparison.OrdinalIgnoreCase));

        // Demo pill mode renders standalone for visual inspection without stealing the mutex.
        if (demoPill)
        {
            _pillWindow = new FloatingPillWindow();
            _pillWindow.ShowDemoMode();
            return;
        }

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out _ownsMutex);
        if (!_ownsMutex)
        {
            System.Windows.MessageBox.Show(
                "PulseVox is already running in your system tray.",
                "PulseVox",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        _orchestrator = new DictationOrchestrator();
        _pillWindow = new FloatingPillWindow();
        _settingsWindow = new SettingsWindow(_orchestrator);
        _trayManager = new TrayIconManager(
            _orchestrator,
            onOpenSettings: ShowSettingsWindow,
            onQuit: QuitApplication);

        _orchestrator.StateChanged += OnStateChanged;
        _orchestrator.AudioLevelChanged += OnAudioLevelChanged;
        _orchestrator.LiveTranscriptChanged += OnLiveTranscriptChanged;
        _orchestrator.TranscriptionCompleted += OnTranscriptionCompleted;

        _orchestrator.Start();

        if (openSettings || string.IsNullOrWhiteSpace(_orchestrator.Settings.ApiKey))
        {
            ShowSettingsWindow();
        }
    }

    private void OnStateChanged(DictationState state, string? message)
    {
        bool isLive = _orchestrator?.IsLiveMode == true;
        Dispatcher.BeginInvoke(() =>
        {
            _pillWindow?.UpdateState(state, message, isLive);
            _trayManager?.UpdateState(state);
        });
    }

    private void OnLiveTranscriptChanged(string text)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _pillWindow?.UpdateLiveTranscript(text);
        });
    }

    private void OnAudioLevelChanged(float level)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _pillWindow?.UpdateAudioLevel(level);
        });
    }

    private void OnTranscriptionCompleted(HistoryEntry entry)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _settingsWindow?.OnTranscriptionCompleted(entry);
            _trayManager?.RefreshRecentMenu();
        });
    }

    private void ShowSettingsWindow()
    {
        if (_settingsWindow is null)
        {
            return;
        }

        _settingsWindow.RefreshFromSettings();
        if (!_settingsWindow.IsVisible)
        {
            _settingsWindow.Show();
        }

        if (_settingsWindow.WindowState == WindowState.Minimized)
        {
            _settingsWindow.WindowState = WindowState.Normal;
        }

        _settingsWindow.Activate();
        _settingsWindow.Topmost = true;
        _settingsWindow.Topmost = false;
        _settingsWindow.Focus();
    }

    private void QuitApplication()
    {
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_orchestrator is not null)
        {
            _orchestrator.StateChanged -= OnStateChanged;
            _orchestrator.AudioLevelChanged -= OnAudioLevelChanged;
            _orchestrator.TranscriptionCompleted -= OnTranscriptionCompleted;
        }

        _trayManager?.Dispose();
        _trayManager = null;

        _settingsWindow?.ForceClose();
        _settingsWindow = null;

        _pillWindow?.Close();
        _pillWindow = null;

        _orchestrator?.Dispose();
        _orchestrator = null;

        if (_singleInstanceMutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }
}
