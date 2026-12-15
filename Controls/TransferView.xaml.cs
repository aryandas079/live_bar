using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>
/// The process view. Page 1 is the system monitor (CPU, GPU, memory, temperature); the other pages are
/// downloads and uploads, one at a time with their name, size, speed and a gliding progress bar. The
/// arrows at either end switch between the pages. The compact form is a progress ring and the percent.
/// </summary>
public partial class TransferView : UserControl
{
    private static readonly Color DoneColor = Color.FromRgb(0x30, 0xD1, 0x58);
    private static readonly Color DefaultAccent = Color.FromRgb(0x0A, 0x84, 0xFF);
    private const string MonitorKey = "system:monitor";
    private const string NetworkKey = "system:network";

    private static readonly DependencyProperty ShownProgressProperty = DependencyProperty.Register(
        nameof(ShownProgress), typeof(double), typeof(TransferView),
        new PropertyMetadata(0.0, (d, _) => ((TransferView)d).LayoutFill()));

    private double ShownProgress
    {
        get => (double)GetValue(ShownProgressProperty);
        set => SetValue(ShownProgressProperty, value);
    }

    private readonly SystemMonitorView _monitor = new();
    private readonly NetworkMonitorView _network = new();
    private NetworkSample? _netStats;
    private bool _showingNetwork;
    private IReadOnlyList<BackgroundTransfer> _transfers = [];
    private SystemStats? _stats;
    private bool _monitorEnabled = true;
    private string? _selectedKey;
    private bool _showingMonitor;
    private bool? _indeterminate;
    private bool _compactSpinning;

    public TransferView()
    {
        InitializeComponent();
        MonitorHost.Children.Add(_monitor);
        NetworkHost.Children.Add(_network);
        Track.SizeChanged += (_, _) => { LayoutFill(); if (_indeterminate == true) StartSweep(); };
    }

    /// <summary>The small form for the closed notch: the most active transfer.</summary>
    public void ShowCompact(BackgroundTransfer transfer)
    {
        bool reveal = CompactPanel.Visibility != Visibility.Visible;
        ExpandedPanel.Visibility = Visibility.Collapsed;
        CompactPanel.Visibility = Visibility.Visible;

        var brush = BrushFor(transfer);
        CompactArc.Stroke = brush;
        CompactText.Foreground = brush;
        CompactArrow.RenderTransform = transfer.Direction == TransferDirection.Upload
            ? new RotateTransform(180, 4, 4.5) : Transform.Identity;

        double? progress = transfer.Progress;
        CompactText.Text = transfer.IsDone ? "Done"
            : progress is { } p ? $"{Math.Floor(p * 100):0}%"
            : FormatSpeed(transfer.BytesPerSecond);
        DrawCompactArc(progress);

        if (reveal)
        {
            InvalidateMeasure();
            UpdateLayout();
            Motion.Reveal(CompactPanel);
        }
    }

    /// <summary>Turns the monitor page on or off, and its temperature tile.</summary>
    public void ConfigureMonitor(bool showMonitor, bool showTemperature)
    {
        _monitorEnabled = showMonitor;
        _monitor.SetTemperatureVisible(showTemperature);
    }

    /// <summary>True while the monitor is the page on show, so the notch can size itself for it.</summary>
    public bool IsMonitorShown => _showingMonitor || _showingNetwork;

    /// <summary>The process view. Keeps the page on show while the lists update.</summary>
    public void ShowExpanded(IReadOnlyList<BackgroundTransfer> transfers, SystemStats? stats)
    {
        bool reveal = ExpandedPanel.Visibility != Visibility.Visible;
        CompactPanel.Visibility = Visibility.Collapsed;
        ExpandedPanel.Visibility = Visibility.Visible;
        _transfers = transfers;
        _stats = stats;

        if (PageCount == 0)
        {
            // Nothing to show: no monitor and no transfers.
            _showingMonitor = false;
            _selectedKey = null;
            SetCardVisible(false);
            MonitorHost.Visibility = Visibility.Collapsed;
            RenderPaging(0);
            return;
        }

        int index = IndexOfSelected();
        if (index < 0 || index >= PageCount) index = 0;
        _selectedKey = KeyOf(index);
        RenderPage(index, animateBar: !reveal);
        RenderPaging(index);

        if (reveal)
        {
            InvalidateMeasure();
            UpdateLayout();
            LayoutFill();
        }
    }

