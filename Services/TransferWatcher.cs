using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsLive.Services;

public enum TransferDirection { Download, Upload, Copy }

/// <summary>One download or upload the notch can show.</summary>
public sealed record BackgroundTransfer(
    string Key,
    TransferDirection Direction,
    string Name,
    string Source,
    long Bytes,
    long Total,
    double BytesPerSecond,
    bool IsDone,
    bool IsPaused,
    bool IsNetworkOnly,
    string? FilePath,
    double? KnownProgress = null,
    string? Detail = null,
    string? Speed = null,
    string? TimeLeft = null)
{
    /// <summary>0 to 1, or null when the full size is not known.</summary>
    public double? Progress => IsDone ? 1 : KnownProgress ?? (Total > 0 ? Math.Clamp((double)Bytes / Total, 0, 1) : (double?)null);
}

/// <summary>
/// Finds downloads and uploads that are running on this PC.
/// Browser downloads are found from their partial files (.crdownload, .part, ...), and Chromium
/// browsers' download history gives the real file name and full size. Other network traffic is only
/// visible as totals for the whole PC: Windows does not tell an app without admin rights which
/// program sends or receives it, so those show as a plain "Uploading" or "Downloading".
/// </summary>
public sealed class TransferWatcher : IDisposable
{
    private static readonly string[] PartialSuffixes = [".crdownload", ".part", ".partial", ".opdownload"];

    // Whole-PC traffic only counts once it is clearly a transfer and not a call or a video.
    private const double UploadStartRate = 600 * 1024;
    private const double UploadStopRate = 100 * 1024;
    private const double DownloadStartRate = 1.5 * 1024 * 1024;
    private const double DownloadStopRate = 200 * 1024;
    private const int StartSeconds = 4;
    private const int StopSeconds = 5;

