using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PulseVox.Core;

namespace PulseVox.UI;

public sealed class TrayIconManager : IDisposable
{
    private readonly DictationOrchestrator _orchestrator;
    private readonly Action _onOpenSettings;
    private readonly Action _onQuit;

    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _pauseMenuItem;
    private readonly ToolStripMenuItem _recentMenuItem;

    private readonly Icon _idleIcon;
    private readonly Icon _listeningIcon;
    private readonly Icon _processingIcon;

    private bool _disposed;

    public TrayIconManager(
        DictationOrchestrator orchestrator,
        Action onOpenSettings,
        Action onQuit)
    {
        _orchestrator = orchestrator;
        _onOpenSettings = onOpenSettings;
        _onQuit = onQuit;

        _idleIcon = CreateMicrophoneIcon(IconVisualState.Idle);
        _listeningIcon = CreateMicrophoneIcon(IconVisualState.Listening);
        _processingIcon = CreateMicrophoneIcon(IconVisualState.Processing);

        var menu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("Open Settings");
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        openItem.Click += (_, _) => _onOpenSettings();

        _pauseMenuItem = new ToolStripMenuItem(GetPauseMenuLabel());
        _pauseMenuItem.Click += (_, _) => TogglePause();

        _recentMenuItem = new ToolStripMenuItem("Recent Dictations");

        var feedbackItem = new ToolStripMenuItem("Report Bug / Send Feedback...");
        feedbackItem.Click += (_, _) =>
            FeedbackLinks.OpenUrl(FeedbackLinks.BuildFeedbackUrl());

        var quitItem = new ToolStripMenuItem("Quit PulseVox");
        quitItem.Click += (_, _) => _onQuit();

        menu.Items.Add(openItem);
        menu.Items.Add(_pauseMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_recentMenuItem);
        menu.Items.Add(feedbackItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(quitItem);

        menu.Opening += (_, _) =>
        {
            _pauseMenuItem.Text = GetPauseMenuLabel();
            RefreshRecentMenu();
        };

        _notifyIcon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = "PulseVox — Ready",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => _onOpenSettings();

        RefreshRecentMenu();
    }

    public void UpdateState(DictationState state)
    {
        if (_disposed)
        {
            return;
        }

        switch (state)
        {
            case DictationState.Listening:
                _notifyIcon.Icon = _listeningIcon;
                _notifyIcon.Text = "PulseVox — Listening...";
                break;

            case DictationState.Processing:
                _notifyIcon.Icon = _processingIcon;
                _notifyIcon.Text = "PulseVox — Transcribing...";
                break;

            default:
                _notifyIcon.Icon = _idleIcon;
                _notifyIcon.Text = _orchestrator.IsPaused
                    ? "PulseVox — Paused"
                    : "PulseVox — Ready";
                break;
        }
    }

    public void RefreshRecentMenu()
    {
        if (_disposed)
        {
            return;
        }

        _recentMenuItem.DropDownItems.Clear();

        var recent = _orchestrator.Settings.History
            .OrderByDescending(h => h.Timestamp)
            .Take(5)
            .ToList();

        if (recent.Count == 0)
        {
            var emptyItem = new ToolStripMenuItem("(No recent dictations)") { Enabled = false };
            _recentMenuItem.DropDownItems.Add(emptyItem);
            return;
        }

        foreach (var entry in recent)
        {
            string singleLine = entry.Text.Replace("\r", " ").Replace("\n", " ").Trim();
            string preview = singleLine.Length > 48
                ? singleLine[..45] + "..."
                : singleLine;

            var item = new ToolStripMenuItem(preview)
            {
                ToolTipText = $"Click to copy ({entry.Timestamp:g})"
            };

            string textToCopy = entry.Text;
            item.Click += (_, _) => CopyToClipboardSafe(textToCopy);
            _recentMenuItem.DropDownItems.Add(item);
        }
    }

    private void TogglePause()
    {
        _orchestrator.IsPaused = !_orchestrator.IsPaused;
        _pauseMenuItem.Text = GetPauseMenuLabel();
        UpdateState(_orchestrator.CurrentState);
    }

    private string GetPauseMenuLabel() =>
        _orchestrator.IsPaused ? "Resume Dictation" : "Pause Dictation";

    private static void CopyToClipboardSafe(string text)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch
        {
            try
            {
                System.Windows.Forms.Clipboard.SetText(text);
            }
            catch
            {
                // Ignore transient clipboard lock errors.
            }
        }
    }

    private enum IconVisualState
    {
        Idle,
        Listening,
        Processing
    }

    private static Icon CreateMicrophoneIcon(IconVisualState state)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            Color micColor = state switch
            {
                IconVisualState.Listening => Color.FromArgb(255, 129, 140, 248), // Indigo light
                IconVisualState.Processing => Color.FromArgb(255, 251, 191, 36), // Amber
                _ => Color.FromArgb(255, 229, 231, 235)                          // Crisp light gray
            };

            using var micBrush = new SolidBrush(micColor);
            using var micPen = new Pen(micColor, 2.5f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            // Microphone capsule
            using var capsulePath = CreateRoundedRectPath(new RectangleF(10.5f, 3.5f, 11f, 15.5f), 5.5f);
            g.FillPath(micBrush, capsulePath);

            // Cradle arc
            g.DrawArc(micPen, 7f, 10f, 18f, 13.5f, 0, 180);

            // Stem & base
            g.DrawLine(micPen, 16f, 23.5f, 16f, 28f);
            g.DrawLine(micPen, 11f, 28f, 21f, 28f);

            // Active status badge dot
            if (state == IconVisualState.Listening)
            {
                using var ringBrush = new SolidBrush(Color.FromArgb(255, 20, 22, 29));
                using var dotBrush = new SolidBrush(Color.FromArgb(255, 239, 68, 68)); // Recording red
                g.FillEllipse(ringBrush, 19f, 18f, 12f, 12f);
                g.FillEllipse(dotBrush, 20.5f, 19.5f, 9f, 9f);
            }
            else if (state == IconVisualState.Processing)
            {
                using var ringBrush = new SolidBrush(Color.FromArgb(255, 20, 22, 29));
                using var dotBrush = new SolidBrush(Color.FromArgb(255, 34, 211, 238)); // Cyan
                g.FillEllipse(ringBrush, 19f, 18f, 12f, 12f);
                g.FillEllipse(dotBrush, 20.5f, 19.5f, 9f, 9f);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF rect, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _idleIcon.Dispose();
        _listeningIcon.Dispose();
        _processingIcon.Dispose();
    }
}