    /// <summary>A new network sample. Redraws only while the network page is on show.</summary>
    public void UpdateNetwork(NetworkSample? sample)
    {
        _netStats = sample;
        if (_showingNetwork && ExpandedPanel.Visibility == Visibility.Visible) _network.Show(sample);
    }

    /// <summary>A new sample from the system monitor. Redraws only while the monitor is on show.</summary>
    public void UpdateStats(SystemStats? stats)
    {
        _stats = stats;
        if (_showingMonitor && ExpandedPanel.Visibility == Visibility.Visible) _monitor.Show(stats);
    }

    #region Pages

    /// <summary>The monitor is page 0 when it is on; the transfers follow it in order.</summary>
    private int Offset => _monitorEnabled ? 2 : 0;

    private int PageCount => Offset + _transfers.Count;

    private string KeyOf(int page) => _monitorEnabled && page == 0 ? MonitorKey
        : _monitorEnabled && page == 1 ? NetworkKey
        : _transfers[page - Offset].Key;

    private int IndexOfSelected()
    {
        if (_monitorEnabled && _selectedKey == MonitorKey) return 0;
        if (_monitorEnabled && _selectedKey == NetworkKey) return 1;
        for (int i = 0; i < _transfers.Count; i++)
            if (_transfers[i].Key == _selectedKey) return i + Offset;
        return -1;
    }

    private void RenderPage(int index, bool animateBar)
    {
        _showingMonitor = _monitorEnabled && index == 0;
        _showingNetwork = _monitorEnabled && index == 1;
        if (_showingMonitor || _showingNetwork)
        {
            SetCardVisible(false);
            CopyHost.Visibility = Visibility.Collapsed;
            MonitorHost.Visibility = _showingMonitor ? Visibility.Visible : Visibility.Collapsed;
            NetworkHost.Visibility = _showingNetwork ? Visibility.Visible : Visibility.Collapsed;
            BeginAnimation(ShownProgressProperty, null);
            SetIndeterminate(false);
            if (_showingMonitor) _monitor.Show(_stats);
            else _network.Show(_netStats);
            return;
        }

        var transfer = _transfers[index - Offset];
        MonitorHost.Visibility = Visibility.Collapsed;
        NetworkHost.Visibility = Visibility.Collapsed;
        if (transfer.Direction == TransferDirection.Copy)
        {
            SetCardVisible(false);
            CopyHost.Visibility = Visibility.Visible;
            BeginAnimation(ShownProgressProperty, null);
            SetIndeterminate(false);
            RenderCopy(transfer);
            return;
        }

        CopyHost.Visibility = Visibility.Collapsed;
        SetCardVisible(true);
        Render(transfer, animateBar);
    }
    /// <summary>A copy page: files left, speed and time left, with the progress on the first tile.</summary>
    private void RenderCopy(BackgroundTransfer transfer)
    {
        CopyFilesText.Text = transfer.Name;
        CopyPercentText.Text = transfer.Progress is { } shown ? $"{Math.Round(shown * 100):0}%" : "";
        CopySpeedText.Text = transfer.Speed ?? "—";
        CopyTimeText.Text = transfer.TimeLeft ?? "—";

        double done = Math.Clamp(transfer.Progress ?? 0, 0, 1);
        CopyDoneColumn.Width = new GridLength(done, GridUnitType.Star);
        CopyLeftColumn.Width = new GridLength(Math.Max(0.0001, 1 - done), GridUnitType.Star);
    }

