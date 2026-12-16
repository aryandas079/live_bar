using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsLive.Controls;

/// <summary>
/// The clipboard and file shelf in one minimal card. The Clipboard tab keeps the last text you copied; the
/// Shelf tab holds files, shown as tiles with a preview or icon and a name. Nothing is written to disk.
/// </summary>
public partial class ClipboardShelfView : UserControl
{
    private const int MaxItems = 10;

    private static readonly Color CopyColor = Color.FromRgb(0x30, 0xD1, 0x58);
    private static readonly Color RemoveColor = Color.FromRgb(0xFF, 0x45, 0x3A);
    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp" };

    private readonly List<string> _clipboard = new();
    private readonly List<string> _shelf = new();
    private bool _showShelf;

    /// <summary>Asks the main window to share these files through the Windows share sheet.</summary>
    public event Action<string[]>? ShareRequested;

    public ClipboardShelfView()
    {
        InitializeComponent();
        Render();
    }

    /// <summary>A new piece of text was copied.</summary>
    public void AddClipboardText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _clipboard.RemoveAll(t => t == text);
        _clipboard.Insert(0, text);
        if (_clipboard.Count > MaxItems) _clipboard.RemoveRange(MaxItems, _clipboard.Count - MaxItems);
        if (!_showShelf) Render();
    }

    /// <summary>Puts files on the shelf and shows it.</summary>
    public void AddFiles(string[] files)
    {
        foreach (string file in files)
        {
            if (!_shelf.Contains(file, StringComparer.OrdinalIgnoreCase)) _shelf.Insert(0, file);
        }
        if (_shelf.Count > MaxItems) _shelf.RemoveRange(MaxItems, _shelf.Count - MaxItems);
        _showShelf = true;
        Render();
    }

    /// <summary>Shows the shelf tab (used when files are dragged over the notch).</summary>
    public void ShowShelf()
    {
        _showShelf = true;
        Render();
    }

    private void ClipboardTab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _showShelf = false;
        Render();
    }

    private void ShelfTab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _showShelf = true;
        Render();
    }

    private void Clear_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_showShelf) _shelf.Clear();
        else _clipboard.Clear();
        Render();
    }

    private void Body_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Body_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Body_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files);
    }

    private void Render()
    {
        Items.Children.Clear();
        ClipboardTab.Background = _showShelf ? Brushes.Transparent : Accent();
        ShelfTab.Background = _showShelf ? Accent() : Brushes.Transparent;

        if (_showShelf)
        {
            CountText.Text = _shelf.Count == 0 ? "" : $"{_shelf.Count} file{(_shelf.Count == 1 ? "" : "s")}";
            ShareButton.Visibility = _shelf.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ClearText.Visibility = _shelf.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_shelf.Count == 0)
            {
                Items.Children.Add(Hint("Drop files here"));
                return;
            }

            var tiles = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (string file in _shelf) tiles.Children.Add(FileTile(file));
            Items.Children.Add(tiles);
        }
        else
        {
            CountText.Text = _clipboard.Count == 0 ? "" : $"{_clipboard.Count} copied";
            ShareButton.Visibility = Visibility.Collapsed;
            ClearText.Visibility = _clipboard.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_clipboard.Count == 0)
            {
                Items.Children.Add(Hint("Text you copy appears here"));
                return;
            }
            foreach (string text in _clipboard) Items.Children.Add(TextRow(text));
        }
    }

    /// <summary>A file as a small tile: a picture preview for images, an icon otherwise, and its name below.</summary>
    private Border FileTile(string path)
    {
        var preview = new Grid { Width = 64, Height = 56 };
        string extension = Path.GetExtension(path);
        if (ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && File.Exists(path))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.DecodePixelWidth = 128;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                preview.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8),
                    ClipToBounds = true,
                    Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill }
                });
            }
            catch
            {
                preview.Children.Add(FileGlyph());
            }
        }
        else
        {
            preview.Children.Add(FileGlyph());
        }

        var name = new TextBlock
        {
            Text = Path.GetFileName(path),
            FontSize = 10.5,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Width = 74,
            Margin = new Thickness(0, 4, 0, 0),
            ToolTip = path,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(preview);
        stack.Children.Add(name);

        var tile = new Border
        {
            Width = 84,
            Padding = new Thickness(4, 6, 4, 6),
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            Cursor = Cursors.Hand,
            ToolTip = "Click to open. Right-click to remove.",
            Background = Brushes.Transparent,
            Child = stack
        };
        bool pressed = false;
        Point start = new();
        tile.MouseLeftButtonDown += (_, e) =>
        {
            pressed = true;
            start = e.GetPosition(tile);
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            e.Handled = true;
            OpenFolder(path);
        };
        tile.MouseLeave += (_, _) => pressed = false;
        tile.MouseMove += (_, e) =>
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            Point now = e.GetPosition(tile);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = false;
            // Dragging a tile out gives the file to any app (Explorer, chat, mail), like dragging from Explorer.
            var data = new DataObject(DataFormats.FileDrop, new[] { path });
            DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy);
        };
        tile.MouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            _shelf.Remove(path);
            Render();
        };
        return tile;
    }

    private static TextBlock FileGlyph() => new()
    {
        Text = "", // document
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = 26,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Opacity = 0.75
    };

    private void Share_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_shelf.Count > 0) ShareRequested?.Invoke(_shelf.ToArray());
    }

    private Border TextRow(string text)
    {
        var label = new TextBlock
        {
            Text = text.Replace("\r", " ").Replace("\n", " "),
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        actions.Children.Add(Pill("Copy", CopyColor, () => Clipboard.SetText(text)));
        actions.Children.Add(Pill("Remove", RemoveColor, () => { _clipboard.Remove(text); Render(); }));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(label, 0);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(label);
        grid.Children.Add(actions);

        return new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8, 8, 8), Margin = new Thickness(0, 2, 0, 2), Child = grid };
    }

    /// <summary>A small button tinted with its colour: the colour is the background at low strength, and the text is the colour.</summary>
    private static Border Pill(string text, Color color, Action onClick)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var pill = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(11, 4, 11, 4),
            Margin = new Thickness(6, 0, 0, 0),
            Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)),
            Child = label
        };
        pill.MouseDown += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return pill;
    }

    private TextBlock Hint(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 22, 0, 22) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        return block;
    }

    private static void OpenFolder(string path)
    {
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch
        {
            // The file may have been moved; nothing to open.
        }
    }

    private Brush Accent() => TryFindResource("AccentColorBrush") as Brush ?? Brushes.DodgerBlue;
}
