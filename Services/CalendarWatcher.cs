using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.ApplicationModel.Appointments;

namespace WindowsLive.Services;

/// <summary>An event that is starting soon, ready for the notch to show.</summary>
public sealed record UpcomingEvent(string Key, string Title, DateTime Start, DateTime End, int Attendees, string? JoinUri);

/// <summary>Calendar sources the notch reads, kept in ~/.windowslive/calendar.json.</summary>
public sealed class CalendarConfig
{
    /// <summary>Secret iCal addresses, such as Google Calendar's "Secret address in iCal format" or an Outlook published calendar.</summary>
    public List<string> IcsFeeds { get; set; } = [];
    public List<LocalCalendarEvent> Events { get; set; } = [];
    public int MinutesBefore { get; set; } = 15;

    public static string FilePath => Path.Combine(Models.SharedSettingsStore.SettingsDirectory, "calendar.json");
}

public sealed class LocalCalendarEvent
{
    public string Title { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string? JoinUrl { get; set; }
    public int Attendees { get; set; }
}

internal sealed record CalendarItem(string Key, string Title, DateTime Start, DateTime End, int Attendees, string? JoinUri);

/// <summary>
/// Shows the next calendar event shortly before it starts. Events come from the calendars Windows
/// syncs (accounts added in Windows settings), from iCal feeds such as Google or Outlook, from events
/// added to calendar.json, and from reminder notifications that calendar apps post.
/// </summary>
public sealed class CalendarWatcher : IDisposable
{
    private static readonly Regex MeetingLink = new(
        @"https://(?:meet\.google\.com|teams\.microsoft\.com|teams\.live\.com|[\w.-]*zoom\.us|[\w.-]*webex\.com|whereby\.com|meet\.jit\.si)/[^\s""<>\\]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private List<CalendarItem> _windowsEvents = [];
    private List<CalendarItem> _feedEvents = [];
    private readonly List<CalendarItem> _reminders = [];
    private DateTime _nextStoreRead;
    private DateTime _nextFeedRead;
    private DateTime _configStamp;
    private CalendarConfig _config = new();

    private static readonly Regex TimeRange = new(
        @"(\d{1,2}[:.]\d{2}\s*(?:[AaPp]\.?[Mm]\.?)?)\s*(?:-|–|—|→|to)\s*(\d{1,2}[:.]\d{2}\s*(?:[AaPp]\.?[Mm]\.?)?)",
        RegexOptions.CultureInvariant);

    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private volatile bool _stopped;
    private UpcomingEvent? _current;

    /// <summary>Raised on the polling thread when the event to show changes.</summary>
    public event Action? Changed;
    public UpcomingEvent? Current => Volatile.Read(ref _current);

    public CalendarWatcher()
    {
        // Calendar store and feed reads can take seconds, so they never run on the UI thread.
        _thread = new Thread(Run) { IsBackground = true, Name = "Calendar sync" };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    public void Start() => _thread.Start();
    public void PollSoon() => _wake.Set();
    public void Dispose() { _stopped = true; _wake.Set(); }

    /// <summary>Picks up the time range from an Outlook or Calendar reminder notification.</summary>
    public void CaptureReminder(string source, string title, string message)
    {
        if (!source.Contains("Outlook", StringComparison.OrdinalIgnoreCase) &&
            !source.Contains("Calendar", StringComparison.OrdinalIgnoreCase)) return;

        var match = TimeRange.Match($"{title}\n{message}");
        if (!match.Success) return;
        if (!DateTime.TryParse(match.Groups[1].Value.Replace('.', ':'), out var start) ||
            !DateTime.TryParse(match.Groups[2].Value.Replace('.', ':'), out var end)) return;
        if (end <= start) end = end.AddDays(1);
        AddReminder(title, start, end);
    }

    private void Run()
    {
        while (!_stopped)
        {
            try { Poll(); }
            catch (Exception ex) { App.Log($"Calendar poll failed: {ex.Message}"); }
            _wake.WaitOne(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>A reminder toast from a calendar app, such as Outlook, for an event starting soon.</summary>
    public void AddReminder(string title, DateTime start, DateTime end)
    {
        lock (_reminders)
        {
            _reminders.RemoveAll(r => r.End < DateTime.Now || r.Title == title);
            _reminders.Add(new CalendarItem("reminder:" + title + start.Ticks, title, start, end, 0, null));
        }
        PollSoon();
    }

    private void Poll()
    {
        var now = DateTime.Now;
        LoadConfig();

        if (now >= _nextStoreRead)
        {
            _nextStoreRead = now.AddMinutes(1);
            _windowsEvents = ReadWindowsCalendars(now) ?? _windowsEvents;
        }

        if (now >= _nextFeedRead && _config.IcsFeeds.Count > 0)
        {
            _nextFeedRead = now.AddMinutes(5);
            _feedEvents = ReadFeeds(now);
        }

        var local = _config.Events.Select((e, i) => new CalendarItem($"local:{i}:{e.Start.Ticks}", e.Title,
            e.Start, e.End > e.Start ? e.End : e.Start.AddMinutes(30), e.Attendees, e.JoinUrl));
        List<CalendarItem> reminders;
        lock (_reminders) reminders = [.. _reminders];

        int lead = Math.Clamp(_config.MinutesBefore, 1, 120);
        var next = _windowsEvents.Concat(_feedEvents).Concat(local).Concat(reminders)
            .Where(e => e.Start - now <= TimeSpan.FromMinutes(lead) && now < e.Start.AddMinutes(10) && now < e.End)
            .OrderBy(e => Math.Abs((e.Start - now).TotalSeconds)).FirstOrDefault();

        var upcoming = next == null ? null
            : new UpcomingEvent(next.Key, next.Title, next.Start, next.End, next.Attendees, next.JoinUri);
        if (Equals(upcoming, Current)) return;
        Volatile.Write(ref _current, upcoming);
        Changed?.Invoke();
    }

    private void LoadConfig()
    {
        try
        {
            string path = CalendarConfig.FilePath;
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(new CalendarConfig(), new JsonSerializerOptions { WriteIndented = true }));
            }

            var stamp = File.GetLastWriteTimeUtc(path);
            if (stamp == _configStamp) return;
            _configStamp = stamp;
            _config = JsonSerializer.Deserialize<CalendarConfig>(File.ReadAllText(path)) ?? new CalendarConfig();
            _nextFeedRead = DateTime.MinValue;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            App.Log($"Calendar settings could not be read: {ex.Message}");
        }
    }

    private static List<CalendarItem>? ReadWindowsCalendars(DateTime now)
    {
        try
        {
            var store = AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly).AsTask().Result;
            var options = new FindAppointmentsOptions { MaxCount = 50 };
            foreach (var property in new[] { AppointmentProperties.Subject, AppointmentProperties.StartTime,
                         AppointmentProperties.Duration, AppointmentProperties.AllDay, AppointmentProperties.Invitees,
                         AppointmentProperties.OnlineMeetingLink, AppointmentProperties.Location, AppointmentProperties.Details })
            {
                options.FetchProperties.Add(property);
            }

            var appointments = store.FindAppointmentsAsync(now.AddHours(-2), TimeSpan.FromHours(26), options).AsTask().Result;
            return appointments.Where(a => !a.AllDay).Select(a =>
            {
                var start = a.StartTime.LocalDateTime;
                string? link = string.IsNullOrWhiteSpace(a.OnlineMeetingLink) ? FindLink(a.Location + " " + a.Details) : a.OnlineMeetingLink;
                return new CalendarItem("windows:" + a.LocalId + start.Ticks, Clean(a.Subject), start, start + a.Duration,
                    a.Invitees.Count, link);
            }).ToList();
        }
        catch (Exception ex)
        {
            App.Log($"Windows calendars unavailable: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private List<CalendarItem> ReadFeeds(DateTime now)
    {
        var items = new List<CalendarItem>();
        foreach (var url in _config.IcsFeeds.Where(u => !string.IsNullOrWhiteSpace(u)))
        {
            try
            {
                string feed = url.Trim();
                if (feed.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) feed = "https://" + feed[9..];
                string text = Http.GetStringAsync(feed).Result;
                items.AddRange(IcsParser.Parse(text, now.AddHours(-2), now.AddHours(26)));
            }
            catch (Exception ex)
            {
                App.Log($"Calendar feed could not be read: {ex.GetBaseException().Message}");
            }
        }
        return items;
    }

    internal static string? FindLink(string? text) =>
        text == null ? null : MeetingLink.Match(text) is { Success: true } match ? match.Value : null;

    internal static string Clean(string? title) => string.IsNullOrWhiteSpace(title) ? "Event" : title.Trim();
}

/// <summary>A small iCalendar reader: single and recurring events, time zones and attendee counts.</summary>
internal static class IcsParser
{
    internal static IEnumerable<CalendarItem> Parse(string text, DateTime from, DateTime to)
    {
        var lines = Unfold(text);
        Dictionary<string, List<(string Params, string Value)>>? current = null;
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { current = new(StringComparer.OrdinalIgnoreCase); continue; }
            if (line == "END:VEVENT")
            {
                if (current != null)
                {
                    foreach (var item in Expand(current, from, to)) yield return item;
                }
                current = null;
                continue;
            }
            if (current == null) continue;

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string head = line[..colon];
            int semi = head.IndexOf(';');
            string name = semi < 0 ? head : head[..semi];
            string parameters = semi < 0 ? "" : head[(semi + 1)..];
            if (!current.TryGetValue(name, out var values)) current[name] = values = [];
            values.Add((parameters, line[(colon + 1)..]));
        }
    }

    private static IEnumerable<CalendarItem> Expand(Dictionary<string, List<(string Params, string Value)>> e, DateTime from, DateTime to)
    {
        if (!e.TryGetValue("DTSTART", out var startValues)) yield break;
        if (e.TryGetValue("STATUS", out var status) && status[0].Value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) yield break;
        var (startParams, startText) = startValues[0];
        if (startParams.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase) && !startText.Contains('T')) yield break; // all day
        if (ParseDate(startText, startParams) is not { } start) yield break;

        TimeSpan duration = TimeSpan.FromMinutes(30);
        if (e.TryGetValue("DTEND", out var endValues) && ParseDate(endValues[0].Value, endValues[0].Params) is { } end && end > start)
            duration = end - start;
        else if (e.TryGetValue("DURATION", out var durationValues))
            duration = ParseDuration(durationValues[0].Value) ?? duration;

        string title = CalendarWatcher.Clean(Unescape(Value(e, "SUMMARY")));
        int attendees = e.TryGetValue("ATTENDEE", out var people) ? people.Count : 0;
        string? link = CalendarWatcher.FindLink(Unescape(Value(e, "URL") + " " + Value(e, "LOCATION") + " " +
            Value(e, "DESCRIPTION") + " " + Value(e, "X-GOOGLE-CONFERENCE")));
        string uid = Value(e, "UID");

        var excluded = new HashSet<DateTime>();
        if (e.TryGetValue("EXDATE", out var exdates))
        {
            foreach (var (p, v) in exdates)
            {
                foreach (var part in v.Split(','))
                {
                    if (ParseDate(part, p) is { } date) excluded.Add(date);
                }
            }
        }

        foreach (var occurrence in Occurrences(start, Value(e, "RRULE"), from - duration, to))
        {
            if (excluded.Contains(occurrence)) continue;
            yield return new CalendarItem($"ics:{uid}:{occurrence.Ticks}", title, occurrence, occurrence + duration, attendees, link);
        }
    }

    private static IEnumerable<DateTime> Occurrences(DateTime start, string rule, DateTime from, DateTime to)
    {
        if (string.IsNullOrEmpty(rule))
        {
            if (start >= from && start <= to) yield return start;
            yield break;
        }

        var parts = rule.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1], StringComparer.OrdinalIgnoreCase);
        string freq = parts.GetValueOrDefault("FREQ", "");
        int interval = int.TryParse(parts.GetValueOrDefault("INTERVAL"), out int i) && i > 0 ? i : 1;
        int count = int.TryParse(parts.GetValueOrDefault("COUNT"), out int c) ? c : int.MaxValue;
        DateTime until = parts.TryGetValue("UNTIL", out var u) && ParseDate(u, "") is { } untilDate ? untilDate : DateTime.MaxValue;
        var days = parts.TryGetValue("BYDAY", out var byDay)
            ? byDay.Split(',').Select(d => d.Length >= 2 ? d[^2..] : d).Select(DayOf).Where(d => d != null).Select(d => d!.Value).ToHashSet()
            : [];

        int produced = 0;
        if (freq == "WEEKLY" && days.Count > 0)
        {
            var weekStart = start.Date.AddDays(-(int)start.DayOfWeek);
            for (int week = 0; week < 3000; week++)
            {
                var weekBase = weekStart.AddDays(7 * week * interval);
                if (weekBase > to) yield break;
                for (int d = 0; d < 7; d++)
                {
                    var day = weekBase.AddDays(d);
                    if (!days.Contains(day.DayOfWeek)) continue;
                    var occurrence = day + start.TimeOfDay;
                    if (occurrence < start) continue;
                    if (occurrence > until || produced++ >= count) yield break;
                    if (occurrence >= from && occurrence <= to) yield return occurrence;
                }
            }
            yield break;
        }

        var next = start;
        for (int n = 0; n < 40000 && next <= to; n++)
        {
            if (next > until || produced++ >= count) yield break;
            if (next >= from) yield return next;
            next = freq switch
            {
                "DAILY" => next.AddDays(interval),
                "WEEKLY" => next.AddDays(7 * interval),
                "MONTHLY" => start.AddMonths(interval * (n + 1)),
                "YEARLY" => start.AddYears(interval * (n + 1)),
                _ => DateTime.MaxValue
            };
            if (next == DateTime.MaxValue) yield break;
        }
    }

    private static DayOfWeek? DayOf(string code) => code.ToUpperInvariant() switch
    {
        "SU" => DayOfWeek.Sunday, "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday,
        "TH" => DayOfWeek.Thursday, "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, _ => null
    };

    /// <summary>Returns local time for UTC (Z), TZID and floating date-times.</summary>
    private static DateTime? ParseDate(string text, string parameters)
    {
        text = text.Trim();
        string[] formats = ["yyyyMMdd'T'HHmmss'Z'", "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm", "yyyyMMdd"];
        if (!DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)) return null;
        if (text.EndsWith('Z')) return DateTime.SpecifyKind(value, DateTimeKind.Utc).ToLocalTime();

        var tzid = Regex.Match(parameters, @"TZID=""?([^;""]+)""?", RegexOptions.IgnoreCase);
        if (tzid.Success)
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(tzid.Groups[1].Value);
                return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(value, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            {
            }
        }
        return value;
    }

    private static TimeSpan? ParseDuration(string text)
    {
        var match = Regex.Match(text, @"P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?");
        if (!match.Success) return null;
        int Get(int g) => match.Groups[g].Success ? int.Parse(match.Groups[g].Value) : 0;
        return new TimeSpan(Get(1) * 7 + Get(2), Get(3), Get(4), Get(5));
    }

    private static string Value(Dictionary<string, List<(string Params, string Value)>> e, string name) =>
        e.TryGetValue(name, out var values) ? values[0].Value : "";

    private static string Unescape(string text) =>
        text.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    private static List<string> Unfold(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if ((raw.StartsWith(' ') || raw.StartsWith('\t')) && lines.Count > 0) lines[^1] += raw[1..];
            else if (raw.Length > 0) lines.Add(raw);
        }
        return lines;
    }
}
