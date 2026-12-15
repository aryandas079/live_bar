using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Vortice.WIC;
using FontWeight = System.Windows.FontWeight;
using Size = System.Windows.Size;

namespace WindowsLive.Controls;

/// <summary>
/// Wrapping text that shows emoji properly. WPF draws emoji as flat one-colour glyphs and splits
/// sequences such as a family or a skin tone into pieces. Here ordinary text stays in a normal
/// TextBlock, so it looks like the rest of the notch, and every emoji (a whole grapheme, so
/// sequences stay together) is drawn in colour by DirectWrite and placed inline.
/// </summary>
public sealed class EmojiTextBlock : Grid
{
    private static IDWriteFactory? _writeFactory;
    private static ID2D1Factory? _drawFactory;
    private static IWICImagingFactory? _imagingFactory;
    private static bool _unavailable;
    private static readonly Dictionary<(string, double, double), (BitmapSource Picture, double Width, double Height)> Cache = new();

    public static readonly DependencyProperty TextProperty = Register(nameof(Text), "", typeof(string));
    public static readonly DependencyProperty FontSizeProperty = Register(nameof(FontSize), 13.0, typeof(double));
    public static readonly DependencyProperty FontWeightProperty = Register(nameof(FontWeight), FontWeights.Normal, typeof(FontWeight));
    public static readonly DependencyProperty ForegroundProperty = Register(nameof(Foreground), Brushes.White, typeof(Brush));
    public static readonly DependencyProperty LineHeightProperty = Register(nameof(LineHeight), 0.0, typeof(double));

    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    private string? _builtFor;

    public EmojiTextBlock() => Children.Add(_text);

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double LineHeight { get => (double)GetValue(LineHeightProperty); set => SetValue(LineHeightProperty, value); }

