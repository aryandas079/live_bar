using System;
using System.Diagnostics;

namespace WindowsLive.Services;

/// <summary>
/// A count-up stopwatch for the notch. It uses the high-resolution performance counter, so it reads to the
/// microsecond. It keeps counting while the notch is collapsed. All calls are expected on the UI thread.
/// </summary>
public sealed class NotchStopwatch
{
    private readonly Stopwatch _clock = new();
    private TimeSpan _accumulated;

    public bool Running => _clock.IsRunning;

    public TimeSpan Elapsed => _accumulated + _clock.Elapsed;

    public void Toggle()
    {
        if (_clock.IsRunning)
        {
            _accumulated += _clock.Elapsed;
            _clock.Reset();
        }
        else
        {
            _clock.Start();
        }
    }

    public void Reset()
    {
        _clock.Reset();
        _accumulated = TimeSpan.Zero;
    }

    /// <summary>mm:ss.ffffff: minutes, seconds and microseconds (6 digits).</summary>
    public static string Format(TimeSpan t)
    {
        long microseconds = (t.Ticks % TimeSpan.TicksPerSecond) / 10;
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{microseconds:000000}";
    }
}