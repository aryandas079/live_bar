using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>
/// Live ping, download and upload as three tiles in one row, styled like the CPU, GPU and memory tiles.
/// </summary>
public sealed class NetworkMonitorView : Grid
{
    private readonly TextBlock _ping = new();
    private readonly TextBlock _down = new();
    private readonly TextBlock _up = new();

    public NetworkMonitorView()
    {
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        for (int i = 0; i < 3; i++) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Place(Tile("PING", _ping), 0);
        Place(Tile("DOWNLOAD", _down), 1);
        Place(Tile("UPLOAD", _up), 2);
    }

    /// <summary>Shows one sample. Null (before the first sample) shows dashes.</summary>
    public void Show(NetworkSample? s)
    {
        if (s == null)
        {
            _ping.Text = "—";
            _down.Text = "—";
            _up.Text = "—";
            return;
        }

        _ping.Text = s.PingMs is { } ms ? $"{ms:0} ms" : "—";
        _down.Text = s.Connected ? TransferView.FormatSpeed(s.DownBytesPerSecond) : "Offline";
        _up.Text = s.Connected ? TransferView.FormatSpeed(s.UpBytesPerSecond) : "Offline";
    }

    private static Border Tile(string caption, TextBlock value)
    {
        var label = new TextBlock
        {
            Text = caption,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Opacity = 0.9
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        value.FontSize = 18;
        value.FontWeight = FontWeights.SemiBold;
        value.Margin = new Thickness(0, 1, 0, 0);
        value.TextWrapping = TextWrapping.NoWrap;
        value.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        var stack = new StackPanel();
        stack.Children.Add(label);
        stack.Children.Add(value);

        var tile = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 8, 11, 9),
            Child = stack
        };
        tile.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
        return tile;
    }

    private void Place(Border tile, int column)
    {
        Children.Add(tile);
        Grid.SetColumn(tile, column);
        tile.Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0);
        tile.VerticalAlignment = VerticalAlignment.Center;
    }
}
