using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WindowsLive.Controls;

public sealed class RecordingWaveform : FrameworkElement
{
    private static readonly SolidColorBrush Red = new(Color.FromRgb(255, 48, 60));
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(RecordingWaveform),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly double[] _samples = new double[32];

    public void Sample(double level)
    {
        // Interpolate from the currently displayed envelope, even on an early poll.
        double progress = (double)GetValue(ProgressProperty);
        for (int i = 0; i < _samples.Length - 1; i++)
            _samples[i] += (_samples[i + 1] - _samples[i]) * progress;
        _samples[^1] = Math.Clamp(level, 0, 1);
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250))
        {
            FillBehavior = FillBehavior.Stop
        });
    }

    public void Reset()
    {
        Array.Clear(_samples);
        BeginAnimation(ProgressProperty, null);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double progress = (double)GetValue(ProgressProperty);
        int count = Math.Clamp((int)(ActualWidth / 1.8), 2, _samples.Length - 1);
        for (int i = 0; i < count; i++)
        {
            int index = _samples.Length - count - 1 + i;
            double level = _samples[index] + (_samples[index + 1] - _samples[index]) * progress;
            double height = 1 + level * (ActualHeight - 1);
            double x = i * (ActualWidth - 1) / (count - 1);
            dc.DrawRoundedRectangle(Red, null, new Rect(x, (ActualHeight - height) / 2, 1, height), .5, .5);
        }
    }
}