    private static DependencyProperty Register(string name, object defaultValue, Type type) =>
        DependencyProperty.Register(name, type, typeof(EmojiTextBlock),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((EmojiTextBlock)d)._builtFor = null));

    protected override Size MeasureOverride(Size constraint)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        string key = $"{Text}|{FontSize}|{FontWeight}|{LineHeight}|{(Foreground as SolidColorBrush)?.Color}|{scale}";
        if (key != _builtFor)
        {
            _builtFor = key;
            Rebuild(scale);
        }
        return base.MeasureOverride(constraint);
    }

    private void Rebuild(double scale)
    {
        _text.FontSize = FontSize;
        _text.FontWeight = FontWeight;
        _text.Foreground = Foreground;
        if (LineHeight > 0)
        {
            _text.LineHeight = LineHeight;
            _text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }

        _text.Inlines.Clear();
        string text = Text ?? "";
        if (_unavailable || !ContainsEmoji(text))
        {
            _text.Text = text;
            return;
        }

        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            _text.Inlines.Add(new Run(plain.ToString()));
            plain.Clear();
        }

        var clusters = StringInfo.GetTextElementEnumerator(text);
        while (clusters.MoveNext())
        {
            string cluster = (string)clusters.Current;
            if (IsEmoji(cluster) && TryPicture(cluster, scale) is { } emoji)
            {
                Flush();
                // Slightly larger than the letters, and sitting a little low, like Windows' own emoji.
                var image = new Image
                {
                    Source = emoji.Picture,
                    Width = emoji.Width,
                    Height = emoji.Height,
                    Stretch = Stretch.None,
                    Margin = new Thickness(1, 0, 1, -2.5)
                };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                _text.Inlines.Add(new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center });
            }
            else
            {
                plain.Append(cluster);
            }
        }
        Flush();
    }

    /// <summary>True when the text holds anything that is drawn as an emoji.</summary>
    public static bool ContainsEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var clusters = StringInfo.GetTextElementEnumerator(text);
        while (clusters.MoveNext())
        {
            if (IsEmoji((string)clusters.Current)) return true;
        }
        return false;
    }

    // Symbols that are emoji by default; other symbols in these blocks stay ordinary text.
    private static readonly HashSet<int> EmojiByDefault =
    [
        0x231A, 0x231B, 0x23E9, 0x23EA, 0x23EB, 0x23EC, 0x23F0, 0x23F3, 0x25FD, 0x25FE, 0x2614, 0x2615, 0x267F, 0x2693,
        0x26A1, 0x26AA, 0x26AB, 0x26BD, 0x26BE, 0x26C4, 0x26C5, 0x26CE, 0x26D4, 0x26EA, 0x26F2, 0x26F3, 0x26F5, 0x26FA,
        0x26FD, 0x2705, 0x270A, 0x270B, 0x2728, 0x274C, 0x274E, 0x2753, 0x2754, 0x2755, 0x2757, 0x2795, 0x2796, 0x2797,
        0x27B0, 0x27BF, 0x2B1B, 0x2B1C, 0x2B50, 0x2B55
    ];

    internal static bool IsEmoji(string cluster)
    {
        bool onlyRegionalIndicators = true;
        foreach (Rune rune in cluster.EnumerateRunes())
        {
            int v = rune.Value;
            if (v is >= 0x1F1E6 and <= 0x1F1FF) continue; // Windows has no flag glyphs, so flags stay letters.
            onlyRegionalIndicators = false;
            if (v >= 0x1F000 || v is 0x200D or 0xFE0F or 0x20E3 || EmojiByDefault.Contains(v) ||
                (v >= 0x2648 && v <= 0x2653))
                return true;
        }
        return !onlyRegionalIndicators && false;
    }

    private (BitmapSource Picture, double Width, double Height)? TryPicture(string cluster, double scale)
    {
        double size = FontSize * 1.18;
        var key = (cluster, size, scale);
        if (Cache.TryGetValue(key, out var cached)) return cached;
        try
        {
            _writeFactory ??= DWrite.DWriteCreateFactory<IDWriteFactory>();
            _drawFactory ??= D2D1.D2D1CreateFactory<ID2D1Factory>();
            _imagingFactory ??= new IWICImagingFactory();

            using var format = _writeFactory.CreateTextFormat("Segoe UI Emoji", Vortice.DirectWrite.FontWeight.Normal,
                Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, (float)size);
            using var layout = _writeFactory.CreateTextLayout(cluster, format, 400, 200);
            double width = Math.Ceiling(layout.Metrics.WidthIncludingTrailingWhitespace);
            double height = Math.Ceiling(layout.Metrics.Height);
            uint pixelWidth = (uint)Math.Max(1, Math.Ceiling(width * scale));
            uint pixelHeight = (uint)Math.Max(1, Math.Ceiling(height * scale));

            using var bitmap = _imagingFactory.CreateBitmap(pixelWidth, pixelHeight,
                Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapCreateCacheOption.CacheOnLoad);
            var properties = new RenderTargetProperties(RenderTargetType.Default,
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied),
                (float)(96 * scale), (float)(96 * scale), RenderTargetUsage.None, FeatureLevel.Default);
            using var target = _drawFactory.CreateWicBitmapRenderTarget(bitmap, properties);
            using var brush = target.CreateSolidColorBrush(new Color4(1, 1, 1, 1));

            target.BeginDraw();
            target.Clear(new Color4(0, 0, 0, 0));
            target.DrawTextLayout(System.Numerics.Vector2.Zero, layout, brush, DrawTextOptions.EnableColorFont);
            target.EndDraw();

            int stride = (int)pixelWidth * 4;
            var pixels = new byte[stride * (int)pixelHeight];
            bitmap.CopyPixels((uint)stride, pixels);
            var source = BitmapSource.Create((int)pixelWidth, (int)pixelHeight, 96 * scale, 96 * scale,
                PixelFormats.Pbgra32, null, pixels, stride);
            source.Freeze();
            return Cache[key] = (source, width, height);
        }
        catch (Exception ex)
        {
            _unavailable = true;
            App.Log($"Emoji drawing is unavailable: {ex.Message}");
            return null;
        }
    }
}
