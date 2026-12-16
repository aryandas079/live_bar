using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace WindowsLive.Services;

/// <summary>A call ringing in an app's own call window.</summary>
public sealed record RingingWindowCall(IntPtr Window, string App, string Caller, string Kind, BitmapImage? Icon);

/// <summary>
/// Finds incoming calls that ring in an app's own window rather than in a Windows notification. WhatsApp,
/// Phone Link, Teams, Zoom and others show a small call window with an Accept button; this reads that window
/// with UI Automation, so the notch can show the caller and press Accept, Decline or Hang up for you.
/// Only small windows of the listed apps are read, so the main app windows are not searched every second.
/// </summary>
public sealed class CallWindowWatcher : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>Call apps by process name (without .exe), and the name shown for them.</summary>
    private static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WhatsApp.Root"] = "WhatsApp",
        ["WhatsApp"] = "WhatsApp",
        ["PhoneExperienceHost"] = "Phone Link",
        ["ms-teams"] = "Teams",
        ["Teams"] = "Teams",
        ["Zoom"] = "Zoom",
        ["Telegram"] = "Telegram",
        ["Signal"] = "Signal",
        ["Skype"] = "Skype",
        ["CiscoCollabHost"] = "Webex",
        ["Discord"] = "Discord",
        ["Messenger"] = "Messenger",
    };

    private static readonly string[] AcceptNames = { "Accept", "Answer", "Pick up" };
    private static readonly string[] DeclineNames = { "Decline", "Reject", "Ignore", "Hang up", "End call", "Dismiss" };
    private static readonly string[] HangUpNames = { "End call", "Hang up", "Leave", "End", "Disconnect", "Leave call" };
    private static readonly Regex KindPattern = new(@"\b(voice|video|audio)\s+call\b|\bincoming\b|\bcalling\b|\bringing\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const int MaxCallWindowSize = 1000; // physical pixels; call pop-ups are smaller than main windows

    private readonly object _gate = new();
    private System.Threading.Timer? _timer;
    private bool _busy;
    private RingingWindowCall? _current;
    private string? _lastLogged;
    private static readonly Dictionary<string, BitmapImage?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public RingingWindowCall? Current
    {
        get { lock (_gate) return _current; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_timer != null) return;
            _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(2), Interval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _current = null;
        }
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
            RingingWindowCall? found = FindRinging();
            bool changed;
            lock (_gate)
            {
                changed = found?.Window != _current?.Window || found?.Caller != _current?.Caller;
                _current = found;
            }
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log($"CallWindowWatcher: {ex.Message}");
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    private RingingWindowCall? FindRinging()
    {
        foreach (var (hwnd, app) in CallAppWindows(smallOnly: true))
        {
            AutomationElement? window = AutomationElement.FromHandle(hwnd);
            if (window == null) continue;
            var buttons = Buttons(window);
            if (!buttons.Any(b => StartsWithAny(b.Name, AcceptNames))) continue;

            var texts = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                .Cast<AutomationElement>()
                .Select(t => (t.Current.Name ?? "").Trim())
                .Where(t => t.Length > 0)
                .ToList();
            int kindIndex = texts.FindIndex(t => KindPattern.IsMatch(t));
            string kind = kindIndex >= 0 ? texts[kindIndex] : "Incoming call";
            string caller = (kindIndex > 0 ? texts[kindIndex - 1] : null)
                ?? texts.FirstOrDefault(t => !t.Equals(app, StringComparison.OrdinalIgnoreCase) && !KindPattern.IsMatch(t) && !StartsWithAny(t, AcceptNames) && t.Length <= 40)
                ?? app;

            string signature = $"{app}|{caller}|{string.Join(",", buttons.Select(b => b.Name))}";
            if (signature != _lastLogged)
            {
                _lastLogged = signature;
                App.Log($"Call window: app={app} caller='{caller}' kind='{kind}' buttons=[{string.Join(", ", buttons.Select(b => $"'{b.Name}'"))}]");
            }
            return new RingingWindowCall(hwnd, app, caller, kind, IconFor(app));
        }
        return null;
    }

    /// <summary>Presses the first button in the call window whose name starts with one of the labels.</summary>
    public static bool Press(IntPtr hwnd, bool accept)
    {
        try
        {
            AutomationElement? window = AutomationElement.FromHandle(hwnd);
            if (window == null) return false;
            var buttons = Buttons(window);
            var target = buttons.FirstOrDefault(b => StartsWithAny(b.Name, accept ? AcceptNames : DeclineNames));
            if (target.Element == null)
            {
                App.Log($"CallWindowWatcher: no {(accept ? "accept" : "decline")} button among [{string.Join(", ", buttons.Select(b => $"'{b.Name}'"))}]");
                return false;
            }
            return Invoke(target.Element);
        }
        catch (Exception ex)
        {
            App.Log($"CallWindowWatcher press: {ex.Message}");
            return false;
        }
    }

    /// <summary>Ends a connected call by pressing the app's own End call or Hang up button.</summary>
    public static bool HangUp(string? app)
    {
        if (string.IsNullOrEmpty(app)) return false;
        try
        {
            foreach (var (hwnd, windowApp) in CallAppWindows(smallOnly: false))
            {
                if (!string.Equals(windowApp, app, StringComparison.OrdinalIgnoreCase)) continue;
                AutomationElement? window = AutomationElement.FromHandle(hwnd);
                if (window == null) continue;
                var buttons = Buttons(window);
                var target = buttons.FirstOrDefault(b => HangUpNames.Any(n => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || b.Name.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase)));
                if (target.Element != null && Invoke(target.Element))
                {
                    App.Log($"CallWindowWatcher: hung up {app} with '{target.Name}'");
                    return true;
                }
            }
            App.Log($"CallWindowWatcher: no hang-up button found for {app}");
        }
        catch (Exception ex)
        {
            App.Log($"CallWindowWatcher hang up: {ex.Message}");
        }
        return false;
    }

    private static bool Invoke(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern))
        {
            ((InvokePattern)pattern).Invoke();
            return true;
        }
        return false;
    }

    private static List<(string Name, AutomationElement Element)> Buttons(AutomationElement window) =>
        window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>()
            .Select(b => ((b.Current.Name ?? "").Trim(), b))
            .ToList();

    private static bool StartsWithAny(string text, string[] names) =>
        names.Any(n => text.StartsWith(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>Packaged apps show their window under a frame host, so those are matched by the window's title.</summary>
    private static readonly Dictionary<string, string> TitleApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WhatsApp"] = "WhatsApp",
        ["Phone Link"] = "Phone Link",
        ["Microsoft Teams"] = "Teams",
        ["Teams"] = "Teams",
        ["Zoom"] = "Zoom",
        ["Zoom Meeting"] = "Zoom",
        ["Telegram"] = "Telegram",
        ["Signal"] = "Signal",
        ["Skype"] = "Skype",
        ["Discord"] = "Discord",
    };

    /// <summary>Visible top-level windows that belong to a call app, with the app's display name.</summary>
    private static List<(IntPtr Hwnd, string App)> CallAppWindows(bool smallOnly)
    {
        var result = new List<(IntPtr, string)>();
        var names = new Dictionary<uint, string?>();
        var title = new System.Text.StringBuilder(128);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (!names.TryGetValue(pid, out string? name))
            {
                try { name = Process.GetProcessById((int)pid).ProcessName; }
                catch { name = null; }
                names[pid] = name;
            }

            string? app = null;
            if (name != null && Apps.TryGetValue(name, out string? byProcess)) app = byProcess;
            if (app == null)
            {
                title.Clear();
                GetWindowText(hwnd, title, title.Capacity);
                if (TitleApps.TryGetValue(title.ToString().Trim(), out string? byTitle)) app = byTitle;
            }
            if (app == null) return true;

            if (smallOnly)
            {
                if (!GetWindowRect(hwnd, out Rect32 r)) return true;
                int w = r.Right - r.Left, h = r.Bottom - r.Top;
                if (w < 120 || h < 80 || w > MaxCallWindowSize || h > MaxCallWindowSize) return true;
            }
            result.Add((hwnd, app));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>The app's own icon, read once from its program file, for the badge on the caller's avatar.</summary>
    private static BitmapImage? IconFor(string app)
    {
        lock (IconCache)
        {
            if (IconCache.TryGetValue(app, out var cached)) return cached;
        }
        BitmapImage? image = null;
        try
        {
            string? path = Apps.Where(a => a.Value == app)
                .SelectMany(a => Process.GetProcessesByName(a.Key))
                .Select(p => { try { return p.MainModule?.FileName; } catch { return null; } })
                .FirstOrDefault(f => f != null);
            if (path != null)
            {
                var large = new IntPtr[1];
                if (ExtractIconEx(path, 0, large, null, 1) > 0 && large[0] != IntPtr.Zero)
                {
                    try
                    {
                        var source = Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(source));
                        using var stream = new MemoryStream();
                        encoder.Save(stream);
                        stream.Position = 0;
                        image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = stream;
                        image.EndInit();
                        image.Freeze();
                    }
                    finally
                    {
                        DestroyIcon(large[0]);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            App.Log($"CallWindowWatcher icon: {ex.Message}");
        }
        lock (IconCache) IconCache[app] = image;
        return image;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left, Top, Right, Bottom;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
