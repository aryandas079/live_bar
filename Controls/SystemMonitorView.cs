using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>
/// CPU, GPU, memory and CPU temperature as four tiles in one row. Each tile shows its name, its value
/// and a thin bar. Text and tile colours follow the notch theme (light or dark).
/// </summary>
public sealed class SystemMonitorView : Grid
{
    private static readonly Brush Warm = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
    private static readonly Brush Hot = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));

    private readonly MetricCell _cpu = new("CPU");
    private readonly MetricCell _gpu = new("GPU");
    private readonly MetricCell _ram = new("MEMORY");
    private readonly MetricCell _temp = new("CPU TEMP");

    public SystemMonitorView()
    {
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        for (int i = 0; i < 4; i++) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Place(_cpu, 0);
        Place(_gpu, 1);
        Place(_ram, 2);
        Place(_temp, 3);
    }

    /// <summary>Shows or hides the temperature tile; the other tiles then share the row.</summary>
    public void SetTemperatureVisible(bool visible)
    {
        _temp.Root.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ColumnDefinitions[3].Width = new GridLength(visible ? 1 : 0, GridUnitType.Star);
    }

    /// <summary>Shows one sample. Null (before the first sample) shows dashes.</summary>
    public void Show(SystemStats? s)
    {
        if (s == null)
        {
            _cpu.Update(null, "—", "Reading…");
            _gpu.Update(null, "—", "Reading…");
            _ram.Update(null, "—", "Reading…");
            _temp.Update(null, "—", "Reading…");
            return;
        }

        _cpu.Update(s.CpuPercent, Percent(s.CpuPercent), "Processor use, all cores");
        _gpu.Update(s.GpuPercent, Percent(s.GpuPercent), s.GpuPercent == null ? "Windows reports no GPU counters" : "Busiest GPU engine");
        _ram.Update(s.RamPercent, $"{s.RamPercent:0}%", $"{s.RamUsedGb:0.0} of {s.RamTotalGb:0.0} GB in use");

        if (s.TempC is { } t)
        {
            Brush? tint = t >= 85 ? Hot : t >= 70 ? Warm : null;
            // The bar runs to 100 °C.
            _temp.Update(Math.Clamp(t, 0, 100), $"{t:0}°C", "Hottest temperature sensor Windows reports", tint);
        }
        else
        {
            _temp.Update(null, "—", "Windows reports no temperature on this PC");
        }
    }

    private static string Percent(double? value) => value is { } v ? $"{v:0}%" : "—";

    private void Place(MetricCell cell, int column)
    {
        Children.Add(cell.Root);
        Grid.SetColumn(cell.Root, column);
        cell.Root.Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0);
        cell.Root.VerticalAlignment = VerticalAlignment.Center;
    }

    private sealed class MetricCell
    {
        private readonly TextBlock _value;
        private readonly Border _fill;
        private readonly ColumnDefinition _filled = new() { Width = new GridLength(0, GridUnitType.Star) };
        private readonly ColumnDefinition _empty = new() { Width = new GridLength(1, GridUnitType.Star) };

        public Border Root { get; }

        public MetricCell(string caption)
        {
            var label = new TextBlock
            {
                Text = caption,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Opacity = 0.9
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

            _value = new TextBlock
            {
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 1, 0, 0)
            };
            _value.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            // The bar: a fill whose width is the value, over a faint track of the primary text colour.
            var bar = new Grid { Height = 4 };
            bar.ColumnDefinitions.Add(_filled);
            bar.ColumnDefinitions.Add(_empty);
            _fill = new Border { CornerRadius = new CornerRadius(2), Background = Brushes.Transparent };
            Grid.SetColumn(_fill, 0);
            bar.Children.Add(_fill);

            // The faint track sits behind the fill, so the fill keeps its full colour.
            var back = new Border { CornerRadius = new CornerRadius(2), Opacity = 0.14 };
            back.SetResourceReference(Border.BackgroundProperty, "TextPrimaryBrush");
            var track = new Grid { Height = 4, Margin = new Thickness(0, 8, 0, 0) };
            track.Children.Add(back);
            track.Children.Add(bar);

            var stack = new StackPanel();
            stack.Children.Add(label);
            stack.Children.Add(_value);
            stack.Children.Add(track);

            Root = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8, 11, 9),
                Child = stack
            };
            Root.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
        }

        public void Update(double? percent, string value, string tip, Brush? tint = null)
        {
            _value.Text = value;
            Root.ToolTip = tip;
            double p = percent is { } v ? Math.Clamp(v, 0, 100) : 0;
            _filled.Width = new GridLength(p, GridUnitType.Star);
            _empty.Width = new GridLength(100 - p, GridUnitType.Star);
            _fill.Background = tint ?? Root.TryFindResource("AccentColorBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF));
        }
    }
}
