using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace WindowsLive.Services;

/// <summary>What is recording or listening to the microphone right now.</summary>
public sealed record RecordingState(bool Microphone, string? ScreenApp, bool SoundRecorder = false, string? CallApp = null)
{
    public static readonly RecordingState None = new(false, null, false);

    public bool Screen => ScreenApp != null;
    public bool Active => Microphone || Screen;

    /// <summary>A call app holds the microphone: the notch shows the in-call animation until the call ends.</summary>
    public bool InCall => CallApp != null;

    public string Title => Screen ? "Screen recording" : "Microphone in use";

    public string Subtitle => Screen && Microphone ? $"{ScreenApp} · microphone on"
        : Screen ? ScreenApp!
        : "An app is listening";
}

/// <summary>
/// Watches for the microphone being in use and for known screen recorders.
/// The microphone check asks Windows for active capture audio sessions, so it follows the device. Screen
/// recording is only known for recorders named in the list below; Windows does not report screen capture to
/// other apps, so a recorder that is not listed is not shown.
/// </summary>
public sealed class RecordingWatcher : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private static readonly Dictionary<string, string> RecorderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["obs64"] = "OBS",
        ["obs32"] = "OBS",
        ["bdcam"] = "Bandicam",
        ["Medal"] = "Medal",
        ["XSplit.Core"] = "XSplit",
        ["Streamlabs OBS"] = "Streamlabs",
        ["CamtasiaStudio"] = "Camtasia",
        ["TechSmith.Recorder"] = "Camtasia",
    };

    private readonly object _gate = new();
    private System.Threading.Timer? _timer;
    private bool _busy;
    private RecordingState _current = RecordingState.None;

    public event Action? Changed;

    public RecordingState Current
    {
        get { lock (_gate) return _current; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_timer != null) return;
            _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.Zero, Interval);
        }
    }

    public void Stop()
    {
        bool had;
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            had = _current.Active;
            _current = RecordingState.None;
        }
        if (had) Changed?.Invoke();
    }

    public void Dispose() => Stop();

    private void Tick()
    {
        lock (_gate)
        {
            if (_busy || _timer == null) return;
            _busy = true;
        }

        try
        {
            bool mic = MicrophoneInUse();
            var state = new RecordingState(mic, ScreenRecorder(), RecordingActions.SoundRecordingInProgress(), mic ? CallAppInUse() : null);
            bool changed;
            lock (_gate)
            {
                changed = state != _current;
                _current = state;
            }
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log($"RecordingWatcher: {ex.Message}");
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    private static string? CallAppInUse()
    {
        try
        {
            return MicrophoneProbe.CallAppCapturing();
        }
        catch (Exception ex)
        {
            App.Log($"RecordingWatcher call check: {ex.Message}");
            return null;
        }
    }

    private static bool MicrophoneInUse()
    {
        try
        {
            return MicrophoneProbe.CaptureActive();
        }
        catch (Exception ex)
        {
            App.Log($"RecordingWatcher microphone check: {ex.Message}");
            return false;
        }
    }
    private static string? ScreenRecorder()
    {
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (RecorderNames.TryGetValue(process.ProcessName, out string? display)) return display;
            }
            catch
            {
                // A process can exit while it is being read.
            }
            finally
            {
                process.Dispose();
            }
        }
        return null;
    }
}