    private void SetCardVisible(bool visible)
    {
        var state = visible ? Visibility.Visible : Visibility.Collapsed;
        IconTile.Visibility = state;
        NameStack.Visibility = state;
        PercentText.Visibility = state;
        Track.Visibility = state;
    }

    private void Render(BackgroundTransfer transfer, bool animateBar)
    {
        var brush = BrushFor(transfer);
        var color = brush.Color;
        IconTile.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        IconArrow.Stroke = brush;
        IconArrow.Data = Geometry.Parse(transfer.IsDone
            ? "M 0,7 L 4.5,11.5 L 12,3"
            : transfer.Direction == TransferDirection.Copy
                ? "M 0,7 H 12 M 7,2 L 12,7 L 7,12"
                : transfer.Direction == TransferDirection.Upload
                ? "M 6,14 V 2 M 1,7 L 6,2 L 11,7 M 0,0 H 12"
                : "M 6,0 V 12 M 1,7 L 6,12 L 11,7 M 0,14 H 12");
        PercentText.Foreground = brush;
        Fill.Background = brush;

        NameText.Text = transfer.Name;
        NameText.ToolTip = transfer.FilePath ?? transfer.Name;
        double? progress = transfer.Progress;
        PercentText.Text = transfer.IsDone ? "Done" : progress is { } p ? $"{Math.Floor(p * 100):0}%" : "";
        PercentText.Visibility = PercentText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailText.Text = Describe(transfer);

        SetIndeterminate(progress == null);
        if (progress is { } value)
        {
            var glide = new DoubleAnimation(value, TimeSpan.FromMilliseconds(animateBar ? 950 : 0))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(ShownProgressProperty, glide);
        }
    }

