using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>A red dot that blinks while a recording or microphone use is on. No text.</summary>
public partial class RecordingIndicatorView : UserControl
{
    private bool _animating;

    public RecordingIndicatorView()
    {
        InitializeComponent();
        Loaded += (_, _) => StartAnimations();
        Unloaded += (_, _) => StopAnimations();
    }

    /// <summary>Shows the dot for the current state. The state is shown by the dot itself, so there is no text.</summary>
    public void Show(RecordingState state)
    {
        if (!_animating) StartAnimations();
    }

    private void StartAnimations()
    {
        if (_animating) return;
        _animating = true;
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        Dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.3, TimeSpan.FromMilliseconds(800))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });

        Ring.BeginAnimation(OpacityProperty, new DoubleAnimation(0.7, 0.0, TimeSpan.FromMilliseconds(1600))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        });
        RingScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.6, 1.6, TimeSpan.FromMilliseconds(1600))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        });
        RingScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.6, 1.6, TimeSpan.FromMilliseconds(1600))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        });
    }

    private void StopAnimations()
    {
        _animating = false;
        Dot.BeginAnimation(OpacityProperty, null);
        Ring.BeginAnimation(OpacityProperty, null);
        RingScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        RingScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }
}