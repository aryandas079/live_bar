using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsLive.Services;

/// <summary>A lyric version that is really the song that is playing.</summary>
public sealed record LyricMatch(string? Synced, string? Plain, string TrackName, string ArtistName, double Duration, double Gap, string Album);

/// <param name="Match">The best version, or null when there is none.</param>
/// <param name="NetworkFailed">True when a request timed out or failed, so a miss is not final.</param>
public sealed record LyricSearchOutcome(LyricMatch? Match, bool NetworkFailed);

/// <summary>
/// Finds the lyrics for exactly the song that is playing, and refuses everything else.
/// A version is accepted only when the artist, the song name (including its version tags, so a Korean
/// version is never matched to a Chinese one or a remix), and the length all agree.
/// Has no WPF dependencies so it can be tested on its own.
/// </summary>
public static class LyricsMatcher
{
    /// <summary>A web player's track must match the studio length this closely: videos have intros and outros.</summary>
    public const double WebMaxGapSeconds = 3.0;

    /// <summary>An app's track (Apple Music, Spotify) is the audio itself, so a few seconds of rounding is allowed.</summary>
    public const double AppMaxGapSeconds = 8.0;

    /// <summary>A length gap this small is as good as exact, so the search can stop early.</summary>
    private const double GoodGapSeconds = 2.5;

    #region Names