    private readonly object _gate = new();
    private readonly Dictionary<string, TrackedFile> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly NetworkFlow _upload = new("net-upload", TransferDirection.Upload, UploadStartRate, UploadStopRate);
    private readonly NetworkFlow _download = new("net-download", TransferDirection.Download, DownloadStartRate, DownloadStopRate);
    private readonly Dictionary<string, (long Sent, long Received)> _interfaceTotals = new();
    private Dictionary<string, BrowserRow> _browserRows = new(StringComparer.OrdinalIgnoreCase);
    private System.Threading.Timer? _timer;
    private DateTime _lastTick;
    private int _ticks;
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
            _lastTick = DateTime.UtcNow;
            _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _files.Clear();
            _interfaceTotals.Clear();
            _upload.Reset();
            _download.Reset();
            bool had = _current.Count > 0;
            _current = [];
            if (!had) return;
        }
        Changed?.Invoke();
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
            var now = DateTime.UtcNow;
            double seconds = Math.Clamp((now - _lastTick).TotalSeconds, 0.2, 10);
            _lastTick = now;
            _ticks++;

            // History is read every other second, or every second while a file has no known size yet.
            if (_ticks % 2 == 0 || _files.Values.Any(f => f.Total <= 0 && !f.IsDone))
                _browserRows = ReadBrowserDownloads();

            UpdateFiles(now, seconds);
            UpdateNetwork(seconds);

            var list = new List<BackgroundTransfer>();
            foreach (var file in _files.Values.Where(f => f.Shown))
                list.Add(file.ToTransfer());
            bool fileDownloading = list.Any(t => t.Direction == TransferDirection.Download && !t.IsDone);
            if (_upload.Active) list.Add(_upload.ToTransfer());
            // A browser download already shows this traffic with its name.
            if (_download.Active && !fileDownloading) list.Add(_download.ToTransfer());

            var ordered = list
                .OrderBy(t => t.IsDone)
                .ThenBy(t => t.IsNetworkOnly)
                .ThenByDescending(t => t.BytesPerSecond)
                .ToList();

            bool notify;
            lock (_gate)
            {
                notify = ordered.Count > 0 || _current.Count > 0;
                _current = ordered;
            }
            if (notify) Changed?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log($"TransferWatcher: {ex.Message}");
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    #region Browser downloads

    private void UpdateFiles(DateTime now, double seconds)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in WatchedFolders())
        {
            try
            {
                foreach (var suffix in PartialSuffixes)
                    foreach (var path in Directory.EnumerateFiles(folder, "*" + suffix))
                        candidates.Add(path);
            }
            catch { /* a folder can vanish or be unreadable */ }
        }
        foreach (var path in _browserRows.Keys) candidates.Add(path);
        foreach (var path in _files.Keys) candidates.Add(path);

        foreach (var path in candidates)
        {
            _files.TryGetValue(path, out var file);
            long size = SizeOf(path);

            if (size < 0)
            {
                if (file == null) continue;
                if (!file.IsDone) Finish(file, now);
                else if ((now - file.DoneAt!.Value).TotalSeconds > 5) _files.Remove(path);
                continue;
            }

            _browserRows.TryGetValue(path, out var row);
            if (file == null)
            {
                file = new TrackedFile(path) { Bytes = size, LastGrowth = DateTime.MinValue };
                _files[path] = file;
                ApplyRow(file, row);
                continue; // speed needs a second look
            }

            ApplyRow(file, row);
            if (file.IsDone)
            {
                // The same partial name came back: a new download.
                _files[path] = new TrackedFile(path) { Bytes = size, LastGrowth = DateTime.MinValue };
                continue;
            }

            long grown = size - file.Bytes;
            double rate = Math.Max(0, grown) / seconds;
            file.Speed = file.Speed <= 0 ? rate : file.Speed * 0.6 + rate * 0.4;
            if (grown > 0)
            {
                file.LastGrowth = now;
                file.Shown = true; // only files that actually grow are downloads, not leftovers
            }
            file.Bytes = size;

            // A download that stops growing is paused; after a while it is given up on.
            if (file.Shown && (now - file.LastGrowth).TotalSeconds > 45)
            {
                _files.Remove(path);
            }
        }
    }

    private static void ApplyRow(TrackedFile file, BrowserRow? row)
    {
        if (row == null) return;
        if (row.Total > 0) file.Total = row.Total;
        if (!string.IsNullOrEmpty(row.TargetPath)) file.TargetPath = row.TargetPath;
        file.Source = row.Browser;
    }

    private static void Finish(TrackedFile file, DateTime now)
    {
        string? target = file.TargetPath ?? StripSuffix(file.PartialPath);
        bool unconfirmed = Path.GetFileName(file.PartialPath).StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase);
        long finalSize = target != null && !unconfirmed ? SizeOf(target) : -1;
        if (finalSize >= 0 && file.Shown && (file.Total <= 0 || finalSize >= file.Total * 0.98))
        {
            file.IsDone = true;
            file.DoneAt = now;
            file.Bytes = finalSize;
            if (file.Total <= 0) file.Total = finalSize;
            file.TargetPath = target;
            file.Speed = 0;
        }
        else
        {
            // Renamed by the browser (Unconfirmed → real name), cancelled or failed: the next scan picks up
            // the new partial file, so this one just goes.
            file.Shown = false;
            file.IsDone = true;
            file.DoneAt = now.AddSeconds(-10);
        }
    }

    private static IEnumerable<string> WatchedFolders()
    {
        string? downloads = KnownFolders.Downloads;
        if (downloads != null) yield return downloads;
    }

    private static string? StripSuffix(string path)
    {
        foreach (var suffix in PartialSuffixes)
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return path[..^suffix.Length];
        return null;
    }

    private static long SizeOf(string path)
    {
        try
        {
            // FileInfo asks the file system itself, which stays current while a browser holds the file open
            // (a folder listing can show a stale size until the file is closed).
            var info = new FileInfo(path);
            return info.Exists ? info.Length : -1;
        }
        catch
        {
            return -1;
        }
    }

    private sealed record BrowserRow(string Browser, string? TargetPath, long Total);

    private static readonly (string Browser, string Root)[] ChromiumBrowsers =
    [
        ("Chrome", @"%LOCALAPPDATA%\Google\Chrome\User Data"),
        ("Edge", @"%LOCALAPPDATA%\Microsoft\Edge\User Data"),
        ("Brave", @"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data"),
        ("Vivaldi", @"%LOCALAPPDATA%\Vivaldi\User Data"),
        ("Opera", @"%APPDATA%\Opera Software\Opera Stable"),
    ];

    /// <summary>In-progress rows of every Chromium browser profile's download history.</summary>
    private static Dictionary<string, BrowserRow> ReadBrowserDownloads()
    {
        var rows = new Dictionary<string, BrowserRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var (browser, rootTemplate) in ChromiumBrowsers)
        {
            string root = Environment.ExpandEnvironmentVariables(rootTemplate);
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> profiles;
            try
            {
                profiles = new[] { root }.Concat(Directory.EnumerateDirectories(root, "Default"))
                    .Concat(Directory.EnumerateDirectories(root, "Profile *"));
            }
            catch { continue; }

            foreach (var profile in profiles)
            {
                string history = Path.Combine(profile, "History");
                if (!File.Exists(history)) continue;
                try
                {
                    // state 0 is "in progress"; current_path is the partial file being written.
                    foreach (var (current, target, total) in Sqlite.ReadDownloads(history))
                        if (!string.IsNullOrEmpty(current))
                            rows[current] = new BrowserRow(browser, string.IsNullOrEmpty(target) ? null : target, total);
                }
                catch (Exception ex)
                {
                    App.Log($"TransferWatcher: {browser} history unreadable ({ex.Message})");
                }
            }
        }
        return rows;
    }

    private sealed class TrackedFile(string partialPath)
    {
        public string PartialPath { get; } = partialPath;
        public string? TargetPath { get; set; }
        public string Source { get; set; } = SourceFromSuffix(partialPath);
        public long Bytes { get; set; }
        public long Total { get; set; }
        public double Speed { get; set; }
        public DateTime LastGrowth { get; set; }
        public bool Shown { get; set; }
        public bool IsDone { get; set; }
        public DateTime? DoneAt { get; set; }

        public BackgroundTransfer ToTransfer()
        {
            string name = TargetPath != null ? Path.GetFileName(TargetPath) : NameFromPartial(PartialPath);
            bool paused = !IsDone && (DateTime.UtcNow - LastGrowth).TotalSeconds > 4;
            return new BackgroundTransfer("file:" + PartialPath, TransferDirection.Download, name, Source,
                Bytes, Total, paused ? 0 : Speed, IsDone, paused, false, TargetPath ?? StripSuffix(PartialPath));
        }

        private static string NameFromPartial(string path)
        {
            string file = Path.GetFileName(path);
            if (file.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase)) return "Download";
            return Path.GetFileName(StripSuffix(path) ?? path);
        }

        private static string SourceFromSuffix(string path) =>
            path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ? "Firefox" :
            path.EndsWith(".opdownload", StringComparison.OrdinalIgnoreCase) ? "Opera" : "Browser";
    }

    #endregion

    #region Whole-PC network traffic

    private void UpdateNetwork(double seconds)
    {
        double sentRate = 0, receivedRate = 0;
        var seen = new HashSet<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            IPInterfaceStatistics stats;
            try { stats = nic.GetIPStatistics(); }
            catch { continue; }

            seen.Add(nic.Id);
            if (_interfaceTotals.TryGetValue(nic.Id, out var last))
            {
                // The busiest adapter, not the sum: a VPN would otherwise count the same bytes twice.
                sentRate = Math.Max(sentRate, Math.Max(0, stats.BytesSent - last.Sent) / seconds);
                receivedRate = Math.Max(receivedRate, Math.Max(0, stats.BytesReceived - last.Received) / seconds);
            }
            _interfaceTotals[nic.Id] = (stats.BytesSent, stats.BytesReceived);
        }
        foreach (var gone in _interfaceTotals.Keys.Where(k => !seen.Contains(k)).ToList())
            _interfaceTotals.Remove(gone);

        _upload.Update(sentRate, seconds);
        _download.Update(receivedRate, seconds);
    }

    private sealed class NetworkFlow(string key, TransferDirection direction, double startRate, double stopRate)
    {
        private int _above, _below;
        private double _speed;
        private long _bytes;

        public bool Active { get; private set; }

        public void Reset()
        {
            Active = false;
            _above = _below = 0;
            _speed = 0;
            _bytes = 0;
        }

        public void Update(double rate, double seconds)
        {
            _speed = _speed <= 0 ? rate : _speed * 0.6 + rate * 0.4;
            if (!Active)
            {
                _above = rate >= startRate ? _above + 1 : 0;
                if (_above < StartSeconds) return;
                Active = true;
                _below = 0;
                _bytes = (long)(rate * seconds * StartSeconds);
                return;
            }

            _bytes += (long)(rate * seconds);
            _below = rate < stopRate ? _below + 1 : 0;
            if (_below >= StopSeconds) Reset();
        }

        public BackgroundTransfer ToTransfer() => new(key, direction,
            direction == TransferDirection.Upload ? "Uploading" : "Downloading",
            "Network", _bytes, 0, _speed, false, false, true, null);
    }

    #endregion

    #region Helpers

    private static class KnownFolders
    {
        private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        public static string? Downloads
        {
            get
            {
                if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out var ptr) != 0) return null;
                try { return Marshal.PtrToStringUni(ptr); }
                finally { Marshal.FreeCoTaskMem(ptr); }
            }
        }
    }

    /// <summary>The SQLite that ships with Windows (winsqlite3.dll), read-only.</summary>
    private static class Sqlite
    {
        private const string Dll = "winsqlite3.dll";
        private const int OpenReadOnly = 0x1, OpenUri = 0x40;
        private const int Ok = 0, Row = 100;

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_close_v2(IntPtr db);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr stmt, IntPtr tail);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_step(IntPtr stmt);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr sqlite3_column_text16(IntPtr stmt, int column);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern long sqlite3_column_int64(IntPtr stmt, int column);

        public static List<(string Current, string Target, long Total)> ReadDownloads(string historyPath)
        {
            // immutable=1 reads the file as it is, without taking locks the browser holds.
            string uri = new Uri(historyPath).AbsoluteUri + "?immutable=1";
            var result = new List<(string, string, long)>();
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(uri + "\0"), out var db, OpenReadOnly | OpenUri, IntPtr.Zero) != Ok)
            {
                if (db != IntPtr.Zero) sqlite3_close_v2(db);
                throw new IOException("could not open");
            }
            try
            {
                if (sqlite3_prepare16_v2(db, "SELECT current_path, target_path, total_bytes FROM downloads WHERE state = 0", -1, out var stmt, IntPtr.Zero) != Ok)
                    throw new IOException("no downloads table");
                try
                {
                    while (sqlite3_step(stmt) == Row)
                    {
                        result.Add((Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 0)) ?? "",
                            Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 1)) ?? "",
                            sqlite3_column_int64(stmt, 2)));
                    }
                }
                finally
                {
                    sqlite3_finalize(stmt);
                }
            }
            finally
            {
                sqlite3_close_v2(db);
            }
            return result;
        }
    }

    #endregion
}
