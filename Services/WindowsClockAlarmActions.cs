using System.Diagnostics;
using System.Windows.Automation;

namespace WindowsLive.Services;

internal static class WindowsClockAlarmActions
{
    internal static (bool Invoked, bool OpenedCenter) TryControl(string appName, string title, DateTime receivedAt, bool snooze)
    {
        var center = FindNotificationCenter();
        bool openedHere = center == null;
        bool expanded = false;
        if (openedHere && !ToggleNotificationCenter()) return (false, false);

        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 2500)
        {
            center = FindNotificationCenter();
            var card = center == null ? null : FindAlarmCard(center, appName, title, receivedAt);
            if (card != null)
            {
                var controls = Descendants(card).ToArray();
                var actions = controls.Where(element => element.Cached.AutomationId == "VerbButton").ToArray();
                var button = actions.FirstOrDefault(element => Matches(element.Cached.Name, snooze ? "Snooze" : "Dismiss"));
                if (button == null && actions.Length == 2 &&
                    controls.Any(element => element.Cached.AutomationId == "Picker"))
                {
                    // Clock's localized alarm presents Snooze before Dismiss.
                    button = actions[snooze ? 0 : 1];
                }
                if (Invoke(button)) return (true, openedHere);

                if (!expanded) expanded = ExpandAlarmCard(card);
            }

            Thread.Sleep(80);
        }

        return (false, openedHere);
    }

    internal static void CloseNotificationCenter()
    {
        if (FindNotificationCenter() != null) ToggleNotificationCenter();
    }

    private static AutomationElement? FindNotificationCenter()
    {
        var node = AutomationElement.FocusedElement;
        var walker = TreeWalker.RawViewWalker;
        for (int i = 0; node != null && i < 16; i++, node = walker.GetParent(node))
        {
            if (node.Current.AutomationId == "NotificationCenterGrid") return node;

            // Some focus targets, such as the calendar, are outside the list.
            if (node.Current.ClassName == "Windows.UI.Core.CoreWindow")
            {
                return FindById(node, "NotificationCenterGrid");
            }
        }

        return null;
    }

    private static AutomationElement? FindAlarmCard(AutomationElement center, string appName, string title, DateTime receivedAt)
    {
        var request = new CacheRequest
        {
            TreeScope = TreeScope.Element | TreeScope.Descendants,
            TreeFilter = Automation.RawViewCondition
        };
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.AutomationIdProperty);
        request.Add(AutomationElement.ClassNameProperty);

        var matches = new List<AutomationElement>();
        var cards = Descendants(center.GetUpdatedCache(request)).Where(element =>
            element.Cached.ClassName == "ListViewItem" &&
            Descendants(element).Any(child => child.Cached.AutomationId == "Content" && MatchesAlarmContent(child.Cached.Name, title)));
        foreach (var card in cards)
        {
            var group = TreeWalker.RawViewWalker.GetParent(card);
            if (group?.Current.ClassName == "ListViewHeaderItem" &&
                group.Current.Name.Trim().EndsWith(appName, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(card);
            }
        }

        if (matches.Count == 1) return matches[0];

        var atTime = matches.Where(card =>
            TimeOnly.TryParse(Descendants(card).FirstOrDefault(element => element.Cached.AutomationId == "TimeStamp")?.Cached.Name, out var time) &&
            time.Hour == receivedAt.Hour && time.Minute == receivedAt.Minute).Take(2).ToArray();
        return atTime.Length == 1 ? atTime[0] : null;
    }

    private static bool ExpandAlarmCard(AutomationElement card)
    {
        var button = Descendants(card).FirstOrDefault(element => element.Cached.AutomationId == "ExpandButton");
        return button != null && Descendants(button).Any(element => element.Cached.AutomationId == "ExpandGlyph" &&
            element.Cached.Name == "\uE70D") && Invoke(button);
    }

    private static bool ToggleNotificationCenter()
    {
        var tray = AutomationElement.RootElement.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
        if (tray == null) return false;

        var button = tray.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.OmniButtonRight")));

        return Invoke(button);
    }

    private static bool Matches(string? actual, string expected) =>
        string.Equals(actual?.Trim(), expected, StringComparison.CurrentCultureIgnoreCase);

    private static bool MatchesAlarmContent(string? body, string title)
    {
        if (Matches(body, title)) return true;

        // The shell combines the alarm name and Clock's formatted time into a
        // single text element, even when the time is visually collapsed.
        int separator = body?.LastIndexOf('\n') ?? -1;
        return separator > 0 && Matches(body![..separator], title);
    }

    private static IEnumerable<AutomationElement> Descendants(AutomationElement scope)
    {
        foreach (AutomationElement child in scope.CachedChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static AutomationElement? FindById(AutomationElement root, string id) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));

    private static bool Invoke(AutomationElement? control)
    {
        if (control?.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) != true) return false;
        ((InvokePattern)pattern).Invoke();
        return true;
    }
}
