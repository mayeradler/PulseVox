using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using PulseVox.Core;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace PulseVox.UI;

public partial class FloatingPillWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTopmost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private const int BarCount = 14;
    private static readonly double[] BarWeights =
    [
        0.35, 0.52, 0.70, 0.85, 0.96, 1.00, 0.94,
        0.98, 0.90, 0.78, 0.64, 0.50, 0.38, 0.28
    ];

    private readonly WpfRectangle[] _bars = new WpfRectangle[BarCount];
    private readonly double[] _barHeights = new double[BarCount];
    private readonly DispatcherTimer _animTimer;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly Random _rng = new();

    private DictationState _currentState = DictationState.Idle;
    private float _targetLevel;
    private double _smoothedLevel;
    private double _phase;
    private bool _isDemoMode;
    private bool _isLiveMode;
    private bool _liveExpanded;

    private Storyboard? _pulseStoryboard;
    private Storyboard? _processingStoryboard;

    public FloatingPillWindow()
    {
        InitializeComponent();
        BuildWaveformBars();

        _animTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 fps
        };
        _animTimer.Tick += OnAnimationTick;

        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _autoHideTimer.Tick += OnAutoHideTick;

        SizeChanged += (_, _) => PositionTopCenter();
        Loaded += (_, _) => PositionTopCenter();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            long exStyle = GetWindowLongAuto(hwnd, GwlExStyle);
            exStyle |= WsExNoActivate | WsExToolWindow | WsExTopmost;
            SetWindowLongAuto(hwnd, GwlExStyle, exStyle);
        }
    }

    private void BuildWaveformBars()
    {
        WaveformPanel.Children.Clear();
        var waveBrush = (System.Windows.Media.Brush)FindResource("WaveBarBrush");

        for (int i = 0; i < BarCount; i++)
        {
            var rect = new WpfRectangle
            {
                Width = 4.2,
                Height = 6,
                RadiusX = 2.1,
                RadiusY = 2.1,
                Fill = waveBrush,
                Margin = new Thickness(i == 0 ? 0 : 3.2, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _bars[i] = rect;
            _barHeights[i] = 6;
            WaveformPanel.Children.Add(rect);
        }
    }

    public void ShowDemoMode()
    {
        _isDemoMode = true;
        UpdateState(DictationState.Listening, null);
    }

    public void UpdateAudioLevel(float level)
    {
        _targetLevel = Math.Clamp(level, 0f, 1f);
    }

    public void UpdateLiveTranscript(string text)
    {
        if (_currentState != DictationState.Listening || !_isLiveMode || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (!_liveExpanded)
        {
            _liveExpanded = true;
            LiveListeningPanel.Visibility = Visibility.Visible;
            PillBorder.CornerRadius = new CornerRadius(24);
        }

        LiveTranscriptText.Text = text.Trim();
        LiveTranscriptScroll.ScrollToEnd();
        UpdateLayout();
        PositionTopCenter();
    }

    public void UpdateState(DictationState state, string? message, bool isLiveMode = false)
    {
        _currentState = state;
        _isLiveMode = isLiveMode;
        _liveExpanded = false;
        _autoHideTimer.Stop();

        if (state == DictationState.Idle)
        {
            FadeOutAndHide();
            return;
        }

        // Always start compact (pill shape); live mode expands once text arrives.
        PillBorder.CornerRadius = new CornerRadius(30);
        if (state == DictationState.Error)
        {
            PillBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xEC, 0x24, 0x14, 0x18));
            PillBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0xF8, 0x71, 0x71));
        }
        else if (state == DictationState.Done)
        {
            PillBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xEB, 0x13, 0x1A, 0x18));
            PillBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0x22, 0xC5, 0x5E));
        }
        else
        {
            PillBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xEB, 0x14, 0x16, 0x1D));
            PillBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        }

        ListeningPanel.Visibility = state == DictationState.Listening ? Visibility.Visible : Visibility.Collapsed;
        LiveListeningPanel.Visibility = Visibility.Collapsed;
        ProcessingPanel.Visibility = state == DictationState.Processing ? Visibility.Visible : Visibility.Collapsed;
        DonePanel.Visibility = state == DictationState.Done ? Visibility.Visible : Visibility.Collapsed;
        ErrorPanel.Visibility = state == DictationState.Error ? Visibility.Visible : Visibility.Collapsed;

        StopStateAnimations();

        switch (state)
        {
            case DictationState.Listening:
                LiveTranscriptText.Text = string.Empty;
                _animTimer.Start();
                StartPulseAnimation(PulseHalo);
                break;

            case DictationState.Processing:
                _animTimer.Stop();
                StartProcessingAnimation();
                break;

            case DictationState.Done:
                _animTimer.Stop();
                _autoHideTimer.Interval = TimeSpan.FromMilliseconds(550);
                _autoHideTimer.Start();
                break;

            case DictationState.Error:
                _animTimer.Stop();
                ErrorText.Text = string.IsNullOrWhiteSpace(message)
                    ? "Dictation failed — check Settings"
                    : message.Trim();
                _autoHideTimer.Interval = TimeSpan.FromMilliseconds(2500);
                _autoHideTimer.Start();
                break;
        }

        UpdateLayout();
        PositionTopCenter();
        FadeInAndShow();
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        if (_currentState != DictationState.Listening)
        {
            return;
        }

        _phase += 0.28;

        double target;
        if (_isDemoMode)
        {
            // Expressive simulated speech cadence for visual inspection.
            double env = 0.50 + 0.42 * Math.Sin(_phase * 0.42) * Math.Cos(_phase * 0.17);
            target = Math.Clamp(env + (_rng.NextDouble() - 0.45) * 0.24, 0.12, 0.96);
        }
        else
        {
            // Slight boost so normal speaking levels look lively.
            target = Math.Clamp(Math.Pow(_targetLevel, 0.65) * 1.15, 0.04, 1.0);
        }

        _smoothedLevel += (target - _smoothedLevel) * 0.35;

        for (int i = 0; i < BarCount; i++)
        {
            double wave = 0.55 + 0.45 * Math.Sin(_phase + i * 0.58);
            double raw = _smoothedLevel * BarWeights[i] * wave;
            double desiredHeight = 5.5 + raw * 26.5; // 5.5px..32px
            _barHeights[i] += (desiredHeight - _barHeights[i]) * 0.45;
            _bars[i].Height = Math.Clamp(_barHeights[i], 5.0, 32.0);
            _bars[i].Opacity = 0.55 + Math.Clamp(raw * 0.55, 0, 0.45);
        }
    }

    private void StartPulseAnimation(Ellipse haloTarget)
    {
        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };

        var scaleX = new DoubleAnimation(0.85, 1.45, TimeSpan.FromMilliseconds(900))
        {
            AutoReverse = true,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(scaleX, haloTarget);
        Storyboard.SetTargetProperty(scaleX, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleX)"));

        var scaleY = new DoubleAnimation(0.85, 1.45, TimeSpan.FromMilliseconds(900))
        {
            AutoReverse = true,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(scaleY, haloTarget);
        Storyboard.SetTargetProperty(scaleY, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleY)"));

        var opacity = new DoubleAnimation(0.85, 0.2, TimeSpan.FromMilliseconds(900))
        {
            AutoReverse = true,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(opacity, haloTarget);
        Storyboard.SetTargetProperty(opacity, new PropertyPath(OpacityProperty));

        sb.Children.Add(scaleX);
        sb.Children.Add(scaleY);
        sb.Children.Add(opacity);

        _pulseStoryboard = sb;
        sb.Begin();
    }

    private void StartProcessingAnimation()
    {
        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        Ellipse[] dots = [Dot1, Dot2, Dot3];

        for (int i = 0; i < dots.Length; i++)
        {
            var delay = TimeSpan.FromMilliseconds(i * 160);

            var opAnim = new DoubleAnimationUsingKeyFrames
            {
                BeginTime = delay,
                Duration = TimeSpan.FromMilliseconds(900)
            };
            opAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.3, KeyTime.FromPercent(0)));
            opAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(0.35)));
            opAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.3, KeyTime.FromPercent(0.75)));
            opAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.3, KeyTime.FromPercent(1.0)));

            Storyboard.SetTarget(opAnim, dots[i]);
            Storyboard.SetTargetProperty(opAnim, new PropertyPath(OpacityProperty));

            var yAnim = new DoubleAnimationUsingKeyFrames
            {
                BeginTime = delay,
                Duration = TimeSpan.FromMilliseconds(900)
            };
            yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-5.0, KeyTime.FromPercent(0.35)));
            yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.75)));
            yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));

            Storyboard.SetTarget(yAnim, dots[i]);
            Storyboard.SetTargetProperty(yAnim, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.Y)"));

            sb.Children.Add(opAnim);
            sb.Children.Add(yAnim);
        }

        _processingStoryboard = sb;
        sb.Begin();
    }

    private void StopStateAnimations()
    {
        _pulseStoryboard?.Stop();
        _pulseStoryboard = null;

        _processingStoryboard?.Stop();
        _processingStoryboard = null;
    }

    private void FadeInAndShow()
    {
        if (!IsVisible)
        {
            Opacity = Math.Max(Opacity, 0.35);
            Show();
        }

        double fromOpacity = Math.Max(Opacity, 0.35);
        BeginAnimation(OpacityProperty, new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(60))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void FadeOutAndHide()
    {
        _animTimer.Stop();
        StopStateAnimations();

        var fade = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            if (_currentState == DictationState.Idle || Opacity <= 0.02)
            {
                Hide();
            }
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnAutoHideTick(object? sender, EventArgs e)
    {
        _autoHideTimer.Stop();
        _currentState = DictationState.Idle;
        FadeOutAndHide();
    }

    private void PositionTopCenter()
    {
        var workArea = SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;

        Left = workArea.Left + (workArea.Width - width) / 2.0;
        // Align visible pill top ~24px below the top of the work area (accounting for 20px top shadow margin).
        Top = workArea.Top + 24.0 - 20.0;
    }

    protected override void OnClosed(EventArgs e)
    {
        _animTimer.Stop();
        _autoHideTimer.Stop();
        StopStateAnimations();
        base.OnClosed(e);
    }

    private static long GetWindowLongAuto(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex).ToInt64() : GetWindowLong32(hWnd, nIndex);

    private static void SetWindowLongAuto(IntPtr hWnd, int nIndex, long dwNewLong)
    {
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(hWnd, nIndex, new IntPtr(dwNewLong));
        else
            SetWindowLong32(hWnd, nIndex, (int)dwNewLong);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
