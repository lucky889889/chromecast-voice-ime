// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using RemoteBuddy.App.Resources;
using System.Windows.Threading;
using RemoteBuddy.App.Services;

namespace RemoteBuddy.App.Views;

public partial class ActionFeedbackWindow : Window
{
    private static Brush SuccessBorderBrush => UiTheme.Brush("#2D6A42");
    private static Brush SuccessGlyphBrush => UiTheme.Brush("#44FF88");
    private static Brush StatusGlyphBrush => UiTheme.Brush("#4DA6FF");
    private static Brush ListeningBorderBrush => UiTheme.Brush("#38BDF8");
    private static Brush ListeningBarBrush => UiTheme.Brush("#38BDF8");
    private static readonly Brush ListeningHostBrush = CreateFrozenBrush(24, 56, 189, 248);
    private static Brush ProcessingBorderBrush => UiTheme.Brush("#818CF8");
    private static Brush ProcessingBarBrush => UiTheme.Brush("#818CF8");
    private static readonly Brush ProcessingHostBrush = CreateFrozenBrush(24, 129, 140, 248);
    private static Brush FailureGlyphBrush => UiTheme.Brush("#FFB347");

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private const int WaveformBarCount = 15;
    private const double MinBarHeight = 4.0;
    private const double MaxBarHeight = 22.0;

    private readonly DispatcherTimer _dismissTimer = new();
    private readonly DispatcherTimer _waveTimer = new();
    private readonly Border[] _waveBars = new Border[WaveformBarCount];
    private readonly double[] _barHeights = new double[WaveformBarCount];
    private readonly Action? _onDismiss;
    private readonly Action? _onRecoveryAction;
    private readonly Func<bool, TimeSpan?>? _onHoverChanged;
    private readonly Func<float>? _getVoiceLevel;

    private nint _targetWindow;
    private ActionFeedbackKind _currentKind = ActionFeedbackKind.Status;
    private ActionFeedbackVisualMode _currentVisualMode = ActionFeedbackVisualMode.None;
    private Guid _currentPresentationId;
    private bool _isHovering;
    private double _wavePhase;
    private double _smoothedLevel;

    public ActionFeedbackWindow()
        : this(null, null, null, null)
    {
    }

    internal ActionFeedbackWindow(
        Action? onDismiss,
        Action? onRecoveryAction,
        Func<bool, TimeSpan?>? onHoverChanged,
        Func<float>? getVoiceLevel = null)
    {
        _onDismiss = onDismiss;
        _onRecoveryAction = onRecoveryAction;
        _onHoverChanged = onHoverChanged;
        _getVoiceLevel = getVoiceLevel;
        InitializeComponent();
        InitializeWaveformBars();
        _dismissTimer.Tick += OnDismissTick;
        _waveTimer.Interval = TimeSpan.FromMilliseconds(33);
        _waveTimer.Tick += OnWaveTick;
    }

