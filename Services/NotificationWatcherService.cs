using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using WindowsLive.Models;

namespace WindowsLive.Services;

public class NotificationWatcherService
{
    private UserNotificationListener? _listener;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _pollTimer;
    private readonly Dictionary<uint, string> _activeNotificationContent = new();
    private readonly List<IslandNotification> _activeNotifications = new();
    private readonly ConcurrentDictionary<string, BitmapImage?> _appLogoCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _isInitialized = false;
    private bool _isPolling = false;

    public event Action<IslandNotification>? NotificationReceived;
    public event Action? NotificationsChanged;

    public IReadOnlyList<IslandNotification> ActiveNotifications => _activeNotifications;
    public IslandNotification? LatestNotification => _activeNotifications.LastOrDefault();
    public int Count => _activeNotifications.Count;
    public bool HasNotifications => _activeNotifications.Count > 0;

    public NotificationWatcherService()
    {
        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(750)
        };
        _pollTimer.Tick += async (s, e) => await PollNotificationsAsync();
    }

    public async Task StartAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var access = _listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified)
            {
                access = await _listener.RequestAccessAsync();
            }
            if (access == UserNotificationListenerAccessStatus.Allowed)
            {
                // Baseline: load existing notifications into active list so compact pill reflects current state
                var existing = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
                foreach (var n in existing)
                {
                    var (title, msg, alarmTitle) = ExtractTexts(n);
                    var logo = alarmTitle == null ? await LoadAppLogoAsync(n) : null;
                    string appName = n.AppInfo?.DisplayInfo?.DisplayName ?? "Notification";
                    if (string.IsNullOrWhiteSpace(appName)) appName = "Notification";

                    var item = new IslandNotification
                    {
                        Id = n.Id,
                        AppName = appName,
                        AppId = n.AppInfo?.Id ?? "",
                        ClockAlarmTitle = alarmTitle,
                        Title = string.IsNullOrWhiteSpace(title) ? appName : title,
                        Message = msg,
                        AppLogo = logo,
                        ReceivedTime = alarmTitle != null ? n.CreationTime.LocalDateTime : DateTime.Now
                    };
                    _activeNotifications.Add(item);
                    _activeNotificationContent[n.Id] = $"{title}|{msg}";
                }

                _isInitialized = true;
                _pollTimer.Start();
                try
                {
                    _listener.NotificationChanged += (_, _) =>
                        _dispatcher.BeginInvoke(new Action(async () => await PollNotificationsAsync()));
                }
                catch (COMException ex)
                {
                    App.Log($"NotificationWatcherService will poll for changes: {ex.Message}");
                }
                App.Log($"NotificationWatcherService started successfully. Loaded {existing.Count} notifications.");
                if (_activeNotifications.Count > 0)
                {
                    NotificationsChanged?.Invoke();
                }
            }
            else
            {
                App.Log($"NotificationWatcherService access status: {access}");
            }
        }
        catch (Exception ex)
        {
            App.Log($"NotificationWatcherService StartAsync error: {ex.Message}");
        }
    }

    private async Task PollNotificationsAsync()
    {
        if (_listener == null || !_isInitialized || _isPolling) return;

        _isPolling = true;
        try
        {
            var notifs = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var currentIds = new HashSet<uint>();
            bool changed = false;

            foreach (var n in notifs)
            {
                currentIds.Add(n.Id);
                var (title, msg, alarmTitle) = ExtractTexts(n);
                string contentSignature = $"{title}|{msg}";

                var existingItem = _activeNotifications.FirstOrDefault(x => x.Id == n.Id);

                if (existingItem == null)
                {
                    // Brand new notification
                    changed = true;
                    var logo = alarmTitle == null ? await LoadAppLogoAsync(n) : null;
                    string appName = UwpResourceResolver.Clean(n.AppInfo?.DisplayInfo?.DisplayName, "Notification");
                    if (string.IsNullOrWhiteSpace(appName)) appName = "Notification";

                    string cleanTitle = UwpResourceResolver.Clean(title, appName);
                    string cleanMsg = UwpResourceResolver.Clean(msg, "");

                    var item = new IslandNotification
                    {
                        Id = n.Id,
                        AppName = appName,
                        AppId = n.AppInfo?.Id ?? "",
                        ClockAlarmTitle = alarmTitle,
                        Title = string.IsNullOrWhiteSpace(cleanTitle) ? appName : cleanTitle,
                        Message = cleanMsg,
                        AppLogo = logo,
                        ReceivedTime = alarmTitle != null ? n.CreationTime.LocalDateTime : DateTime.Now
                    };

                    _activeNotifications.Add(item);
                    _activeNotificationContent[n.Id] = contentSignature;
                    App.Log($"New notification detected: App={item.AppName}, Title={item.Title}, Message={item.Message}");
                    NotificationReceived?.Invoke(item);
                }
                else if (_activeNotificationContent.TryGetValue(n.Id, out var prevContent) && prevContent != contentSignature)
                {
                    // Notification content updated (e.g. WhatsApp new message in existing conversation thread)
                    changed = true;
                    _activeNotificationContent[n.Id] = contentSignature;
                    string cleanTitle = UwpResourceResolver.Clean(title, existingItem.AppName);
                    existingItem.Title = string.IsNullOrWhiteSpace(cleanTitle) ? existingItem.AppName : cleanTitle;
                    existingItem.Message = UwpResourceResolver.Clean(msg, "");
                    existingItem.ClockAlarmTitle = alarmTitle;
                    existingItem.ReceivedTime = alarmTitle != null ? n.CreationTime.LocalDateTime : DateTime.Now;

                    App.Log($"Notification updated: App={existingItem.AppName}, Title={existingItem.Title}, Message={existingItem.Message}");
                    NotificationReceived?.Invoke(existingItem);
                }
            }

            // Clean up dismissed notifications
            for (int i = _activeNotifications.Count - 1; i >= 0; i--)
            {
                uint id = _activeNotifications[i].Id;
                if (!currentIds.Contains(id))
                {
                    _activeNotifications.RemoveAt(i);
                    _activeNotificationContent.Remove(id);
                    changed = true;
                }
            }

            if (changed)
            {
                NotificationsChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.Log($"PollNotificationsAsync error: {ex.Message}");
        }
        finally
        {
            _isPolling = false;
        }
    }

    private (string title, string message, string? alarmTitle) ExtractTexts(UserNotification n)
    {
        string fallbackApp = UwpResourceResolver.Clean(n.AppInfo?.DisplayInfo?.DisplayName, "Notification");
        try
        {
            var toast = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (toast != null)
            {
                var rawText = toast.GetTextElements().Select(t => t.Text?.Trim()).ToArray();
                var elements = rawText.Select(t => UwpResourceResolver.Clean(t, fallbackApp))
                    .Where(t => !string.IsNullOrEmpty(t))
                    .ToList();

                if (elements.Count >= 2)
                {
                    string msg = string.Join(" • ", elements.Skip(1));
                    msg = System.Text.RegularExpressions.Regex.Replace(msg, @"[ \t]*\r?\n[ \t]*", "\n");
                    msg = System.Text.RegularExpressions.Regex.Replace(msg, @"\n{2,}", "\n");
                    string? alarmTitle = null;
                    if (n.AppInfo?.AppUserModelId == WindowsClockWatcherService.AppUserModelId &&
                        rawText.Length > 1 && (rawText[0] == "Alarm" ||
                            rawText[0]?.StartsWith("ms-resource:AlarmButton/", StringComparison.OrdinalIgnoreCase) == true))
                    {
                        alarmTitle = UwpResourceResolver.Clean(rawText[1], "Alarm");
                    }
                    return (elements[0]!, msg.Trim(), alarmTitle);
                }
                else if (elements.Count == 1)
                {
                    string msg = elements[0]!;
                    msg = System.Text.RegularExpressions.Regex.Replace(msg, @"[ \t]*\r?\n[ \t]*", "\n");
                    msg = System.Text.RegularExpressions.Regex.Replace(msg, @"\n{2,}", "\n");
                    return (fallbackApp, msg.Trim(), null);
                }
            }
        }
        catch { }

        return (fallbackApp, "New notification received", null);
    }

    private async Task<BitmapImage?> LoadAppLogoAsync(UserNotification n)
    {
        string aumid = n.AppInfo?.AppUserModelId ?? "";
        string appId = n.AppInfo?.Id ?? "";
        string appName = UwpResourceResolver.Clean(n.AppInfo?.DisplayInfo?.DisplayName, "");
        string cacheKey = !string.IsNullOrWhiteSpace(aumid) ? aumid : (!string.IsNullOrWhiteSpace(appId) ? appId : appName);

        if (!string.IsNullOrWhiteSpace(cacheKey) && _appLogoCache.TryGetValue(cacheKey, out var cached) && cached != null)
        {
            return cached;
        }

        try
        {
            var logoRef = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64));
            if (logoRef != null)
            {
                using var ras = await logoRef.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.Position = 0;

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = ms;
                bitmap.EndInit();
                bitmap.Freeze();
                if (!string.IsNullOrWhiteSpace(cacheKey)) _appLogoCache[cacheKey] = bitmap;
                return bitmap;
            }
        }
        catch { }

        // Fallback for Win32 / Desktop apps (e.g. NVIDIA App, Chrome, Discord, etc.)
        BitmapImage? shellBitmap = await Task.Run(() =>
        {
            foreach (string id in new[] { aumid, appId }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var bmp = TryLoadShellIcon($"shell:AppsFolder\\{id}");
                if (bmp != null) return bmp;
            }

            if (!string.IsNullOrWhiteSpace(appName))
            {
                string? lnk = FindStartMenuShortcut(appName);
                if (lnk != null)
                {
                    var bmp = TryLoadShellIcon(lnk);
                    if (bmp != null) return bmp;
                }
            }

            return null;
        });

        if (shellBitmap != null && !string.IsNullOrWhiteSpace(cacheKey))
        {
            _appLogoCache[cacheKey] = shellBitmap;
        }

        return shellBitmap;
    }

    private static string? FindStartMenuShortcut(string appName)
    {
        try
        {
            var dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };

            foreach (string dir in dirs)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                var match = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories)
                    .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(appName, StringComparison.OrdinalIgnoreCase)
                                      || Path.GetFileNameWithoutExtension(f).Contains(appName, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }
        }
        catch { }
        return null;
    }

    public static BitmapImage? TryLoadShellIcon(string parsingName)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out factory);
            if (hr != 0 || factory == null) return null;

            hr = factory.GetImage(new SIZE(64, 64), SIIGBF.SIIGBF_BIGGERSIZEOK | SIIGBF.SIIGBF_ICONONLY, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(new SIZE(64, 64), SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
            }
            if (hr != 0 || hBitmap == IntPtr.Zero) return null;

            var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            ms.Position = 0;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
        public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
    }

    [Flags]
    private enum SIIGBF
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_MEMORYONLY = 0x02,
        SIIGBF_ICONONLY = 0x04,
        SIIGBF_THUMBNAILONLY = 0x08,
        SIIGBF_INCACHEONLY = 0x10
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    public async Task<bool> ControlClockAlarmAsync(IslandNotification alarm, bool snooze)
    {
        if (_listener is not { } listener || alarm.ClockAlarmTitle is not { } title) return false;

        async Task<bool> AlarmIsPresentAsync() =>
            (await listener.GetNotificationsAsync(NotificationKinds.Toast)).Any(n =>
                n.Id == alarm.Id && n.AppInfo?.AppUserModelId == WindowsClockWatcherService.AppUserModelId);

        try
        {
            if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return false;
            if (!await AlarmIsPresentAsync()) return true;

            var result = await Task.Run(() => WindowsClockAlarmActions.TryControl(alarm.AppName, title, alarm.ReceivedTime, snooze));
            if (!result.Invoked)
            {
                App.Log("Windows Clock alarm action is unavailable.");
                return false;
            }

            for (int attempt = 0; attempt < 15; attempt++)
            {
                if (!await AlarmIsPresentAsync())
                {
                    await _dispatcher.InvokeAsync(PollNotificationsAsync).Task.Unwrap();
                    if (result.OpenedCenter)
                    {
                        try { await Task.Run(WindowsClockAlarmActions.CloseNotificationCenter); }
                        catch (Exception ex) { App.Log($"Could not close Notification Center: {ex.Message}"); }
                    }
                    App.Log(snooze ? "Windows Clock accepted Snooze." : "Windows Clock accepted Dismiss.");
                    return true;
                }
                await Task.Delay(100);
            }
        }
        catch (Exception ex)
        {
            App.Log($"Windows Clock alarm action failed: {ex.Message}");
        }

        return false;
    }

    public void Dismiss(uint id)
    {
        try
        {
            _listener?.RemoveNotification(id);
        }
        catch { }
    }
}
