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
        Timeout = TimeSpan.FromSeconds(8)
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
        // Runs from startup: the inline lyric lines in the music card follow the song without opening the full lyrics.
        _syncTimer.Start();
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
        App.Log($"Lyrics request: artist='{artist}' title='{title}' duration={duration.TotalSeconds:0}s known={durationKnown} browser={isBrowser}");
        // Lyrics are for audio only: a video's timing (its intro, its cut) does not match the song's lyric timings.
        // Only web players can be playing a video; an app's track is the song's audio, whatever its title says.
        if (isBrowser || string.IsNullOrWhiteSpace(title) || (strict && (IsVideoTitle(title) || IsVideoTitle(artist) || IsVideoTitle(albumTitle))))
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

        string cleanTitle = PrepareTitle(title);
        string cleanArtist = PrepareArtist(artist);
        // Web tracks are judged by a stricter length rule than apps, so the two never share a cache entry.
        string key = (strict ? "web|" : "app|") + $"{cleanArtist}|{cleanTitle}|{(durationKnown ? Math.Round(duration.TotalSeconds) : 0)}";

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
                    outcome = await FindLyricsAsync(cleanArtist, cleanTitle, albumTitle, duration, durationKnown, strict, token);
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
        string key = $"app|{PrepareArtist(artist)}|{PrepareTitle(title)}|0";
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

    private sealed record FetchOutcome(ParsedLyrics? Lyrics, bool NetworkFailed);

    /// <summary>True for a music video, performance or other video that is not the song's audio.</summary>
    public static bool IsVideoTitle(string title) => LyricsMatcher.IsVideoTitle(title);

    /// <summary>The song name as the matcher compares it: the player's site name is removed, version tags stay.</summary>
    private static string PrepareTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;
        string t = Regex.Replace(title, @"\s*[\|\u2013\u2014-]\s*(spotify|youtube music|youtube|soundcloud|tidal|deezer|apple music|amazon music|music\.apple\.com|open\.spotify\.com)\s*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s*\|.*$", "");
        return t.Trim();
    }

    private static string PrepareArtist(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return string.Empty;
        // Apple Music reports "Artist - Album - Single" in the artist field: keep the artist.
        string a = Regex.Split(artist, @"\s[\u2014\u2013\u2022|]\s")[0];
        a = Regex.Replace(a, @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase);
        a = Regex.Replace(a, @"VEVO$", "", RegexOptions.IgnoreCase);
        return a.Trim();
    }

    private static async Task<FetchOutcome> FindLyricsAsync(string artist, string title, string album, TimeSpan duration,
        bool durationKnown, bool isWebSource, CancellationToken ct)
    {
        double seconds = durationKnown ? duration.TotalSeconds : 0;
        var result = await LyricsMatcher.FindAsync(_httpClient, artist, title, album, seconds, isWebSource, ct, m => App.Log("Lyrics: " + m)).ConfigureAwait(false);
        var match = result.Match;
        if (match == null) return new FetchOutcome(null, result.NetworkFailed);

        if (!string.IsNullOrWhiteSpace(match.Synced))
        {
            var parsed = ParseLrc(match.Synced, artist, title);
            if (parsed.Lines.Count > 0) return new FetchOutcome(parsed, false);
        }

        // Untimed lyrics: the lines are spread evenly over the song, so they move roughly with it.
        if (!string.IsNullOrWhiteSpace(match.Plain) && seconds > 0)
        {
            var texts = match.Plain.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (texts.Count > 0)
            {
                var lines = texts.Select((text, i) => new LyricLine(TimeSpan.FromSeconds(seconds * i / texts.Count), text)).ToList();
                return new FetchOutcome(new ParsedLyrics { Artist = artist, Title = title, IsSynced = false, Lines = lines }, false);
            }
        }
        return new FetchOutcome(null, false);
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
}
