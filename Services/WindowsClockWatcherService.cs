using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Threading;

namespace WindowsLive.Services;

public sealed record WindowsClockTimerInfo(string Key, string Name, TimeSpan RemainingTime, bool IsRunning);

public sealed class WindowsClockWatcherService
{
    private const string PackageFamily = "Microsoft.WindowsAlarms_8wekyb3d8bbwe";
    internal const string AppUserModelId = PackageFamily + "!App";
    private const string PlayPauseId = "TimerPlayPauseButton";
    private const string ResetId = "TimerResetButton";
    private static readonly string[] CountdownFormats = [@"h\:mm\:ss", @"hh\:mm\:ss", @"m\:ss", @"mm\:ss"];
    private static readonly Regex SpokenCountdown = new(
        @"^(?:(?<hours>[0-9]+) hours?\s+)?(?:(?<minutes>[0-9]+) minutes?\s+)?(?<seconds>[0-9]+) seconds?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _countdownTimer;
    private readonly SemaphoreSlim _clockAccess = new(1, 1);
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private DateTime _nextSettingsRead;
    private DateTime _nextWindowSearch;
    private IntPtr _clockWindow;
    private TimeSpan _lastSeen;
    private TimeSpan _estimatedEnd;

    public event Action<WindowsClockTimerInfo?>? TimerStateChanged;
    public WindowsClockTimerInfo? ActiveTimer { get; private set; }
    public bool HasActiveTimer => ActiveTimer != null;

    private sealed record TimerCard(
        WindowsClockTimerInfo Timer, AutomationElement PlayPause, AutomationElement Reset, bool IsActive);

    private sealed record ClockSnapshot(
        IReadOnlyList<TimerCard>? Cards, IReadOnlyList<WindowsClockTimerInfo>? SavedTimers, TimeSpan ObservedAt);

    public WindowsClockWatcherService()
    {
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _pollTimer.Tick += async (_, _) => await PollAsync();
        _countdownTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _countdownTimer.Tick += (_, _) => AdvanceCountdown();
    }

    public void Start()
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(Start);
            return;
        }

