using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace WindowsLive.Services;

public record LyricLine(TimeSpan Time, string Text);

public class ParsedLyrics
{
    public string Artist { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public List<LyricLine> Lines { get; set; } = new();
    public bool IsSynced { get; set; } = false;

    public (string Prev, string Current, string Next, string NextPlusOne, int Index) GetLinesAt(TimeSpan position)
    {
        if (Lines.Count == 0)
        {
            return (string.Empty, !string.IsNullOrWhiteSpace(Title) ? $"♪ {Title} ♪" : "♪ Music ♪", string.Empty, string.Empty, -1);
        }

        // Before first line
        if (position < Lines[0].Time)
        {
            string firstLine = string.IsNullOrWhiteSpace(Lines[0].Text) ? (Lines.Count > 1 ? Lines[1].Text : string.Empty) : Lines[0].Text;
            string secondLine = Lines.Count > 1 ? Lines[1].Text : string.Empty;
            return (string.Empty, !string.IsNullOrWhiteSpace(Title) ? $"♪ {Title} ♪" : "♪ Music ♪", firstLine, secondLine, -1);
        }

        // Find active line
        int activeIdx = 0;
        for (int i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].Time <= position)
            {
                activeIdx = i;
            }
            else
            {
                break;
            }
        }

        string curr = Lines[activeIdx].Text;
        if (string.IsNullOrWhiteSpace(curr))
        {
            curr = "♪ Instrumental ♪";
        }

        string prev = string.Empty;
        for (int i = activeIdx - 1; i >= 0; i--)
        {
            if (!string.IsNullOrWhiteSpace(Lines[i].Text))
            {
                prev = Lines[i].Text;
                break;
            }
        }

        string next = string.Empty;
        int nextIdx = -1;
        for (int i = activeIdx + 1; i < Lines.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(Lines[i].Text))
            {
                next = Lines[i].Text;
                nextIdx = i;
                break;
            }
        }

        string nextPlusOne = string.Empty;
        if (nextIdx >= 0)
        {
            for (int i = nextIdx + 1; i < Lines.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(Lines[i].Text))
                {
                    nextPlusOne = Lines[i].Text;
                    break;
                }
            }
        }

        return (prev, curr, next, nextPlusOne, activeIdx);
    }
}

public class LyricsService
{
    public event Action<ParsedLyrics>? LyricsLoaded;
    public event Action<string, string, string, string, int, int>? ActiveLineChanged;
    public event Action<bool>? LyricsAvailabilityChanged;

    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    private readonly ConcurrentDictionary<string, ParsedLyrics?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _syncTimer;
    private readonly Dispatcher _dispatcher;

    private ParsedLyrics? _currentLyrics;
    private string _currentTrackKey = string.Empty;
    private int _lastActiveIndex = -2;
    private string _lastCurrentLine = string.Empty;
    private CancellationTokenSource? _cts;

    private Func<TimeSpan>? _positionProvider;
    private Func<bool>? _isPlayingProvider;


    private double _leadTimeMs = 680.0; // Calibrated 680ms lead time compensates for WASAPI output buffer & Bluetooth latency
    public double LeadTimeMs
    {
        get => _leadTimeMs;
        set => _leadTimeMs = Math.Clamp(value, 0.0, 2500.0);
    }

    public void SetLeadTime(double ms)
    {
        LeadTimeMs = ms;
    }

