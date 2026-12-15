using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsLive.Models;

namespace WindowsLive.Controls;

/// <summary>Every activity the notch is running, one row each. A row opens its activity.</summary>
public partial class ActivityListView : UserControl
{
    public event Action<string>? ActivityChosen;

    public ActivityListView() => InitializeComponent();

    public void Show(IReadOnlyList<NotchActivity> activities)
    {
        Rows.Children.Clear();
        foreach (var activity in activities)
            Rows.Children.Add(BuildRow(activity));
        InvalidateMeasure();
        UpdateLayout();
    }

    private UIElement BuildRow(NotchActivity activity)
    {
        var accent = new SolidColorBrush(activity.Accent);
        var dot = new Ellipse { Width = 8, Height = 8, Fill = accent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };

        var title = new TextBlock
        {
            Text = activity.Title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Left,
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 170
        };
        var subtitle = new TextBlock
        {
            Text = activity.Subtitle,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Left,
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 150
        };

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        text.Children.Add(title);
        text.Children.Add(subtitle);

        var grid = new Grid { Margin = new Thickness(6, 4, 6, 4), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(text, 1);
        grid.Children.Add(dot);
        grid.Children.Add(text);

        string key = activity.Key;
        grid.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ActivityChosen?.Invoke(key);
        };
        return grid;
    }
}
