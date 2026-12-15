using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace WindowsLive.Services;

/// <summary>
/// Shows file copies and moves from the Windows copy dialog. Windows has no public progress API for
/// Explorer copies, so this reads the dialog itself (the "OperationStatusWindow" that Explorer and the
/// shell open for a copy) through UI Automation. It sees only copies that open that dialog. Copies that
/// finish quickly, and copies made by programs that do not use the shell, are not shown.
/// </summary>
public sealed class FileCopyWatcher : IDisposable
{
    private const string DialogClass = "OperationStatusWindow";
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(700);

    private static readonly Regex PercentPattern = new(@"(\d{1,3})%", RegexOptions.Compiled);
    private static readonly Regex GroupPattern = new(
        @"^(Copying|Moving) ([\d,]+) items? from (.+?) to (.+?) - \d{1,3}% complete$", RegexOptions.Compiled);
    private static readonly Regex SpeedPattern = new(@"Speed:\s*(.+)$", RegexOptions.Compiled);
    private static readonly Regex RemainingPattern = new(@"^([\d,]+)", RegexOptions.Compiled);

    private readonly object _gate = new();
    private System.Threading.Timer? _timer;
    private bool _busy;
    private IReadOnlyList<BackgroundTransfer> _current = [];

    public event Action? Changed;

    public IReadOnlyList<BackgroundTransfer> Current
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
            had = _current.Count > 0;
            _current = [];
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
            var list = ReadDialogs();
            bool changed;
            lock (_gate)
            {
                changed = !list.SequenceEqual(_current);
                _current = list;
            }
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log($"FileCopyWatcher: {ex.Message}");
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    private static List<BackgroundTransfer> ReadDialogs()
    {
        var result = new List<BackgroundTransfer>();
        var condition = new PropertyCondition(AutomationElement.ClassNameProperty, DialogClass);
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, condition);
        foreach (AutomationElement window in windows)
        {
            try
            {
                if (ReadWindow(window) is { } job) result.Add(job);
            }
            catch
            {
                // A dialog can close while it is being read. Skip it this time.
            }
        }
        return result;
    }

    private static BackgroundTransfer? ReadWindow(AutomationElement window)
    {
        var elements = window.FindAll(TreeScope.Descendants, Condition.TrueCondition)
            .Cast<AutomationElement>()
            .Select(e => (Type: e.Current.ControlType.ProgrammaticName, Name: e.Current.Name ?? string.Empty))
            .ToList();

        // The group reads "Copying 1 item from Temp to Temp - 25% complete".
        var group = elements.Select(e => GroupPattern.Match(e.Name)).FirstOrDefault(m => m.Success);
        if (group == null) return null;

        string verb = group.Groups[1].Value;
        int count = int.Parse(group.Groups[2].Value.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
        string from = group.Groups[3].Value;
        string to = group.Groups[4].Value;

        string? fileName = ValueAfter(elements, "Name:");
        string? timeLeft = ValueAfter(elements, "Time remaining:");
        string? itemsLeftText = ValueAfter(elements, "Items remaining:");
        int? itemsLeft = RemainingPattern.Match(itemsLeftText ?? string.Empty) is { Success: true } rem
            && int.TryParse(rem.Groups[1].Value.Replace(",", ""), out int n) ? n : null;

        string? speed = null;
        var progressPane = elements.FirstOrDefault(e => e.Name.StartsWith("Operation progress:", StringComparison.Ordinal));
        if (progressPane.Name != null && SpeedPattern.Match(progressPane.Name) is { Success: true } speedMatch)
        {
            speed = speedMatch.Groups[1].Value.Replace(" per second", "/s").Trim();
        }

        double? fraction = null;
        var percent = PercentPattern.Match(window.Current.Name ?? string.Empty);
        if (!percent.Success) percent = PercentPattern.Match(group.Value);
        if (percent.Success) fraction = Math.Clamp(int.Parse(percent.Groups[1].Value) / 100.0, 0, 1);

        // Only what matters while it runs: files left, percent, speed and time left.
        int left = itemsLeft ?? count;
        string name = left == 1 ? "1 file" : $"{left:N0} files";
        string key = "copy:" + string.Join(".", window.GetRuntimeId());
        string shortTime = timeLeft == null ? "" : ShortTime(timeLeft);
        return new BackgroundTransfer(
            Key: key,
            Direction: TransferDirection.Copy,
            Name: name,
            Source: verb == "Moving" ? "Moving" : "Copying",
            Bytes: 0,
            Total: 0,
            BytesPerSecond: 0,
            IsDone: false,
            IsPaused: false,
            IsNetworkOnly: false,
            FilePath: null,
            KnownProgress: fraction,
            Detail: null,
            Speed: speed,
            TimeLeft: shortTime.Length == 0 ? null : shortTime);
    }

    /// <summary>"About 10 minutes" becomes "10 min left"; seconds and hours are converted the same way.</summary>
    private static string ShortTime(string text)
    {
        if (text.StartsWith("Calculating", StringComparison.OrdinalIgnoreCase)) return "calculating";
        int hours = Regex.Match(text, @"(\d+)\s*hour") is { Success: true } h ? int.Parse(h.Groups[1].Value) : 0;
        int minutes = Regex.Match(text, @"(\d+)\s*minute") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;
        int total = hours * 60 + minutes;
        if (total > 0) return $"{total} min";
        if (Regex.Match(text, @"(\d+)\s*second") is { Success: true } s) return $"{int.Parse(s.Groups[1].Value)} s";
        return "under a minute";
    }

    /// <summary>The text of the element just after the label, in the dialog's reading order.</summary>
    private static string? ValueAfter(List<(string Type, string Name)> elements, string label)
    {
        for (int i = 0; i < elements.Count - 1; i++)
        {
            if (elements[i].Name == label && !string.IsNullOrWhiteSpace(elements[i + 1].Name))
                return elements[i + 1].Name;
        }
        return null;
    }
}
