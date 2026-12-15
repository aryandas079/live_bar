using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>An upcoming calendar event: a small countdown, or the full card on hover.</summary>
public partial class CalendarEventView : UserControl
{
    private readonly DispatcherTimer _tick;
    private UpcomingEvent? _event;
    private bool? _expanded;

    /// <summary>Raised when the expanded card is clicked.</summary>
    public event Action? Opened;

    public CalendarEventView()
    {
        InitializeComponent();
        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => UpdateBadge();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { UpdateBadge(); _tick.Start(); }
            else _tick.Stop();
        };
    }

    public void Show(UpcomingEvent upcoming, bool expanded)
    {
        bool changed = _event?.Key != upcoming.Key || _expanded != expanded;
        _event = upcoming;
        _expanded = expanded;

        CalendarTitle.Text = upcoming.Title;
        CalendarVideoIcon.Visibility = upcoming.JoinUri != null ? Visibility.Visible : Visibility.Collapsed;
        CalendarTime.Text = $"{ShortTime(upcoming.Start)} → {ShortTime(upcoming.End)}";
        CalendarDay.Text = upcoming.Start.Day.ToString(CultureInfo.CurrentCulture);
        DrawPeople(upcoming.Attendees);
        UpdateBadge();

        CalendarCompact.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        CalendarExpanded.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        // The notch measures this view straight after, before WPF's next layout pass.
        InvalidateMeasure();
        UpdateLayout();
        if (changed) Motion.Reveal(expanded ? CalendarExpanded : CalendarCompact);
    }

    private void UpdateBadge()
    {
        if (_event == null) return;
        var until = _event.Start - DateTime.Now;
        string badge = until.TotalSeconds <= 30 ? "Now" : $"In {Math.Ceiling(until.TotalMinutes):0} min";
        CalendarBadgeText.Text = badge;
        CalendarCompactText.Text = badge;
    }

    private void DrawPeople(int count)
    {
        CalendarPeople.Children.Clear();
        int shown = Math.Min(3, count);
        CalendarPeople.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        var brush = (Brush)FindResource("AvatarBrush");
        for (int i = 0; i < shown; i++)
        {
            var face = new Ellipse { Width = 30, Height = 30, Fill = brush, Stroke = Brushes.Black, StrokeThickness = 1.5 };
            Canvas.SetLeft(face, 64 - 30 - (shown - 1 - i) * 17);
            Canvas.SetTop(face, 1);
            CalendarPeople.Children.Add(face);
        }
    }

    private static string ShortTime(DateTime time) =>
        time.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "H:mm" : "h:mm",
            CultureInfo.CurrentCulture);

    private void Calendar_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        Opened?.Invoke();
    }
}
