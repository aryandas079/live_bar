using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WindowsLive.Controls;

/// <summary>
/// Resizes the notch with a spring driven by the display's frame clock. A new target keeps the
/// current velocity, so hover, expand and activity changes can interrupt each other without a jump.
/// </summary>
public sealed class SpringSize
{
    private const double Stiffness = 28.0;       // rad/s: about a third of a second to settle
    private const double GrowDamping = 0.82;     // a slight overshoot when opening
    private const double ShrinkDamping = 1.0;    // no bounce when closing
    private const double MaxFrame = 1.0 / 30.0;  // a late frame slows the motion instead of teleporting
    private const double Step = 1.0 / 240.0;

    private readonly FrameworkElement _element;
    private double _width, _height, _widthVelocity, _heightVelocity, _widthDamping, _heightDamping;
    private TimeSpan? _lastFrame;
    private bool _running;

    public double TargetWidth { get; private set; }
    public double TargetHeight { get; private set; }

    public SpringSize(FrameworkElement element)
    {
        _element = element;
        _width = TargetWidth = element.Width;
        _height = TargetHeight = element.Height;
    }

    public void MoveTo(double width, double height)
    {
        if (width == TargetWidth && height == TargetHeight) return;
        TargetWidth = width;
        TargetHeight = height;
        _widthDamping = width > _width ? GrowDamping : ShrinkDamping;
        _heightDamping = height > _height ? GrowDamping : ShrinkDamping;
        if (_running) return;
        _running = true;
        _lastFrame = null;
        CompositionTarget.Rendering += OnRendering;
    }

    /// <summary>Sets the size at once, for the first layout before the notch is on screen.</summary>
    public void JumpTo(double width, double height)
    {
        Stop();
        _width = TargetWidth = width;
        _height = TargetHeight = height;
        _widthVelocity = _heightVelocity = 0;
        _element.Width = width;
        _element.Height = height;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        // WPF can raise Rendering more than once for the same frame.
        if (now == _lastFrame) return;
        double elapsed = _lastFrame is { } last ? Math.Min((now - last).TotalSeconds, MaxFrame) : 1.0 / 120.0;
        _lastFrame = now;

        for (double left = elapsed; left > 0; left -= Step)
        {
            double dt = Math.Min(left, Step);
            Advance(ref _width, ref _widthVelocity, TargetWidth, _widthDamping, dt);
            Advance(ref _height, ref _heightVelocity, TargetHeight, _heightDamping, dt);
        }

        if (AtRest(_width, _widthVelocity, TargetWidth) && AtRest(_height, _heightVelocity, TargetHeight))
        {
            JumpTo(TargetWidth, TargetHeight);
            return;
        }
        _element.Width = Math.Max(0, _width);
        _element.Height = Math.Max(0, _height);
    }

    private static void Advance(ref double value, ref double velocity, double target, double damping, double dt)
    {
        velocity += (Stiffness * Stiffness * (target - value) - 2 * damping * Stiffness * velocity) * dt;
        value += velocity * dt;
    }

    private static bool AtRest(double value, double velocity, double target) =>
        Math.Abs(value - target) < 0.3 && Math.Abs(velocity) < 8;
}

/// <summary>Content transitions: fade and scale only, so they cost no layout.</summary>
public static class Motion
{
    private static readonly ConditionalWeakTable<FrameworkElement, ScaleTransform> Scales = new();

    public static void Reveal(FrameworkElement view, double fromScale = 0.92)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        view.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });

        // Leave views that already use their own transform alone.
        if (!Scales.TryGetValue(view, out var scale))
        {
            if (view.RenderTransform != Transform.Identity) return;
            scale = new ScaleTransform();
            Scales.Add(view, scale);
            view.RenderTransform = scale;
            view.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        var grow = new DoubleAnimation(fromScale, 1, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new ExponentialEase { Exponent = 5, EasingMode = EasingMode.EaseOut }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }
}