    private void InitializeWaveformBars()
    {
        VoiceWaveformBars.Children.Clear();
        for (int i = 0; i < WaveformBarCount; i++)
        {
            var bar = new Border
            {
                Width = 3.5,
                Height = MinBarHeight,
                CornerRadius = new CornerRadius(1.75),
                Margin = new Thickness(2.5, 0, 2.5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = ListeningBarBrush
            };
            _waveBars[i] = bar;
            _barHeights[i] = MinBarHeight;
            VoiceWaveformBars.Children.Add(bar);
        }
    }

    internal void ShowPresentation(ActionFeedbackPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        if (IsVisible && _currentPresentationId == presentation.Id) return;

        _currentPresentationId = presentation.Id;
        _currentKind = presentation.Kind;
        _currentVisualMode = presentation.VisualMode;
        _targetWindow = GetForegroundWindow();

        ActionTitle.Text = presentation.Title;
        bool hasMessage = !string.IsNullOrWhiteSpace(presentation.Message);
        FeedbackMessage.Text = presentation.Message ?? string.Empty;
        FeedbackMessage.Visibility = hasMessage ? Visibility.Visible : Visibility.Collapsed;

        bool hasRecovery = !string.IsNullOrWhiteSpace(presentation.RecoveryActionText) &&
                           presentation.RecoveryAction != null;
        RecoveryActionButton.Content = presentation.RecoveryActionText ?? string.Empty;
        RecoveryActionPanel.Visibility = hasRecovery ? Visibility.Visible : Visibility.Collapsed;

        switch (presentation.Kind)
        {
            case ActionFeedbackKind.Success:
                FeedbackCard.BorderBrush = SuccessBorderBrush;
                FeedbackCard.Padding = new Thickness(14, 10, 14, 10);
                StatusGlyph.Text = "✓";
                StatusGlyph.Foreground = SuccessGlyphBrush;
                CloseButton.Visibility = Visibility.Collapsed;
                break;

            case ActionFeedbackKind.Status:
                FeedbackCard.Padding = new Thickness(16, 12, 16, 12);
                CloseButton.Visibility = Visibility.Collapsed;
                if (presentation.VisualMode == ActionFeedbackVisualMode.VoiceListening)
                {
                    FeedbackCard.BorderBrush = ListeningBorderBrush;
                    StatusGlyph.Text = "●";
                    StatusGlyph.Foreground = ListeningBarBrush;
                }
                else if (presentation.VisualMode == ActionFeedbackVisualMode.VoiceProcessing)
                {
                    FeedbackCard.BorderBrush = ProcessingBorderBrush;
                    StatusGlyph.Text = "✦";
                    StatusGlyph.Foreground = ProcessingBarBrush;
                }
                else
                {
                    FeedbackCard.BorderBrush = UiTheme.Brush("#4682B4");
                    StatusGlyph.Text = "ℹ";
                    StatusGlyph.Foreground = StatusGlyphBrush;
                }
                break;

            case ActionFeedbackKind.Failure:
                FeedbackCard.BorderBrush = UiTheme.Brush("#CD853F");
                FeedbackCard.Padding = new Thickness(16, 12, 16, 12);
                StatusGlyph.Text = "⚠";
                StatusGlyph.Foreground = FailureGlyphBrush;
                CloseButton.Visibility = Visibility.Visible;
                break;
        }

        UpdateWaveformMode(presentation.VisualMode);
        UpdateClickThrough(clickThrough: presentation.Kind != ActionFeedbackKind.Failure);

        bool wasVisible = IsVisible;
        if (!wasVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        PositionOnTargetMonitor();
        if (!wasVisible)
        {
            Opacity = 1;
        }

        _dismissTimer.Stop();
        if (!(_isHovering && presentation.Kind == ActionFeedbackKind.Failure))
        {
            _isHovering = false;
            _dismissTimer.Interval = presentation.Duration;
            _dismissTimer.Start();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        UpdateClickThrough(clickThrough: _currentKind != ActionFeedbackKind.Failure);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (_currentKind != ActionFeedbackKind.Failure) return;

        _isHovering = true;
        _dismissTimer.Stop();
        _onHoverChanged?.Invoke(true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_currentKind != ActionFeedbackKind.Failure) return;

        _isHovering = false;
        TimeSpan? remaining = _onHoverChanged?.Invoke(false);
        if (remaining is { } delay)
        {
            if (delay <= TimeSpan.Zero)
            {
                RequestDismiss();
            }
            else
            {
                _dismissTimer.Stop();
                _dismissTimer.Interval = delay;
                _dismissTimer.Start();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _dismissTimer.Stop();
        _dismissTimer.Tick -= OnDismissTick;
        _waveTimer.Stop();
        _waveTimer.Tick -= OnWaveTick;
        base.OnClosed(e);
    }

    private void UpdateWaveformMode(ActionFeedbackVisualMode mode)
    {
        bool showWave = mode is ActionFeedbackVisualMode.VoiceListening or ActionFeedbackVisualMode.VoiceProcessing;
        VoiceWaveformHost.Visibility = showWave ? Visibility.Visible : Visibility.Collapsed;

        if (!showWave)
        {
            _waveTimer.Stop();
            _smoothedLevel = 0;
            return;
        }

        Brush barBrush = mode == ActionFeedbackVisualMode.VoiceProcessing ? ProcessingBarBrush : ListeningBarBrush;
        VoiceWaveformHost.Background = mode == ActionFeedbackVisualMode.VoiceProcessing ? ProcessingHostBrush : ListeningHostBrush;
        for (int i = 0; i < _waveBars.Length; i++)
        {
            _waveBars[i].Background = barBrush;
        }

        if (!_waveTimer.IsEnabled)
        {
            _wavePhase = 0;
            _waveTimer.Start();
        }
        RenderWaveformFrame();
    }

    private void OnWaveTick(object? sender, EventArgs e)
    {
        if (!IsVisible || _currentVisualMode == ActionFeedbackVisualMode.None)
        {
            _waveTimer.Stop();
            return;
        }
        RenderWaveformFrame();
    }

    private void RenderWaveformFrame()
    {
        _wavePhase += _currentVisualMode == ActionFeedbackVisualMode.VoiceProcessing ? 0.24 : 0.28;
        double center = (WaveformBarCount - 1) / 2.0;

        if (_currentVisualMode == ActionFeedbackVisualMode.VoiceListening)
        {
            double raw = _getVoiceLevel != null ? Math.Clamp(_getVoiceLevel(), 0f, 1f) : 0.0;
            double alpha = raw > _smoothedLevel ? 0.45 : 0.18;
            _smoothedLevel += (raw - _smoothedLevel) * alpha;

            for (int i = 0; i < WaveformBarCount; i++)
            {
                double dist = Math.Abs(i - center) / center; // 0 at center, 1 at edges
                double envelope = 1.0 - 0.55 * dist * dist;
                double ripple = 0.5 + 0.5 * Math.Sin(_wavePhase + i * 0.75);
                double harmonic = 0.5 + 0.5 * Math.Cos(_wavePhase * 1.45 - i * 1.15);
                double modulation = 0.58 + 0.28 * ripple + 0.14 * harmonic;
                double idleBreath = 0.10 + 0.09 * ripple;
                double energy = Math.Max(idleBreath, _smoothedLevel * modulation);
                double target = MinBarHeight + (MaxBarHeight - MinBarHeight) * Math.Clamp(energy * envelope, 0.0, 1.0);
                _barHeights[i] += (target - _barHeights[i]) * 0.5;
                _waveBars[i].Height = _barHeights[i];
                _waveBars[i].Opacity = 0.60 + 0.40 * Math.Clamp((_barHeights[i] - MinBarHeight) / (MaxBarHeight - MinBarHeight), 0.0, 1.0);
            }
        }
        else if (_currentVisualMode == ActionFeedbackVisualMode.VoiceProcessing)
        {
            for (int i = 0; i < WaveformBarCount; i++)
            {
                double wave = 0.5 + 0.5 * Math.Sin(_wavePhase - i * 0.55);
                double target = MinBarHeight + (MaxBarHeight - MinBarHeight) * (0.14 + 0.56 * Math.Pow(wave, 2.0));
                _barHeights[i] += (target - _barHeights[i]) * 0.45;
                _waveBars[i].Height = _barHeights[i];
                _waveBars[i].Opacity = 0.45 + 0.55 * wave;
            }
        }
    }

    private void OnDismissTick(object? sender, EventArgs e) => RequestDismiss();

    private void OnCloseClicked(object sender, RoutedEventArgs e) => RequestDismiss();

    private void OnRecoveryActionClicked(object sender, RoutedEventArgs e)
    {
        if (_onRecoveryAction != null)
        {
            _onRecoveryAction();
        }
        else
        {
            Close();
        }
    }

    private void RequestDismiss()
    {
        if (_onDismiss != null)
        {
            _onDismiss();
        }
        else
        {
            Close();
        }
    }

    private void UpdateClickThrough(bool clickThrough)
    {
        IsHitTestVisible = !clickThrough;
        nint window = new WindowInteropHelper(this).Handle;
        if (window == 0) return;

        const int extendedStyle = -20;
        const int noActivate = 0x08000000;
        const int toolWindow = 0x00000080;
        const int transparent = 0x00000020;

        int style = GetWindowLongW(window, extendedStyle) | noActivate | toolWindow;
        style = clickThrough ? style | transparent : style & ~transparent;
        SetWindowLongW(window, extendedStyle, style);
    }

    private void PositionOnTargetMonitor()
    {
        const uint nearestMonitor = 2;
        const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
        const int bottomGap = 24;
        nint window = new WindowInteropHelper(this).Handle;
        nint monitor = MonitorFromWindow(_targetWindow != 0 ? _targetWindow : window, nearestMonitor);
        var info = new MonitorInformation { Size = Marshal.SizeOf<MonitorInformation>() };
        if (!GetMonitorInfoW(monitor, ref info) || !GetWindowRect(window, out var bounds)) return;

        var work = info.WorkArea;
        int width = bounds.Right - bounds.Left;
        int height = bounds.Bottom - bounds.Top;
        int x = work.Left + Math.Max(0, (work.Right - work.Left - width) / 2);
        int y = Math.Max(work.Top, work.Bottom - height - bottomGap);
        SetWindowPos(window, 0, x, y, 0, 0, keepSizeOrderAndFocus);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInformation
    {
        public int Size;
        public NativeRect MonitorArea, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowLongW(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInformation information);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out NativeRect rectangle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