    /// <summary>Lowercase letters and digits only, accents removed: "Beyoncé" and "BEYONCE" are the same.</summary>
    public static string Fold(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static HashSet<string> Words(string s)
    {
        var set = new HashSet<string>();
        foreach (string w in Regex.Split(s, @"[^\p{L}\p{N}]+"))
        {
            string f = Fold(w);
            if (f.Length > 0) set.Add(f);
        }
        return set;
    }

    private static readonly Regex ArtistSplitRegex = new(
        @"\s*(?:,|&|;|/|×|\+|\bfeat\.?|\bft\.?|\bfeaturing\b|\bwith\b|\band\b|\bx\b)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static IEnumerable<string> ArtistNames(string s)
    {
        yield return s;
        foreach (string part in ArtistSplitRegex.Split(s))
        {
            string p = part.Trim();
            if (p.Length > 0 && !string.Equals(p, s, StringComparison.Ordinal)) yield return p;
        }
    }

    /// <summary>Two names for one artist: "SOYEON" and "JEON SOYEON", "Chung Ha" and "CHUNG HA", "TaylorSwift" and "Taylor Swift".</summary>
    private static bool SameName(string a, string b)
    {
        string fa = Fold(a), fb = Fold(b);
        if (fa.Length == 0 || fb.Length == 0) return false;
        if (fa == fb) return true;

        var wa = Words(a);
        var wb = Words(b);
        if (wa.Count == 0 || wb.Count == 0) return false;
        var small = wa.Count <= wb.Count ? wa : wb;
        var big = wa.Count <= wb.Count ? wb : wa;
        return small.All(big.Contains) && small.Sum(w => w.Length) >= 3;
    }

    public static bool ArtistMatches(string want, string got)
    {
        if (string.IsNullOrWhiteSpace(want)) return true;
        if (string.IsNullOrWhiteSpace(got)) return false;
        foreach (string w in ArtistNames(want))
            foreach (string g in ArtistNames(got))
                if (SameName(w, g)) return true;
        return false;
    }

    #endregion

    #region Titles

    private static readonly Regex BracketRegex = new(@"[\(\[\{]([^\)\]\}]*)[\)\]\}]", RegexOptions.Compiled);
    private static readonly Regex DashSuffixRegex = new(@"\s+[-–—]\s+(.+)$", RegexOptions.Compiled);

    // Tags that do not change which recording it is: they never make two versions different.
    private static readonly Regex BenignTagRegex = new(
        @"^(feat\b|ft\b|featuring\b|with\b|prod\b|produced\b|from\b|original\b|explicit|clean\b|hd\b|hq\b|4k\b|lyrics?\b|lyric\s*video|official\s*(audio|lyric)|audio\b|visuali[sz]er|topic\b|remaster|\d{4}\s*remaster|deluxe|bonus|album\s*version|single\s*version|stereo|mono|digital|expanded|anniversary|\d{4}$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A tag that does change the recording ("korean ver.", "remix", "acoustic", "live", "instrumental"), reduced to a comparable form.</summary>
    private static string? SignificantTag(string raw)
    {
        string t = raw.Trim();
        if (t.Length == 0) return null;
        // Only digits or non-Latin text (a translated title) is not a version marker.
        if (!t.Any(c => c < 128 && char.IsLetter(c))) return null;
        if (BenignTagRegex.IsMatch(t)) return null;
        t = Regex.Replace(t, @"\b(ver|version|edition)\b\.?", " ", RegexOptions.IgnoreCase);
        string f = Fold(t);
        return f.Length == 0 ? null : f;
    }

    /// <summary>The song name without its brackets, and the set of tags that make this a particular version.</summary>
    public static (string Base, HashSet<string> Tags) SplitTitle(string title)
    {
        var raw = new List<string>();
        foreach (Match m in BracketRegex.Matches(title)) raw.Add(m.Groups[1].Value);
        string rest = BracketRegex.Replace(title, " ");
        var dash = DashSuffixRegex.Match(rest);
        if (dash.Success)
        {
            raw.Add(dash.Groups[1].Value);
            rest = rest[..dash.Index];
        }

        var tags = new HashSet<string>();
        foreach (string r in raw)
        {
            string? tag = SignificantTag(r);
            if (tag != null) tags.Add(tag);
        }
        return (Fold(rest), tags);
    }

    public static bool TitleMatches(string want, string got)
    {
        var (bw, tw) = SplitTitle(want);
        var (bg, tg) = SplitTitle(got);
        if (bw.Length == 0 || bg.Length == 0) return false;
        return bw == bg && tw.SetEquals(tg);
    }

    #endregion

    #region Videos

    // Videos: their timing (intro, cuts, talking) does not match the song's lyrics. Audio, lyric videos and
    // visualizers are the song itself and are NOT listed here.
    private static readonly Regex VideoRegex = new(
        @"\bofficial\s*(music\s*)?(video|mv)\b|\bmusic\s*video\b|(?<![A-Za-z])m\s*/\s*v(?![A-Za-z])|(?<![A-Za-z])mv(?![A-Za-z])" +
        @"|\b(performance|dance|choreography|stage|special|concept)\s*(video|practice|performance|clip|ver)\b|\bdance\s*practice\b" +
        @"|\blive\s*(clip|stage|performance|session|from|at|in|on)\b|[\(\[]\s*(video|live|mv|m/v)\s*[\)\]]" +
        @"|\b(shorts?|reels?|teaser|trailer|behind(\s*the\s*scenes)?|making\s*(film|of)|reaction|interview|fancam|full\s*album|episode|shorts?|vlog|unboxing|tutorial|podcast)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>True for a music video, performance, clip or anything else that is not the song's audio, judged from the title.</summary>
    public static bool IsVideoTitle(string? title) => !string.IsNullOrWhiteSpace(title) && VideoRegex.IsMatch(title);

    #endregion

    #region Search

    private static HashSet<string> TitleBases(string title)
    {
        // The title as given, then without a trailing bracket or dash part: "Song (feat. X)" and "Song - Single".
        var list = new List<string>();
        void Add(string s)
        {
            s = s.Trim();
            if (s.Length > 0 && !list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
        }
        Add(title);
        Add(Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]\s*$", ""));
        Add(Regex.Replace(title, @"\s+[-–—]\s+.*$", ""));
        return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
    }

    private sealed record Candidate(JsonElement Item, double Gap, bool HasSynced, double AlbumScore);

    private static string? Str(JsonElement item, string name) =>
        item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static double? Num(JsonElement item, string name) =>
        item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;

    private static Candidate? Evaluate(JsonElement item, string wantArtist, string wantTitle, string wantAlbum, double seconds, double maxGap)
    {
        if (item.TryGetProperty("instrumental", out var instr) && instr.ValueKind == JsonValueKind.True) return null;
        string? synced = Str(item, "syncedLyrics");
        string? plain = Str(item, "plainLyrics");
        bool hasSynced = !string.IsNullOrWhiteSpace(synced);
        if (!hasSynced && string.IsNullOrWhiteSpace(plain)) return null;

        string? track = Str(item, "trackName") ?? Str(item, "name");
        string? artist = Str(item, "artistName");
        if (track == null || !TitleMatches(wantTitle, track)) return null;
        if (!ArtistMatches(wantArtist, artist ?? string.Empty)) return null;

        double gap = 0;
        if (seconds > 0)
        {
            double? d = Num(item, "duration");
            if (d == null) return null; // an unknown length cannot be checked
            gap = Math.Abs(d.Value - seconds);
            if (gap > maxGap) return null;
        }

        double albumScore = 0;
        string? album = Str(item, "albumName");
        if (!string.IsNullOrWhiteSpace(wantAlbum) && !string.IsNullOrWhiteSpace(album))
        {
            string fa = Fold(Regex.Replace(wantAlbum, @"\s*[-–—]\s*(single|ep)$", "", RegexOptions.IgnoreCase));
            string fb = Fold(Regex.Replace(album, @"\s*[-–—]\s*(single|ep)$", "", RegexOptions.IgnoreCase));
            if (fa.Length > 0 && fa == fb) albumScore = 1;
        }
        return new Candidate(item, gap, hasSynced, albumScore);
    }

    private static LyricMatch ToMatch(Candidate c) => new(
        Str(c.Item, "syncedLyrics"), Str(c.Item, "plainLyrics"),
        Str(c.Item, "trackName") ?? Str(c.Item, "name") ?? string.Empty,
        Str(c.Item, "artistName") ?? string.Empty,
        Num(c.Item, "duration") ?? 0, c.Gap, Str(c.Item, "albumName") ?? string.Empty);

    private static async Task<(List<JsonElement> Items, bool Failed)> QueryAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return (new List<JsonElement>(), false);
            if (!response.IsSuccessStatusCode) return (new List<JsonElement>(), true);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var list = new List<JsonElement>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var e in doc.RootElement.EnumerateArray()) list.Add(e.Clone());
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                list.Add(doc.RootElement.Clone());
            return (list, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (new List<JsonElement>(), true);
        }
    }

    /// <summary>
    /// Finds the lyrics of this exact song. <paramref name="isWebSource"/> is true for a browser: its length must be
    /// known and must match the studio version, because a web player may be playing a video.
    /// </summary>
    public static async Task<LyricSearchOutcome> FindAsync(HttpClient http, string artist, string title, string album,
        double seconds, bool isWebSource, CancellationToken ct, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return new LyricSearchOutcome(null, false);
        if (isWebSource && seconds <= 0) return new LyricSearchOutcome(null, false);

        double maxGap = isWebSource ? WebMaxGapSeconds : AppMaxGapSeconds;

        // A web title is often "Artist - Song" with the channel as the artist.
        var pairs = new List<(string Artist, string Title)> { (artist, title) };
        var dash = Regex.Match(title, @"^(.+?)\s+[-–—]\s+(.+)$");
        if (dash.Success)
        {
            pairs.Add((dash.Groups[1].Value.Trim(), dash.Groups[2].Value.Trim()));
            if (artist.Length > 0) pairs.Add((artist, dash.Groups[2].Value.Trim()));
        }

        bool failed = false;
        var found = new List<Candidate>();
        var seenIds = new HashSet<long>();

        void Collect(List<JsonElement> items, string wantArtist, string wantTitle)
        {
            foreach (var item in items)
            {
                long id = item.TryGetProperty("id", out var idp) && idp.ValueKind == JsonValueKind.Number ? idp.GetInt64() : -1;
                if (id >= 0 && !seenIds.Add(id)) continue;
                var c = Evaluate(item, wantArtist, wantTitle, album, seconds, maxGap);
                if (c != null) found.Add(c);
            }
        }

        bool Good() => found.Any(c => c.HasSynced && (seconds <= 0 || c.Gap <= GoodGapSeconds));

        foreach (var (wantArtist, wantTitle) in pairs)
        {
            foreach (string tb in TitleBases(wantTitle))
            {
                if (Good() || ct.IsCancellationRequested) break;
                string t = Uri.EscapeDataString(tb);
                string a = Uri.EscapeDataString(wantArtist);

                var urls = new List<string>();
                if (wantArtist.Length > 0)
                {
                    urls.Add($"https://lrclib.net/api/search?artist_name={a}&track_name={t}");
                    string dq = seconds > 0 ? $"&duration={(int)Math.Round(seconds)}" : string.Empty;
                    urls.Add($"https://lrclib.net/api/get?artist_name={a}&track_name={t}{dq}");
                    urls.Add($"https://lrclib.net/api/search?q={Uri.EscapeDataString((wantArtist + " " + tb).Trim())}");
                }
                urls.Add($"https://lrclib.net/api/search?track_name={t}");

                foreach (string url in urls)
                {
                    if (Good() || ct.IsCancellationRequested) break;
                    var (items, f) = await QueryAsync(http, url, ct).ConfigureAwait(false);
                    failed |= f;
                    Collect(items, wantArtist, wantTitle);
                }
            }
            if (Good()) break;
        }

        // Timed lyrics first, then the closest length, then the same album.
        var best = found
            .Where(c => c.HasSynced)
            .OrderBy(c => c.Gap).ThenByDescending(c => c.AlbumScore)
            .FirstOrDefault();

        // Untimed lyrics only when the length is known to match closely.
        best ??= found
            .Where(c => !c.HasSynced && seconds > 0 && c.Gap <= 4)
            .OrderBy(c => c.Gap).ThenByDescending(c => c.AlbumScore)
            .FirstOrDefault();

        if (best == null)
        {
            log?.Invoke($"no lyrics for '{artist}' - '{title}' ({seconds:0}s, web={isWebSource}); failed={failed}");
            return new LyricSearchOutcome(null, failed);
        }

        var match = ToMatch(best);
        log?.Invoke($"lyrics for '{artist}' - '{title}' ({seconds:0}s): '{match.TrackName}' by '{match.ArtistName}' {match.Duration:0.#}s (gap {match.Gap:0.#}s, {(best.HasSynced ? "timed" : "plain")})");
        return new LyricSearchOutcome(match, false);
    }

    #endregion
}
