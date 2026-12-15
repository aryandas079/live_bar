using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsLive.Services;

namespace WindowsLive.Controls;

public enum TimerPanel { Compact, Expanded, Finished, Setup }

/// <summary>The notch timer in its four forms. The window decides which one is shown.</summary>
public partial class TimerView : UserControl
{
    private FrameworkElement? _shown;
    private NotchTimer? _timer;

    /// <summary>Minutes chosen with the stepper; kept for the next timer.</summary>
    public int CustomMinutes { get; private set; } = 20;

    public event Action<TimeSpan>? StartRequested;
    public event Action? PauseRequested;
    public event Action? CancelRequested;
    public event Action? AddMinuteRequested;
    public event Action? MusicRequested;
    public event Action? PomodoroRequested;

    private readonly NotchStopwatch _stopwatch = new();
    private bool _stopwatchFrames;

    public TimerView()
    {
        InitializeComponent();
        // The stopwatch is redrawn once per screen frame, so its digits step evenly.
    }

    private void StopwatchMode_Click(object sender, RoutedEventArgs e)
    {
        Presets.Visibility = Visibility.Collapsed;
        CustomRow.Visibility = Visibility.Collapsed;
        PomodoroButtonVisibility(Visibility.Collapsed);
        StopwatchPanel.Visibility = Visibility.Visible;
        if (!_stopwatchFrames) { System.Windows.Media.CompositionTarget.Rendering += OnStopwatchFrame; _stopwatchFrames = true; }
        RefreshStopwatch();
    }

    private void StopwatchBack_Click(object sender, RoutedEventArgs e)
    {
        StopwatchPanel.Visibility = Visibility.Collapsed;
        Presets.Visibility = Visibility.Visible;
        CustomRow.Visibility = Visibility.Visible;
        PomodoroButtonVisibility(Visibility.Visible);
        if (_stopwatchFrames) { System.Windows.Media.CompositionTarget.Rendering -= OnStopwatchFrame; _stopwatchFrames = false; }
    }

    private void StopwatchToggle_Click(object sender, RoutedEventArgs e)
    {
        _stopwatch.Toggle();
        RefreshStopwatch();
    }

    private void StopwatchReset_Click(object sender, RoutedEventArgs e)
    {
        _stopwatch.Reset();
        RefreshStopwatch();
    }

    private void OnStopwatchFrame(object? sender, EventArgs e) => RefreshStopwatch();

    private void RefreshStopwatch()
    {
        StopwatchText.Text = NotchStopwatch.Format(_stopwatch.Elapsed);
        StopwatchToggleButton.Content = _stopwatch.Running ? "Pause" : "Start";
    }

    public void Show(NotchTimer timer, TimerPanel panel, bool musicAvailable)
    {
        _timer = timer;
        FrameworkElement next = panel switch
        {
            TimerPanel.Expanded => Expanded,
            TimerPanel.Finished => Finished,
            TimerPanel.Setup => Setup,
            _ => Compact
        };

        bool paused = timer.State == TimerState.Paused;
        PauseGlyph.Visibility = paused ? Visibility.Collapsed : Visibility.Visible;
        PlayGlyph.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.ToolTip = paused ? "Resume timer" : "Pause timer";
        CompactTime.Opacity = ExpandedTime.Opacity = paused ? 0.55 : 1;
        MusicButton.Visibility = musicAvailable ? Visibility.Visible : Visibility.Collapsed;
        FinishedDetail.Text = $"{Math.Round(timer.Duration.TotalMinutes):0} min timer";
        CustomText.Text = $"{CustomMinutes} min";
        Refresh();

        bool changed = next != _shown;
        if (changed)
        {
            foreach (var view in new FrameworkElement[] { Compact, Expanded, Finished, Setup })
                view.Visibility = view == next ? Visibility.Visible : Visibility.Collapsed;
            _shown = next;
        }
        // The notch measures this view straight after, before WPF's next layout pass.
        InvalidateMeasure();
        UpdateLayout();
        if (changed) Motion.Reveal(next);
    }

    /// <summary>Updates the digits and rings without touching layout.</summary>
    public void Refresh()
    {
        if (_timer == null) return;
        string time = NotchTimer.Format(_timer.Remaining);
        if (CompactTime.Text != time) CompactTime.Text = ExpandedTime.Text = time;
        SetRing(CompactRing, _timer.Fraction);
        SetRing(ExpandedRing, _timer.Fraction);
    }

    private static void SetRing(Ellipse ring, double fraction)
    {
        // Dash lengths are measured in stroke widths.
        double diameter = ring.ActualWidth > 0 ? ring.ActualWidth : ((FrameworkElement)ring.Parent).Width;
        double around = Math.PI * (diameter - ring.StrokeThickness) / ring.StrokeThickness;
        ring.StrokeDashArray = new DoubleCollection { Math.Max(0, around * fraction), around * 2 };
        ring.Visibility = fraction > 0.001 ? Visibility.Visible : Visibility.Hidden;
    }

    private void Step(int direction)
    {
        // One minute at a time up to ten, then in fives.
        int step = direction > 0 ? (CustomMinutes < 10 ? 1 : 5) : (CustomMinutes <= 10 ? 1 : 5);
        CustomMinutes = Math.Clamp(CustomMinutes + direction * step, 1, 180);
        CustomText.Text = $"{CustomMinutes} min";
    }

    private void Less_Click(object sender, RoutedEventArgs e) => Step(-1);
    private void More_Click(object sender, RoutedEventArgs e) => Step(1);

    private void Setup_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        Step(Math.Sign(e.Delta));
        e.Handled = true;
    }

    private void Preset_Click(object sender, RoutedEventArgs e) =>
        StartRequested?.Invoke(TimeSpan.FromMinutes(int.Parse((string)((Button)sender).Tag)));

    private void Start_Click(object sender, RoutedEventArgs e) => StartRequested?.Invoke(TimeSpan.FromMinutes(CustomMinutes));
    private void Pause_Click(object sender, RoutedEventArgs e) => PauseRequested?.Invoke();
    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();
    private void AddMinute_Click(object sender, RoutedEventArgs e) => AddMinuteRequested?.Invoke();
    private void Music_Click(object sender, RoutedEventArgs e) => MusicRequested?.Invoke();
    private void Pomodoro_Click(object sender, RoutedEventArgs e) => PomodoroRequested?.Invoke();

    private void PomodoroButtonVisibility(Visibility v)
    {
        foreach (var b in new[] { PomodoroButton })
            b.Visibility = v;
    }
}
