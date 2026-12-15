namespace WindowsLive.Services;

public enum TimerState { Idle, Running, Paused, Finished }

/// <summary>
/// The notch's own countdown. It counts against the wall clock, so time spent with the PC
/// asleep is included. All calls are expected on the UI thread.
/// </summary>
public sealed class NotchTimer
{
    private readonly Func<DateTime> _now;
    private DateTime _endsAt;
    private TimeSpan _held;

    public NotchTimer(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

    public TimerState State { get; private set; } = TimerState.Idle;

    /// <summary>The length that was started, including any added minutes.</summary>
    public TimeSpan Duration { get; private set; }

    /// <summary>Raised when the state changes: started, paused, resumed, finished or cleared.</summary>
    public event Action? Changed;

    public bool IsActive => State != TimerState.Idle;

    public TimeSpan Remaining => State switch
    {
        TimerState.Running => _endsAt > _now() ? _endsAt - _now() : TimeSpan.Zero,
        TimerState.Paused => _held,
        _ => TimeSpan.Zero
    };

    /// <summary>Share of the countdown still to run, from 1 down to 0.</summary>
    public double Fraction => Duration > TimeSpan.Zero ? Math.Clamp(Remaining / Duration, 0, 1) : 0;

    public void Start(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return;
        Duration = duration;
        _endsAt = _now() + duration;
        Set(TimerState.Running);
    }

    public void TogglePause()
    {
        if (State == TimerState.Running)
        {
            _held = Remaining;
            Set(TimerState.Paused);
        }
        else if (State == TimerState.Paused)
        {
            _endsAt = _now() + _held;
            Set(TimerState.Running);
        }
    }

    public void AddMinute()
    {
        var minute = TimeSpan.FromMinutes(1);
        switch (State)
        {
            case TimerState.Running:
                _endsAt += minute;
                Duration += minute;
                Changed?.Invoke();
                break;
            case TimerState.Paused:
                _held += minute;
                Duration += minute;
                Changed?.Invoke();
                break;
            case TimerState.Finished:
                Start(minute);
                break;
        }
    }

    public void Cancel()
    {
        if (State != TimerState.Idle) Set(TimerState.Idle);
    }

    /// <summary>Call a few times a second while running; finishes the countdown when it is due.</summary>
    public void Tick()
    {
        if (State == TimerState.Running && Remaining <= TimeSpan.Zero) Set(TimerState.Finished);
    }

    private void Set(TimerState state)
    {
        State = state;
        Changed?.Invoke();
    }

    /// <summary>"4:05" or "1:02:03", rounded up so it reads 0:00 only when done.</summary>
    public static string Format(TimeSpan time)
    {
        int total = (int)Math.Ceiling(Math.Max(0, time.TotalSeconds));
        int hours = total / 3600, minutes = total / 60 % 60, seconds = total % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes}:{seconds:00}";
    }
}
