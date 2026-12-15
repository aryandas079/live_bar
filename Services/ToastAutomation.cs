using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace WindowsLive.Services;

public enum ToastReplyResult { Sent, NoReplyBox, NotFound, Failed }

/// <summary>What a notification offers beyond being read: its own buttons and a reply box.</summary>
public sealed record ToastProbe(IReadOnlyList<string> Actions, bool HasReplyBox, string? ReplyHint);

/// <summary>
/// Windows does not tell other apps which buttons or reply box a notification has, so this reads
/// them from the notification as Windows draws it (the pop-up, or its card in Notification Center)
/// and presses them the way a click would. It is best effort: when Windows hides the pop-up, for
/// example under Do not disturb, the Notification Center card is used instead.
/// </summary>
internal static class ToastAutomation
{
    private static readonly Regex SendLabel = new(@"^\s*(reply|send|post|respond)", RegexOptions.IgnoreCase);

    /// <summary>Looks for the pop-up of a notification that has just arrived.</summary>
    internal static ToastProbe? ProbePopup(string title, TimeSpan patience)
    {
        try { return OnStaThread(() => ProbePopupCore(title, patience)); }
        catch (Exception ex)
        {
            App.Log($"Reading the pop-up failed: {ex.InnerException?.Message ?? ex.Message}");
            return null;
        }
    }

    private static ToastProbe? ProbePopupCore(string title, TimeSpan patience)
    {
        var wait = Stopwatch.StartNew();
        do
        {
            try
            {
                if (FindPopup(title) is { } popup)
                {
                    var elements = Descendants(popup).ToList();
                    var actions = ActionButtons(elements).Select(b => (b.Cached.Name ?? "").Trim())
                        .Where(n => n.Length > 0).Distinct().ToList();
                    var edit = elements.FirstOrDefault(e => e.Cached.ControlType == ControlType.Edit);
                    return new ToastProbe(actions, edit != null, edit?.Cached.Name);
                }
            }
            catch (Exception ex) when (IsTransient(ex))
            {
            }
            Thread.Sleep(250);
        }
        while (wait.Elapsed < patience);
        return null;
    }

    /// <summary>Types <paramref name="text"/> into the notification's reply box and presses its send button.</summary>
    internal static (ToastReplyResult Result, bool OpenedCenter) Reply(string appName, string title, string text)
    {
        try { return OnStaThread(() => ReplyCore(appName, title, text)); }
        catch (Exception ex)
        {
            App.Log($"Reply to '{title}' failed: {ex.InnerException?.Message ?? ex.Message}");
            return (ToastReplyResult.Failed, false);
        }
    }

    private static (ToastReplyResult Result, bool OpenedCenter) ReplyCore(string appName, string title, string text)
    {
        try
        {
            if (FindPopup(title) is { } popup)
            {
                var result = SendReply(Descendants(popup).ToList(), text);
                if (result != ToastReplyResult.NotFound) return (result, false);
            }
        }
        catch (Exception ex) when (IsTransient(ex))
        {
        }

        return InCenter(appName, title, elements => SendReply(elements, text));
    }

    /// <summary>Presses one of the notification's own buttons, such as "Mark as read".</summary>
    internal static (bool Pressed, bool OpenedCenter) Press(string appName, string title, params string[] labels)
    {
        try { return OnStaThread(() => PressCore(appName, title, labels)); }
        catch (Exception ex)
        {
            App.Log($"Pressing [{string.Join(", ", labels)}] on '{title}' failed: {ex.InnerException?.Message ?? ex.Message}");
            return (false, false);
        }
    }

