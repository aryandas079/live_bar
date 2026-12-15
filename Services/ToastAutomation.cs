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
    internal static (bool Pressed, bool OpenedCenter) Press(string appName, string title, string label)
    {
        try
        {
            if (FindPopup(title) is { } popup && PressByLabel(Descendants(popup).ToList(), label)) return (true, false);
        }
        catch (Exception ex) when (IsTransient(ex))
        {
        }

        var (result, opened) = InCenter(appName, title, elements => PressByLabel(elements, label) ? ToastReplyResult.Sent : ToastReplyResult.NotFound);
        return (result == ToastReplyResult.Sent, opened);
    }

    internal static void CloseNotificationCenter()
    {
        try
        {
            if (FindNotificationCenter() != null) ToggleNotificationCenter();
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
        if (openedHere && !ToggleNotificationCenter()) return (ToastReplyResult.Failed, false);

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
                    if (!expanded) expanded = Expand(elements);
                    else if (wait.ElapsedMilliseconds > 1800) break;
                }
            }
            catch (Exception ex) when (IsTransient(ex))
            {
            }
            Thread.Sleep(90);
        }

        if (openedHere) CloseNotificationCenter();
        return (outcome, openedHere);
    }

    private static AutomationElement? FindCard(AutomationElement center, string appName, string title)
    {
        var cards = Descendants(center.GetUpdatedCache(Request())).Where(element =>
            element.Cached.ClassName == "ListViewItem" &&
            Descendants(element).Any(child => child.Cached.AutomationId == "Content" &&
                (child.Cached.Name ?? "").Contains(title, StringComparison.CurrentCultureIgnoreCase))).ToList();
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
        var node = AutomationElement.FocusedElement;
        var walker = TreeWalker.RawViewWalker;
        for (int i = 0; node != null && i < 16; i++, node = walker.GetParent(node))
        {
            if (node.Current.AutomationId == "NotificationCenterGrid") return node;
            if (node.Current.ClassName == "Windows.UI.Core.CoreWindow")
            {
                return node.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "NotificationCenterGrid"));
            }
        }
        return null;
    }

    private static bool ToggleNotificationCenter()
    {
        var tray = AutomationElement.RootElement.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
        var button = tray?.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.OmniButtonRight")));
        return Invoke(button);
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
                    ?? buttons.FirstOrDefault(b => (b.Cached.Name ?? "").StartsWith(label, StringComparison.CurrentCultureIgnoreCase));
        return Invoke(match);
    }

    private static ToastReplyResult SendReply(List<AutomationElement> elements, string text)
    {
        int editAt = elements.FindIndex(e => e.Cached.ControlType == ControlType.Edit);
        if (editAt < 0) return ToastReplyResult.NoReplyBox;

        var edit = elements[editAt];
        try
        {
            if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) return ToastReplyResult.Failed;
            ((ValuePattern)value).SetValue(text);
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            return ToastReplyResult.Failed;
        }

        // The send button is the action named Reply/Send, or else the first button after the box.
        var buttons = elements.Select((e, i) => (e, i)).Where(x => x.e.Cached.ControlType == ControlType.Button).ToList();
        var send = buttons.FirstOrDefault(x => SendLabel.IsMatch(x.e.Cached.Name ?? "")).e
                   ?? buttons.FirstOrDefault(x => x.i > editAt).e;
        return Invoke(send) ? ToastReplyResult.Sent : ToastReplyResult.Failed;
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