        _pollTimer.Start();
    }

    private async Task PollAsync()
    {
        if (!_clockAccess.Wait(0)) return;
        try
        {
            var snapshot = await Task.Run(ReadSnapshot);
            await _dispatcher.InvokeAsync(() => ApplySnapshot(snapshot));
        }
        catch (Exception ex)
        {
            App.Log($"Windows Clock timer sync failed: {ex.Message}");
        }
        finally
        {
            _clockAccess.Release();
        }
    }

    public async Task<bool> ControlActiveTimerAsync(WindowsClockTimerInfo timer, bool cancel)
    {
        // Polling and commands both read Clock on a worker thread. Keep the displayed
        // timer as the command target even if a different card starts meanwhile.
        await _clockAccess.WaitAsync();
        try
        {
            var result = await Task.Run(() => ControlTimer(timer, cancel));
            await _dispatcher.InvokeAsync(() => ApplySnapshot(result.Snapshot));
            if (!result.Confirmed)
            {
                App.Log("Windows Clock did not confirm the requested timer action.");
            }

            return result.Confirmed;
        }
        catch (Exception ex)
        {
            App.Log($"Windows Clock timer action failed: {ex.Message}");
            return false;
        }
        finally
        {
            _clockAccess.Release();
        }
    }

    private (ClockSnapshot Snapshot, bool Confirmed) ControlTimer(WindowsClockTimerInfo target, bool cancel)
    {
        ClockSnapshot snapshot = ReadSnapshot();
        try
        {
            if (snapshot.Cards == null)
            {
                var window = GetClockWindow();
                if (window == IntPtr.Zero || IsIconic(window))
                {
                    if (window == IntPtr.Zero) ActivateClock();
                    else ShowWindowAsync(window, 9); // SW_RESTORE
                }

                bool selectedTimerPage = false;
                snapshot = WaitFor(snapshot, view =>
                {
                    if (view.Cards != null) return true;

                    window = GetClockWindow();
                    if (!selectedTimerPage && window != IntPtr.Zero && !IsIconic(window))
                    {
                        try
                        {
                            selectedTimerPage = TrySelectTimerPage(window);
                        }
                        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
                        {
                            // The frame may be restored before its UIA provider is ready.
                        }
                    }
                    return false;
                }, timeoutMilliseconds: 4000);
            }

            var card = FindCard(snapshot.Cards, target);
            if (card == null && snapshot.Cards != null)
            {
                snapshot = WaitFor(snapshot, view => FindCard(view.Cards, target) != null, timeoutMilliseconds: 600);
                card = FindCard(snapshot.Cards, target);
            }
            if (card == null || !card.IsActive) return (snapshot, false);

            // Reset starts a fresh countdown if Clock is still running the
            // timer. Stop it first so Cancel returns the preset to idle.
            if (cancel && card.Timer.IsRunning)
            {
                if (!TryInvoke(card.PlayPause)) return (snapshot, false);
                snapshot = WaitFor(snapshot, view => FindCard(view.Cards, card.Timer) is
                    { IsActive: false } or { Timer.IsRunning: false });
                card = FindCard(snapshot.Cards, card.Timer);
                if (card is { IsActive: false }) return (snapshot, true);
                if (card == null || card.Timer.IsRunning) return (snapshot, false);
            }

            if (!cancel && card.Timer.IsRunning != target.IsRunning)
            {
                return (snapshot, true);
            }

            if (!TryInvoke(cancel ? card.Reset : card.PlayPause)) return (snapshot, false);

            bool DidChange(ClockSnapshot view)
            {
                var updated = FindCard(view.Cards, card.Timer);
                return cancel
                    ? updated is { IsActive: false }
                    : updated is { IsActive: true } && updated.Timer.IsRunning != target.IsRunning;
            }

            snapshot = WaitFor(snapshot, DidChange);
            return (snapshot, DidChange(snapshot));
        }
        catch (Exception ex)
        {
            App.Log($"Windows Clock timer action failed: {ex.Message}");
            return (ReadSnapshot(), false);
        }
    }

    private ClockSnapshot WaitFor(ClockSnapshot snapshot, Func<ClockSnapshot, bool> condition, int timeoutMilliseconds = 2500)
    {
        var wait = Stopwatch.StartNew();
        while (!condition(snapshot) && wait.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Thread.Sleep(55);
            snapshot = ReadSnapshot();
        }

        return snapshot;
    }

    private static void ActivateClock()
    {
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        try
        {
            manager.ActivateApplication(AppUserModelId, null, 0, out _);
        }
        finally
        {
            Marshal.ReleaseComObject(manager);
        }
    }

    private static TimerCard? FindCard(IReadOnlyList<TimerCard>? cards, WindowsClockTimerInfo target)
    {
        if (cards == null) return null;
        var match = cards.FirstOrDefault(card => card.Timer.Key == target.Key);
        if (match != null) return match;

        // A page rebuild, or switching from saved state to the live UI, can
        // change a card's UI Automation runtime ID. Only retarget a unique name.
        var namedCards = cards.Where(card => card.Timer.Name == target.Name).Take(2).ToArray();
        return namedCards.Length == 1 ? namedCards[0] : null;
    }

    private static bool TryInvoke(AutomationElement button)
    {
        if (!button.Current.IsEnabled ||
            !button.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
        {
            return false;
        }

        ((InvokePattern)pattern).Invoke();
        return true;
    }

    private ClockSnapshot ReadSnapshot()
    {
        IReadOnlyList<TimerCard>? cards = null;
        try
        {
            IntPtr window = GetClockWindow();
            if (window != IntPtr.Zero && !IsIconic(window))
            {
                cards = ReadTimerCards(window);
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException or IndexOutOfRangeException)
        {
            // Clock can replace its accessibility tree while navigating or closing.
        }

        IReadOnlyList<WindowsClockTimerInfo>? saved = null;
        var now = DateTime.UtcNow;
        if (cards == null && now >= _nextSettingsRead)
        {
            _nextSettingsRead = now.AddSeconds(1);
            saved = ReadSavedTimers(now);
        }

        return new ClockSnapshot(cards, saved, _elapsed.Elapsed);
    }

    private void ApplySnapshot(ClockSnapshot snapshot)
    {
        var previous = ActiveTimer;
        WindowsClockTimerInfo? timer;

        if (snapshot.Cards is { } cards)
        {
            var displayed = previous == null ? null : FindCard(cards, previous);
            timer = displayed is { IsActive: true } ? displayed.Timer
                : cards.FirstOrDefault(card => card.IsActive && card.Timer.IsRunning)?.Timer
                    ?? cards.FirstOrDefault(card => card.IsActive)?.Timer;
            if (timer == null && previous != null && displayed == null &&
                snapshot.ObservedAt - _lastSeen < TimeSpan.FromMilliseconds(500))
            {
                // A virtualized card can disappear while Clock updates its tree.
                return;
            }
        }
        else if (snapshot.SavedTimers is { } saved)
        {
            var matches = previous == null ? [] : saved
                .Where(item => item.Key == previous.Key || item.Name == previous.Name).Take(2).ToArray();

            timer = matches.Length == 1 ? matches[0] : saved.FirstOrDefault(item => item.IsRunning) ?? saved.FirstOrDefault();
        }
        else if (previous is { IsRunning: false } && _clockWindow == IntPtr.Zero &&
                 snapshot.ObservedAt - _lastSeen > TimeSpan.FromSeconds(3))
        {
            timer = null;
        }
        else
        {
            return;
        }

        if (timer != null) _lastSeen = snapshot.ObservedAt;
        if (timer is { IsRunning: true })
        {
            // Clock's accessibility text rounds down to whole seconds. Keep a
            // monotonic deadline between observations so the polling interval
            // and brief gaps in UI Automation do not repeat or skip display ticks.
            bool coarse = snapshot.Cards != null;
            var candidateEnd = snapshot.ObservedAt + timer.RemainingTime +
                (coarse ? TimeSpan.FromMilliseconds(850) : TimeSpan.Zero);
            bool sameRun = previous is { IsRunning: true } &&
                (previous.Key == timer.Key || previous.Name == timer.Name);
            if (!sameRun || Math.Abs((candidateEnd - _estimatedEnd).TotalSeconds) > 1.5)
            {
                _estimatedEnd = candidateEnd;
            }

            timer = timer with { RemainingTime = RemainingForDisplay() };
            if (!_countdownTimer.IsEnabled) _countdownTimer.Start();
        }
        else
        {
            _countdownTimer.Stop();
        }

        PublishTimer(timer);
    }

    private TimeSpan RemainingForDisplay() =>
        TimeSpan.FromTicks(Math.Max(1, (_estimatedEnd - _elapsed.Elapsed).Ticks));

    private void AdvanceCountdown()
    {
        if (ActiveTimer is not { IsRunning: true } timer) return;
        if (_elapsed.Elapsed - _estimatedEnd > TimeSpan.FromSeconds(1))
        {
            _countdownTimer.Stop();
            PublishTimer(null);
            return;
        }

        PublishTimer(timer with { RemainingTime = RemainingForDisplay() });
    }

    private void PublishTimer(WindowsClockTimerInfo? timer)
    {
        var previous = ActiveTimer;
        ActiveTimer = timer;
        if (previous?.Key != timer?.Key || previous?.IsRunning != timer?.IsRunning ||
            DisplaySeconds(previous) != DisplaySeconds(timer))
        {
            if (previous?.Key != timer?.Key || previous?.IsRunning != timer?.IsRunning)
            {
                App.Log(timer == null ? "Windows Clock timer cleared."
                    : $"Windows Clock timer synchronized: running={timer.IsRunning}, remaining={timer.RemainingTime:c}");
            }
            TimerStateChanged?.Invoke(timer);
        }
    }

    private static int DisplaySeconds(WindowsClockTimerInfo? timer) =>
        timer == null ? 0 : Math.Max(1, (int)timer.RemainingTime.TotalSeconds);

    private static bool TrySelectTimerPage(IntPtr window)
    {
        var nav = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "TimerButton"));
        if (nav?.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection) == true)
        {
            ((SelectionItemPattern)selection).Select();
            return true;
        }

        if (nav?.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke) == true)
        {
            ((InvokePattern)invoke).Invoke();
            return true;
        }

        return false;
    }

    private static IReadOnlyList<TimerCard>? ReadTimerCards(IntPtr window)
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element | TreeScope.Descendants };
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.AutomationIdProperty);
        request.Add(AutomationElement.IsEnabledProperty);
        request.Add(AutomationElement.RuntimeIdProperty);
        var root = AutomationElement.FromHandle(window);
        AutomationElementCollection timerCards;
        using (request.Activate())
        {
            timerCards = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "TimerViewGrid"));
        }

        var cards = new List<TimerCard>();
        IReadOnlyList<WindowsClockTimerInfo>? saved = null;
        foreach (AutomationElement card in timerCards)
        {
            var controls = Descendants(card).ToLookup(element => element.Cached.AutomationId);
            var playPause = controls[PlayPauseId].FirstOrDefault();
            var reset = controls[ResetId].FirstOrDefault();
            var value = controls["TimerValueText"].FirstOrDefault()?.Cached.Name;
            if (playPause == null || reset == null || string.IsNullOrWhiteSpace(value)) continue;

            var name = UwpResourceResolver.Clean(controls["TimerNameText"].FirstOrDefault()?.Cached.Name, "Timer");
            string action = playPause.Cached.Name ?? "";
            bool running = action.EndsWith("Pause", StringComparison.OrdinalIgnoreCase) ||
                (!action.EndsWith("Start", StringComparison.OrdinalIgnoreCase) &&
                 !action.EndsWith("Resume", StringComparison.OrdinalIgnoreCase) && controls["FinishTimeText"].Any());
            bool active = running || reset.Cached.IsEnabled;
            if (!TryParseCountdown(value, out var remaining) && active)
            {
                // The accessibility provider localizes its spoken countdown. Use
                // Clock's saved numeric value when the live text cannot be parsed.
                saved ??= ReadSavedTimers(DateTime.UtcNow) ?? [];
                var matches = saved.Where(timer => timer.Name == name && timer.IsRunning == running).Take(2).ToArray();
                if (matches.Length == 1) remaining = matches[0].RemainingTime;
                else continue;
            }

            var runtimeId = (int[])card.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty);
            string key = "clock:" + string.Join(".", runtimeId);
            cards.Add(new TimerCard(new WindowsClockTimerInfo(key, name, remaining, running), playPause, reset,
                active && remaining > TimeSpan.Zero));
        }

        return cards.Count > 0 ? cards : null;
    }

    private static IEnumerable<AutomationElement> Descendants(AutomationElement scope)
    {
        foreach (AutomationElement child in scope.CachedChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static bool TryParseCountdown(string value, out TimeSpan remaining)
    {
        if (TimeSpan.TryParseExact(value, CountdownFormats, CultureInfo.InvariantCulture, out remaining)) return true;

        var match = SpokenCountdown.Match(value);
        if (!match.Success) return false;
        int.TryParse(match.Groups["hours"].Value, out int hours);
        int.TryParse(match.Groups["minutes"].Value, out int minutes);
        int.TryParse(match.Groups["seconds"].Value, out int seconds);
        remaining = new TimeSpan(hours, minutes, seconds);
        return true;
    }


    private static IReadOnlyList<WindowsClockTimerInfo>? ReadSavedTimers(DateTime now)
    {
        try
        {
            var appData = Windows.Management.Core.ApplicationDataManager.CreateForPackageFamily(PackageFamily);
            if (!appData.LocalSettings.Containers.TryGetValue("Timers", out var container)) return null;

            var timers = new List<WindowsClockTimerInfo>();
            foreach (var entry in container.Values)
            {
                if (entry.Value is not Windows.Storage.ApplicationDataCompositeValue saved) continue;
                var duration = TimeSpan.FromTicks(ReadTicks(saved, "Duration"));
                var remaining = TimeSpan.FromTicks(ReadTicks(saved, "RemainingTime"));
                long started = ReadTicks(saved, "StartTime");
                bool running = started > 0;
                if (running)
                {
                    var elapsed = now - DateTime.FromFileTimeUtc(started);
                    if (elapsed < TimeSpan.Zero) continue;
                    remaining = (remaining > TimeSpan.Zero ? remaining : duration) - elapsed;
                }
                else if (remaining >= duration)
                {
                    continue; // Preset exists, but has never started or has already been reset.
                }

                if (remaining <= TimeSpan.Zero) continue;
                saved.TryGetValue("Name", out var name);
                timers.Add(new WindowsClockTimerInfo(entry.Key,
                    UwpResourceResolver.Clean(name?.ToString(), "Timer"), remaining, running));
            }

            return timers;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static long ReadTicks(Windows.Storage.ApplicationDataCompositeValue values, string key) =>
        values.TryGetValue(key, out var value) && value is long ticks ? ticks : 0;

    private IntPtr GetClockWindow()
    {
        if (_clockWindow != IntPtr.Zero && IsWindow(_clockWindow)) return _clockWindow;
        _clockWindow = IntPtr.Zero;
        var now = DateTime.UtcNow;
        if (now < _nextWindowSearch) return IntPtr.Zero;
        _nextWindowSearch = now.AddMilliseconds(500);

        var processes = Process.GetProcessesByName("Time");
        var clockPids = new HashSet<uint>();
        foreach (var process in processes)
        {
            using (process) clockPids.Add((uint)process.Id);
        }
        if (clockPids.Count == 0) return IntPtr.Zero;

        IntPtr standaloneWindow = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) && !IsIconic(window)) return true;
            var className = new StringBuilder(64);
            GetClassName(window, className, className.Capacity);
            if (className.ToString() != "ApplicationFrameWindow")
            {
                GetWindowThreadProcessId(window, out uint pid);
                if (standaloneWindow == IntPtr.Zero && clockPids.Contains(pid))
                {
                    standaloneWindow = window;
                }
                return true;
            }

            // Prefer the shell's Clock frame over auxiliary windows owned by
            // Time.exe. Clock can detach its content from this frame on minimize.
            bool isClock = IsClockAppFrame(window);
            if (!isClock)
            {
                EnumChildWindows(window, (child, _) =>
                {
                    GetWindowThreadProcessId(child, out uint childPid);
                    isClock = clockPids.Contains(childPid);
                    return !isClock;
                }, IntPtr.Zero);
            }

            if (isClock) _clockWindow = window;
            return !isClock;
        }, IntPtr.Zero);

        if (_clockWindow == IntPtr.Zero) _clockWindow = standaloneWindow;
        return _clockWindow;
    }

    private static bool IsClockAppFrame(IntPtr window)
    {
        var interfaceId = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, in interfaceId, out var store) < 0) return false;

        try
        {
            var appIdKey = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
            store.GetValue(in appIdKey, out var value);
            try
            {
                return value.Type == (ushort)VarEnum.VT_LPWSTR &&
                    string.Equals(Marshal.PtrToStringUni(value.Pointer), AppUserModelId,
                        StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint property)
    {
        private readonly Guid _format = format;
        private readonly uint _property = property;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
        [FieldOffset(8)] private CountedArray _array;

        [StructLayout(LayoutKind.Sequential)]
        private struct CountedArray
        {
            public uint Count;
            public IntPtr Pointer;
        }
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, in Guid interfaceId, out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr window, EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [ComImport]
    [Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;

    [ComImport]
    [Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        void ActivateApplication(
            [MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments,
            uint options,
            out uint processId);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