    private static (bool Pressed, bool OpenedCenter) PressCore(string appName, string title, string[] labels)
    {
        try
        {
            if (FindPopup(title) is { } popup && labels.Any(label => PressByLabel(Descendants(popup).ToList(), label)))
                return (true, false);
        }
        catch (Exception ex) when (IsTransient(ex))
        {
        }

        string? pressed = null;
        List<string> seen = [];
        var (result, opened) = InCenter(appName, title, elements =>
        {
            foreach (var label in labels)
            {
                if (!PressByLabel(elements, label)) continue;
                pressed = label;
                return ToastReplyResult.Sent;
            }
            seen = elements.Where(e => e.Cached.ControlType == ControlType.Button)
                .Select(e => (e.Cached.Name ?? "").Trim()).Where(n => n.Length > 0).Distinct().ToList();
            return ToastReplyResult.NotFound;
        });

        if (result == ToastReplyResult.Sent)
        {
            App.Log($"Pressed '{pressed}' on the call '{title}'");
            return (true, opened);
        }
        App.Log($"Couldn't find [{string.Join(", ", labels)}] on '{title}'; the card's buttons were [{string.Join(" | ", seen)}]");
        return (false, opened);
    }

    /// <summary>
    /// Runs UI Automation on a single-threaded apartment. Calls from a thread-pool thread are
    /// refused by some Windows surfaces (Notification Center among them), which made them fail quietly.
    /// </summary>
    private static T OnStaThread<T>(Func<T> work)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return work();

        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { failure = ex; }
        })
        { IsBackground = true, Name = "Notification automation" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("Notification automation failed", failure);
        return result;
    }

    internal static void CloseNotificationCenter()
    {
        try
        {
            if (FindNotificationCenter() != null) OpenNotificationCenter();
        }
        catch (Exception ex) when (IsTransient(ex))
        {
        }
    }

    // ------------------------------------------------------------- notification center

    private static (ToastReplyResult Result, bool OpenedCenter) InCenter(string appName, string title,
        Func<List<AutomationElement>, ToastReplyResult> act)
    {
        var center = FindNotificationCenter();
        bool openedHere = center == null;
        if (openedHere && !OpenNotificationCenter())
        {
            App.Log($"Reply to '{title}': Notification Center could not be opened");
            return (ToastReplyResult.Failed, false);
        }
        if (openedHere)
        {
            // The pane takes a moment to draw after the tray button is pressed.
            var opening = Stopwatch.StartNew();
            while (center == null && opening.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(100);
                center = FindNotificationCenter();
            }
            if (center == null) App.Log($"Notification Center did not open for '{title}'");
        }

        var outcome = ToastReplyResult.NotFound;
        bool expanded = false;
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 3500)
        {
            try
            {
                center = FindNotificationCenter();
                var card = center == null ? null : FindCard(center, appName, title);
                if (card != null)
                {
                    var elements = Descendants(card).ToList();
                    outcome = act(elements);
                    if (outcome == ToastReplyResult.Sent) break;
                    // The reply box and buttons are drawn only once the card is expanded.
                    if (!expanded)
                    {
                        expanded = Expand(elements);
                        Thread.Sleep(150);
                        continue;
                    }
                    if (wait.ElapsedMilliseconds > 2500) break;
                }
            }
            catch (Exception ex) when (IsTransient(ex))
            {
            }
            Thread.Sleep(90);
        }

        App.Log($"Reply to '{title}': {outcome}");
        if (outcome == ToastReplyResult.NotFound)
            App.Log($"No card for '{title}' in Notification Center (center {(center == null ? "missing" : "open")})");
        if (openedHere) CloseNotificationCenter();
        return (outcome, openedHere);
    }

    private static AutomationElement? FindCard(AutomationElement center, string appName, string title)
    {
        // A card is named "<title>. <message>. Received at <time>"; its title is also its own text
        // element. The message text can be elided to "...", so the title is what identifies it.
        var cards = Descendants(center.GetUpdatedCache(Request())).Where(element =>
            element.Cached.ClassName == "ListViewItem" &&
            ((element.Cached.Name ?? "").Contains(title, StringComparison.CurrentCultureIgnoreCase) ||
             Descendants(element).Any(child => child.Cached.AutomationId == "Title" &&
                (child.Cached.Name ?? "").Trim().Equals(title.Trim(), StringComparison.CurrentCultureIgnoreCase)))).ToList();
        if (cards.Count <= 1) return cards.FirstOrDefault();

        // Several cards match: prefer the one grouped under this app's header.
        return cards.FirstOrDefault(card =>
            TreeWalker.RawViewWalker.GetParent(card) is { } group &&
            (group.Current.Name ?? "").Trim().EndsWith(appName, StringComparison.OrdinalIgnoreCase)) ?? cards[^1];
    }

    private static bool Expand(List<AutomationElement> elements)
    {
        var button = elements.FirstOrDefault(e => e.Cached.AutomationId == "ExpandButton");
        return Invoke(button);
    }

    private static AutomationElement? FindNotificationCenter()
    {
        // The pane is reachable from keyboard focus: once it opens, focus moves into it. Walking up
        // from the focused element finds the grid; a plain search from the desktop does not.
        var node = AutomationElement.FocusedElement;
        var walker = TreeWalker.RawViewWalker;
        for (int i = 0; node != null && i < 16; i++, node = walker.GetParent(node))
        {
            if (node.Current.AutomationId == "NotificationCenterGrid") return node;
            if (node.Current.ClassName == "Windows.UI.Core.CoreWindow" && node.Current.Name == "Notification Center")
            {
                return node.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "NotificationCenterGrid"));
            }
        }
        return null;
    }

    private static readonly Regex ClockText = new(@"\d{1,2}[:.]\d{2}", RegexOptions.CultureInvariant);

    /// <summary>Opens Notification Center by clicking the clock.</summary>
    private static bool OpenNotificationCenter()
    {
        // The taskbar's button classes move with its layout (the clock has been OmniButtonRight, then
        // OmniButtonLeft), so the clock is found by its time text rather than by class.
        var tray = AutomationElement.RootElement.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
        var icons = tray?.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"));
        var clock = icons?.Cast<AutomationElement>().FirstOrDefault(b =>
            (b.Current.ClassName ?? "").StartsWith("SystemTray.OmniButton", StringComparison.Ordinal) &&
            ClockText.IsMatch(b.Current.Name ?? ""));
        if (clock == null)
        {
            App.Log("Notification Center: the clock button was not found on the taskbar");
            return false;
        }
        if (Invoke(clock)) return true;
        App.Log("Notification Center: the clock button could not be pressed");
        return false;
    }

    // ------------------------------------------------------------------- the pop-up

    private static AutomationElement? FindPopup(string title)
    {
        var walker = TreeWalker.ControlViewWalker;
        for (var top = walker.GetFirstChild(AutomationElement.RootElement); top != null; top = walker.GetNextSibling(top))
        {
            string name = top.Current.Name ?? "";
            if (!name.Contains("notification", StringComparison.OrdinalIgnoreCase)) continue;
            var cached = top.GetUpdatedCache(Request());
            if (Descendants(cached).Any(e => (e.Cached.Name ?? "").Contains(title, StringComparison.CurrentCultureIgnoreCase)))
                return cached;
        }
        return null;
    }

    // ---------------------------------------------------------------------- elements

    private static IEnumerable<AutomationElement> ActionButtons(IEnumerable<AutomationElement> elements) =>
        elements.Where(e => e.Cached.ControlType == ControlType.Button &&
            (e.Cached.AutomationId ?? "").Contains("Verb", StringComparison.OrdinalIgnoreCase));

    private static bool PressByLabel(List<AutomationElement> elements, string label)
    {
        var buttons = elements.Where(e => e.Cached.ControlType == ControlType.Button || e.Cached.AutomationId == "VerbButton").ToList();
        var match = buttons.FirstOrDefault(b => string.Equals((b.Cached.Name ?? "").Trim(), label, StringComparison.CurrentCultureIgnoreCase))
                    ?? buttons.FirstOrDefault(b => (b.Cached.Name ?? "").Trim().StartsWith(label, StringComparison.CurrentCultureIgnoreCase));
        if (match == null) return false;
        // A button can be listed but not yet enabled; the caller tries again on the next pass.
        return Invoke(match);
    }

    private static ToastReplyResult SendReply(List<AutomationElement> elements, string text)
    {
        int editAt = elements.FindIndex(e => e.Cached.ControlType == ControlType.Edit);
        if (editAt < 0) return ToastReplyResult.NoReplyBox;

        var edit = elements[editAt];
        bool typed = false;
        try
        {
            if (edit.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
            {
                ((ValuePattern)value).SetValue(text);
                typed = true;
            }
            else App.Log("Reply box has no value pattern; typing the reply instead");
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            App.Log($"Setting the reply text failed ({ex.GetType().Name}); typing the reply instead");
        }

        if (!typed)
        {
            // Focus the box and type the text, as the person would.
            try
            {
                edit.SetFocus();
                Thread.Sleep(150);
                // Only type when the keyboard focus is really inside the Notification Center.
                if (!FocusIsInCenter())
                {
                    App.Log("Keyboard focus is not in Notification Center; not typing the reply");
                    return ToastReplyResult.Failed;
                }
                TypeText(text);
                typed = true;
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                App.Log($"Couldn't focus or type into the reply box: {ex.Message}");
                return ToastReplyResult.Failed;
            }
        }

        // Send: the button named Reply/Send, else the first button after the box; Enter as the last resort.
        var buttons = elements.Select((e, i) => (e, i)).Where(x => x.e.Cached.ControlType == ControlType.Button).ToList();
        var send = buttons.FirstOrDefault(x => SendLabel.IsMatch(x.e.Cached.Name ?? "")).e
                   ?? buttons.FirstOrDefault(x => x.i > editAt).e;
        if (Invoke(send))
        {
            App.Log("Reply sent with the send button");
            return ToastReplyResult.Sent;
        }

        try
        {
            edit.SetFocus();
            Thread.Sleep(100);
            PressKey(0x0D); // Enter
            App.Log("Reply sent with Enter");
            return ToastReplyResult.Sent;
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            App.Log($"Couldn't send the reply: {ex.Message}");
            return ToastReplyResult.Failed;
        }
    }

    // ---------------------------------------------------------------- keyboard

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public uint Type;
        public ushort Vk, Scan;
        public uint Flags, Time;
        public IntPtr Extra;
        private readonly long pad; // the union is as large as MOUSEINPUT
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, KeyInput[] inputs, int size);

    private const uint InputKeyboard = 1, KeyUp = 0x0002, Unicode = 0x0004;

    /// <summary>Types each UTF-16 unit, so emoji and accents arrive as typed.</summary>
    private static void TypeText(string text)
    {
        foreach (char c in text)
        {
            var inputs = new[]
            {
                new KeyInput { Type = InputKeyboard, Scan = c, Flags = Unicode },
                new KeyInput { Type = InputKeyboard, Scan = c, Flags = Unicode | KeyUp },
            };
            if (SendInput(2, inputs, Marshal.SizeOf<KeyInput>()) != 2)
                throw new InvalidOperationException("Windows did not accept the typed text");
        }
    }

    private static bool FocusIsInCenter()
    {
        var node = AutomationElement.FocusedElement;
        var walker = TreeWalker.RawViewWalker;
        for (int i = 0; node != null && i < 16; i++, node = walker.GetParent(node))
            if (node.Current.AutomationId == "NotificationCenterGrid") return true;
        return false;
    }

    private static void PressKey(ushort vk)
    {
        var inputs = new[]
        {
            new KeyInput { Type = InputKeyboard, Vk = vk },
            new KeyInput { Type = InputKeyboard, Vk = vk, Flags = KeyUp },
        };
        if (SendInput(2, inputs, Marshal.SizeOf<KeyInput>()) != 2)
            throw new InvalidOperationException("Windows did not accept the key press");
    }

    private static bool Invoke(AutomationElement? element)
    {
        if (element == null) return false;
        try
        {
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
            {
                ((InvokePattern)invoke).Invoke();
                return true;
            }
            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
            {
                ((TogglePattern)toggle).Toggle();
                return true;
            }
        }
        catch (Exception ex) when (IsTransient(ex))
        {
        }
        return false;
    }

    private static CacheRequest Request()
    {
        var request = new CacheRequest
        {
            TreeScope = TreeScope.Element | TreeScope.Descendants,
            TreeFilter = Automation.RawViewCondition
        };
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.AutomationIdProperty);
        request.Add(AutomationElement.ClassNameProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        return request;
    }

    private static IEnumerable<AutomationElement> Descendants(AutomationElement scope)
    {
        foreach (AutomationElement child in scope.CachedChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException
            or TimeoutException or IndexOutOfRangeException or ElementNotEnabledException;
}