    static LyricsService()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WindowsLiveDynamicIsland/1.0 (Windows NT 10.0; Win64; x64)");
    }

    public LyricsService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;

        _syncTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(20) // 50 updates/sec for smooth live tracking
        };
        _syncTimer.Tick += OnSyncTimerTick;
    }

    public ParsedLyrics? CurrentLyrics => _currentLyrics;
    public bool HasLyrics => _currentLyrics != null && _currentLyrics.Lines.Count > 0;

    public void SetPlaybackProviders(Func<TimeSpan> positionProvider, Func<bool> isPlayingProvider)
    {
        _positionProvider = positionProvider;
        _isPlayingProvider = isPlayingProvider;
    }

    public void StartTracking()
    {
        if (!_syncTimer.IsEnabled)
        {
            _syncTimer.Start();
        }
    }

    public void StopTracking()
    {
        _syncTimer.Stop();
    }

    public void LoadTrack(string artist, string title, TimeSpan duration, bool isPlaying, bool isBrowser = false, bool durationKnown = true, string albumTitle = "", bool strict = false)
    {
        // Lyrics are for audio only: a video's timing (its intro, its cut) does not match the song's lyric timings.
        if (isBrowser || string.IsNullOrWhiteSpace(title) || IsVideoTitle(title) || IsVideoTitle(artist) || IsVideoTitle(albumTitle))
        {
            _cts?.Cancel();
            _cts = null;
            _currentLyrics = null;
            _currentTrackKey = isBrowser ? $"[browser]{title}" : string.Empty;
            _lastActiveIndex = -2;
            _lastCurrentLine = string.Empty;
            _dispatcher.Invoke(() =>
            {
                LyricsAvailabilityChanged?.Invoke(false);
            });
            return;
        }

        string cleanTitle = CleanTrackTitle(title);
        string cleanArtist = CleanArtistName(artist);
        // Browser tracks (YouTube and the web players) need an exact match, so they never share a cache entry with apps.
        string key = (strict ? "strict|" : string.Empty) + $"{cleanArtist}|{cleanTitle}";

        if (string.Equals(_currentTrackKey, key, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentTrackKey = key;
        _lastActiveIndex = -2;
        _lastCurrentLine = string.Empty;

        // Check cache first (including negative cache where value is null)
        if (_cache.TryGetValue(key, out var cached))
        {
            if (cached != null && cached.Lines.Count > 0)
            {
                _currentLyrics = cached;
                LyricsLoaded?.Invoke(cached);
                LyricsAvailabilityChanged?.Invoke(true);
                UpdateCurrentLines();
            }
            else
            {
                _currentLyrics = null;
                LyricsAvailabilityChanged?.Invoke(false);
            }
            return;
        }

        // A new song starts with no lyrics: the previous song's lines must not stay on screen while this one loads.
        _cts?.Cancel();
        _currentLyrics = null;
        _dispatcher.Invoke(() => LyricsAvailabilityChanged?.Invoke(false));

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        Task.Run(async () =>
        {
            try
            {
                // A timeout or server error is retried a few times; only a real "no such song" is remembered.
                FetchOutcome outcome = new(null, true);
                int[] waitsMs = { 0, 2500, 7000 };
                for (int attempt = 0; attempt < waitsMs.Length; attempt++)
                {
                    if (waitsMs[attempt] > 0) await Task.Delay(waitsMs[attempt], token);
                    if (token.IsCancellationRequested) return;
                    outcome = await FetchLyricsFromLrclibAsync(cleanArtist, cleanTitle, duration, durationKnown, strict, token);
                    if (outcome.Lyrics != null || !outcome.NetworkFailed) break;
                }
                if (token.IsCancellationRequested) return;

                var lyrics = outcome.Lyrics;
                if (lyrics != null && lyrics.Lines.Count > 0)
                {
                    _cache[key] = lyrics;
                    _dispatcher.Invoke(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        _currentLyrics = lyrics;
                        LyricsLoaded?.Invoke(lyrics);
                        LyricsAvailabilityChanged?.Invoke(true);
                        UpdateCurrentLines();
                    });
                }
                else
                {
                    // Remember "no lyrics" only for a complete answer. A miss from a network failure, or from a lookup
                    // made before the length was known, is retried on the next track event.
                    if (!outcome.NetworkFailed && durationKnown) _cache[key] = null;
                    else _currentTrackKey = string.Empty;
                    _dispatcher.Invoke(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        _currentLyrics = null;
                        LyricsAvailabilityChanged?.Invoke(false);
                    });
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                App.Log($"LyricsService fetch error: {ex.Message}");
                if (!token.IsCancellationRequested)
                {
                    _currentTrackKey = string.Empty;
                    _dispatcher.Invoke(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        _currentLyrics = null;
                        LyricsAvailabilityChanged?.Invoke(false);
                    });
                }
            }
        });
    }

    public void SetCustomLyrics(string artist, string title, string lrcText)
    {
        var lyrics = ParseLrc(lrcText, artist, title);
        string key = $"{CleanArtistName(artist)}|{CleanTrackTitle(title)}";
        _cache[key] = lyrics;
        _currentLyrics = lyrics;
        _currentTrackKey = key;
        _lastActiveIndex = -2;
        _lastCurrentLine = string.Empty;
        LyricsLoaded?.Invoke(lyrics);
        LyricsAvailabilityChanged?.Invoke(lyrics.Lines.Count > 0);
        UpdateCurrentLines();
    }

    private void OnSyncTimerTick(object? sender, EventArgs e)
    {
        UpdateCurrentLines();
    }

    public void UpdateCurrentLines()
    {
        if (_currentLyrics == null) return;

        TimeSpan pos = _positionProvider?.Invoke() ?? TimeSpan.Zero;
        
        // Calibrated lead time to compensate for Windows WASAPI audio engine output latency & Bluetooth delay
        // so the line highlights at the exact acoustic onset of the singer's vocals
        TimeSpan syncPos = pos + TimeSpan.FromMilliseconds(_leadTimeMs);
        var (prev, curr, next, nextPlusOne, idx) = _currentLyrics.GetLinesAt(syncPos);

        if (idx != _lastActiveIndex || !string.Equals(curr, _lastCurrentLine, StringComparison.Ordinal))
        {
            int oldIdx = _lastActiveIndex;
            _lastActiveIndex = idx;
            _lastCurrentLine = curr;
            ActiveLineChanged?.Invoke(prev, curr, next, nextPlusOne, idx, oldIdx);
        }
    }

    public void ForceRefresh()
    {
        if (_currentLyrics == null) return;

        TimeSpan pos = _positionProvider?.Invoke() ?? TimeSpan.Zero;
        TimeSpan syncPos = pos + TimeSpan.FromMilliseconds(_leadTimeMs);
        var (prev, curr, next, nextPlusOne, idx) = _currentLyrics.GetLinesAt(syncPos);
        _lastActiveIndex = idx;
        _lastCurrentLine = curr;
        ActiveLineChanged?.Invoke(prev, curr, next, nextPlusOne, idx, -2);
    }

    /// <summary>How far a version's length may differ from the track's before its timing is not trusted.</summary>
    private const double MaxLengthGapSeconds = 4.0;

    private static double LengthGap(JsonElement item, double trackSeconds)
    {
        if (trackSeconds <= 0) return 0;
        if (!item.TryGetProperty("duration", out var d) || d.ValueKind != JsonValueKind.Number) return double.MaxValue;
        return Math.Abs(d.GetDouble() - trackSeconds);
    }

    private static bool LengthMatches(JsonElement item, double trackSeconds) =>
        trackSeconds <= 0 || !item.TryGetProperty("duration", out _) || LengthGap(item, trackSeconds) <= MaxLengthGapSeconds;

    private sealed record FetchOutcome(ParsedLyrics? Lyrics, bool NetworkFailed);

    /// <summary>One lrclib request. A 404 or an empty answer is a real "nothing here"; a timeout or server error is a failure worth retrying.</summary>
    private static async Task<(List<JsonElement> Items, bool Failed)> QueryLrclibAsync(string url, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(6));
            using var resp = await _httpClient.GetAsync(url, linked.Token);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return (items, false);
            if (!resp.IsSuccessStatusCode) return (items, true);

            string json = await resp.Content.ReadAsStringAsync(linked.Token);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in doc.RootElement.EnumerateArray()) items.Add(e.Clone());
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                items.Add(doc.RootElement.Clone());
            }
            return (items, false);
        }
        catch (OperationCanceledException)
        {
            return (items, !ct.IsCancellationRequested);
        }
        catch (Exception ex)
        {
            App.Log($"LRCLIB query failed: {ex.Message}");
            return (items, true);
        }
    }

    private static string? StringProp(JsonElement item, string name) =>
        item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool IsInstrumental(JsonElement item) =>
        item.TryGetProperty("instrumental", out var ip) && ip.ValueKind == JsonValueKind.True;

    /// <summary>The names the same song may be listed under: with and without its bracketed or dashed part.</summary>
    private static List<string> TitleVariants(string title)
    {
        var list = new List<string>();
        void Add(string s)
        {
            s = s.Trim();
            if (s.Length > 0 && !list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
        }
        Add(title);
        Add(Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]\s*$", ""));
        Add(Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]", ""));
        Add(Regex.Replace(title, @"\s+-\s+.*$", ""));
        return list;
    }

    private static readonly Regex VideoTitleRegex = new(
        @"(\b(official\s*(music\s*)?video|music\s*video|lyrics?\s*video|visuali[sz]er|official\s*mv|mv)\b)|([\(\[]\s*video\s*[\)\]])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>True for a music video, lyric video or visualizer, judged from the title the player reports.</summary>
    public static bool IsVideoTitle(string title) => !string.IsNullOrWhiteSpace(title) && VideoTitleRegex.IsMatch(title);

    private static string NormName(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>True when two artist or song names plausibly refer to the same thing: "Taylor Swift" and "TaylorSwift", "Mine" and "Mine (Taylor's Version)".</summary>
    private static bool NameMatches(string want, string got)
    {
        string a = NormName(want), b = NormName(got);
        if (a.Length == 0 || b.Length == 0) return false;
        if (a == b) return true;
        return Math.Min(a.Length, b.Length) >= 3 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal));
    }

    private static async Task<FetchOutcome> FetchLyricsFromLrclibAsync(string artist, string title, TimeSpan duration, bool durationKnown, bool strict, CancellationToken ct)
    {
        double seconds = durationKnown ? duration.TotalSeconds : 0;
        // Strict (browser) tracks need a known length to prove the lyric timing belongs to this exact recording.
        if (strict && seconds <= 0) return new FetchOutcome(null, false);
        bool failed = false;
        var seen = new HashSet<int>();
        var synced = new List<(JsonElement Item, double Gap)>();

        // Keeps only time-coded results that are really this song: the artist and song name must match what was asked for.
        void Collect(List<JsonElement> items, string wantArtist, string wantTitle)
        {
            foreach (var item in items)
            {
                if (IsInstrumental(item)) continue;
                string? lrc = StringProp(item, "syncedLyrics");
                if (string.IsNullOrWhiteSpace(lrc)) continue;
                int id = item.TryGetProperty("id", out var idp) && idp.ValueKind == JsonValueKind.Number ? idp.GetInt32() : -1;
                if (id >= 0 && !seen.Add(id)) continue;

                string? an = StringProp(item, "artistName");
                string? tn = StringProp(item, "trackName") ?? StringProp(item, "name");
                if (strict && string.IsNullOrEmpty(an)) continue;
                if (!string.IsNullOrEmpty(wantArtist) && an != null && !NameMatches(wantArtist, an)) continue;
                if (tn != null && !NameMatches(wantTitle, tn)) continue;

                synced.Add((item, LengthGap(item, seconds)));
            }
        }

        bool HaveGood() => synced.Any(c => seconds <= 0 || c.Gap <= MaxLengthGapSeconds);

        // Pairs of (artist, song) to try. A YouTube title is often "Artist - Song" with a channel name as the artist.
        var pairs = new List<(string A, string T)> { (artist, title) };
        int dash = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            string left = title[..dash].Trim(), right = title[(dash + 3)..].Trim();
            if (right.Length > 0)
            {
                pairs.Add((left, right));
                if (artist.Length > 0) pairs.Add((artist, right));
            }
        }

        foreach (var (a0, t0) in pairs)
        {
            foreach (var t in TitleVariants(t0))
            {
                if (HaveGood() || ct.IsCancellationRequested) break;
                string tn = Uri.EscapeDataString(t);
                if (a0.Length > 0)
                {
                    string a = Uri.EscapeDataString(a0);
                    string dq = seconds > 0 ? $"&duration={(int)Math.Round(seconds)}" : string.Empty;

                    // The exact version by name and length, then by name alone.
                    var (g1, f1) = await QueryLrclibAsync($"https://lrclib.net/api/get?artist_name={a}&track_name={tn}{dq}", ct);
                    failed |= f1; Collect(g1, a0, t);
                    if (!HaveGood() && seconds > 0)
                    {
                        var (g2, f2) = await QueryLrclibAsync($"https://lrclib.net/api/get?artist_name={a}&track_name={tn}", ct);
                        failed |= f2; Collect(g2, a0, t);
                    }
                    if (!HaveGood())
                    {
                        var (s1, fs1) = await QueryLrclibAsync($"https://lrclib.net/api/search?artist_name={a}&track_name={tn}", ct);
                        failed |= fs1; Collect(s1, a0, t);
                    }
                }
                if (!HaveGood())
                {
                    var (s2, fs2) = await QueryLrclibAsync($"https://lrclib.net/api/search?q={Uri.EscapeDataString((a0 + " " + t).Trim())}", ct);
                    failed |= fs2; Collect(s2, a0, t);
                }
            }
            if (HaveGood() || ct.IsCancellationRequested) break;
        }

        // Last resort: the song name alone, matched by name and length. Covers channel-style artist names.
        if (!HaveGood() && !strict && !ct.IsCancellationRequested)
        {
            var (s3, f3) = await QueryLrclibAsync($"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(pairs[^1].T)}", ct);
            failed |= f3; Collect(s3, string.Empty, pairs[^1].T);
        }

        if (ct.IsCancellationRequested) return new FetchOutcome(null, false);

        // Only a version whose length matches the playing track is used.
        var ordered = synced.OrderBy(c => c.Gap).ToList();
        var pick = ordered.FirstOrDefault(c => seconds <= 0 || c.Gap <= MaxLengthGapSeconds);
        // No nearby-length fallback: a version of a different length (a video, a remix, a longer cut) is timed differently.
        if (pick.Item.ValueKind != JsonValueKind.Undefined)
        {
            var parsed = ParseLrc(StringProp(pick.Item, "syncedLyrics")!, artist, title);
            if (parsed.Lines.Count > 0) return new FetchOutcome(parsed, false);
        }
        return new FetchOutcome(null, failed);
    }

    private static ParsedLyrics ParseLrc(string lrcText, string artist, string title)
    {
        var result = new ParsedLyrics
        {
            Artist = artist,
            Title = title,
            IsSynced = true
        };

        var timeTagRegex = new Regex(@"\[(\d+):(\d+(?:\.\d+)?)\]", RegexOptions.Compiled);

        using var reader = new StringReader(lrcText);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var matches = timeTagRegex.Matches(line);
            if (matches.Count > 0)
            {
                int lastTagEnd = matches[^1].Index + matches[^1].Length;
                string text = line[lastTagEnd..].Trim();

                foreach (Match match in matches)
                {
                    if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double min) &&
                        double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
                    {
                        var time = TimeSpan.FromSeconds(min * 60.0 + sec);
                        result.Lines.Add(new LyricLine(time, text));
                    }
                }
            }
        }

        result.Lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    private static string CleanTrackTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;

        string t = title;
        t = Regex.Replace(t, @"\s*[\(\[](feat\.|ft\.|featuring|from|with|prod\.?)\b.*?[\)\]]", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*[\(\[](remastered|remaster|deluxe|bonus|expanded|anniversary|live).*?[\)\]]", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*[\(\[](official\s*(music\s*)?video|official\s*audio|lyric\s*video)[\)\]]", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*-\s*(single|ep|deluxe|remastered).*$", "", RegexOptions.IgnoreCase);
        // Web players append their site name: "Song | Spotify", "Song - YouTube Music", "Song - SoundCloud".
        t = Regex.Replace(t, @"\s*[\|\u2013\u2014-]\s*(spotify|youtube music|youtube|soundcloud|tidal|deezer|apple music|amazon music|music\.apple\.com|open\.spotify\.com)\s*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*\|.*$", "");
        return t.Trim();
    }

    private static string CleanArtistName(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return string.Empty;

        string a = artist;
        // Apple Music reports "Artist — Title - Single" in the artist field: keep the artist.
        a = Regex.Split(a, @"\s[\u2014\u2013\u2022|]\s")[0];
        int commaIdx = a.IndexOfAny(new[] { ',', ';', '&' });
        if (commaIdx > 0)
        {
            a = a.Substring(0, commaIdx);
        }

        int featIdx = a.IndexOf("feat", StringComparison.OrdinalIgnoreCase);
        if (featIdx > 0)
        {
            a = a.Substring(0, featIdx);
        }

        // YouTube Music's auto-generated channels ("Artist - Topic") and VEVO channels.
        a = Regex.Replace(a, @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase);
        a = Regex.Replace(a, @"VEVO$", "", RegexOptions.IgnoreCase);

        return a.Trim();
    }
}