    private void RenderPaging(int index)
    {
        bool many = PageCount > 1;
        PreviousButton.Visibility = NextButton.Visibility = many ? Visibility.Visible : Visibility.Hidden;
        PageDots.Children.Clear();
        PageDots.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        if (!many) return;
        for (int i = 0; i < PageCount; i++)
        {
            bool active = i == index;
            PageDots.Children.Add(new Rectangle
            {
                Width = active ? 12 : 5,
                Height = 5,
                RadiusX = 2.5,
                RadiusY = 2.5,
                Margin = new Thickness(2, 0, 2, 0),
                Fill = new SolidColorBrush(active ? Colors.White : Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF))
            });
        }
    }

    private void Step(int direction)
    {
        if (PageCount < 2) return;
        int index = IndexOfSelected();
        index = ((index < 0 ? 0 : index) + direction + PageCount) % PageCount;
        _selectedKey = KeyOf(index);

        // Snap the bar to the new page instead of gliding from the old one.
        BeginAnimation(ShownProgressProperty, null);
        ShownProgress = index < Offset ? 0 : _transfers[index - Offset].Progress ?? 0;
        RenderPage(index, animateBar: false);
        RenderPaging(index);

        var ease = new ExponentialEase { Exponent = 5, EasingMode = EasingMode.EaseOut };
        CardSlide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(direction * 28, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        Card.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    #endregion

    #region Progress bar

    private void SetIndeterminate(bool indeterminate)
    {
        if (_indeterminate == indeterminate) return;
        _indeterminate = indeterminate;
        if (indeterminate)
        {
            BeginAnimation(ShownProgressProperty, null);
            StartSweep();
        }
        else
        {
            FillSweep.BeginAnimation(TranslateTransform.XProperty, null);
            FillSweep.X = 0;
            LayoutFill();
        }
    }

    private void StartSweep()
    {
        double track = Track.ActualWidth;
        if (track <= 0) return;
        double width = Math.Round(track * 0.28);
        Fill.Width = width;
        FillSweep.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-width, track, TimeSpan.FromMilliseconds(1500))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private void LayoutFill()
    {
        if (_indeterminate == true) return;
        double track = Track.ActualWidth;
        if (track <= 0) return;
        double value = Math.Clamp(ShownProgress, 0, 1);
        // Never thinner than the rounded ends, so a fresh download still shows a dot.
        Fill.Width = value <= 0 ? 0 : Math.Max(5, track * value);
    }

    private void DrawCompactArc(double? progress)
    {
        bool spin = progress == null;
        if (spin != _compactSpinning)
        {
            _compactSpinning = spin;
            CompactArcSpin.BeginAnimation(RotateTransform.AngleProperty, spin
                ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever }
                : null);
            if (!spin) CompactArcSpin.Angle = 0;
        }
        CompactArc.Data = Arc(progress ?? 0.28);
    }

    private static Geometry Arc(double fraction)
    {
        const double c = 10, r = 9;
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction >= 0.999) return new EllipseGeometry(new Point(c, c), r, r);
        if (fraction <= 0.001) return Geometry.Empty;
        double angle = fraction * 2 * Math.PI - Math.PI / 2;
        var end = new Point(c + r * Math.Cos(angle), c + r * Math.Sin(angle));
        var figure = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    #endregion

    #region Text

    /// <summary>The Windows accent colour for an active transfer, green once it is done.</summary>
    private SolidColorBrush BrushFor(BackgroundTransfer t)
    {
        if (t.IsDone) return new SolidColorBrush(DoneColor);
        return TryFindResource("AccentColorBrush") as SolidColorBrush ?? new SolidColorBrush(DefaultAccent);
    }

    private static string Describe(BackgroundTransfer t)
    {
        if (!t.IsDone && t.Detail is { } detail) return detail;
        string source = t.IsNetworkOnly ? "All apps" : t.Source;
        if (t.IsDone) return $"Completed · {FormatBytes(t.Bytes)} · {source}";
        string size = t.Total > 0 ? $"{FormatBytes(t.Bytes)} of {FormatBytes(t.Total)}"
            : t.IsNetworkOnly ? $"{FormatBytes(t.Bytes)} so far" : FormatBytes(t.Bytes);
        string speed = t.IsPaused ? "Paused" : FormatSpeed(t.BytesPerSecond);
        string eta = "";
        if (!t.IsPaused && t.Total > 0 && t.BytesPerSecond > 1024)
        {
            var left = TimeSpan.FromSeconds((t.Total - t.Bytes) / t.BytesPerSecond);
            eta = left.TotalMinutes >= 1 ? $" · {Math.Ceiling(left.TotalMinutes):0} min left" : $" · {Math.Max(1, Math.Ceiling(left.TotalSeconds)):0}s left";
        }
        return $"{size} · {speed}{eta} · {source}";
    }

    public static string FormatBytes(long bytes)
    {
        double value = bytes;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int unit = 0;
        while (value >= 1000 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} B" : value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }

    public static string FormatSpeed(double bytesPerSecond) => FormatBytes((long)bytesPerSecond) + "/s";

    #endregion

    #region Input

    private void Arrow_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void Previous_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Step(-1);
    }

    private void Next_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Step(1);
    }

    /// <summary>Clicking a transfer's name shows the file in its folder.</summary>
    private void Name_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        int page = IndexOfSelected();
        if (page < Offset) return;
        var transfer = _transfers[page - Offset];
        if (transfer.FilePath is not { } path) return;
        try
        {
            string? existing = File.Exists(path) ? path
                : transfer.Key.StartsWith("file:") && File.Exists(transfer.Key[5..]) ? transfer.Key[5..]
                : null;
            if (existing != null) Process.Start("explorer.exe", $"/select,\"{existing}\"");
            else if (System.IO.Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder)) Process.Start("explorer.exe", $"\"{folder}\"");
        }
        catch (Exception ex)
        {
            App.Log($"TransferView: could not open {path}: {ex.Message}");
        }
    }

    #endregion
}
