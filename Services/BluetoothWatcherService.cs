using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace WindowsLive.Services;

public enum BluetoothDeviceKind
{
    AudioHeadset,
    Smartphone,
    Generic
}

public class BluetoothDeviceInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = "Bluetooth device";
    public BluetoothDeviceKind DeviceKind { get; set; } = BluetoothDeviceKind.AudioHeadset;

    /// <summary>Null when Windows has no fresh battery reading for the device. The card then shows no battery.</summary>
    public int? BatteryPercent { get; set; }

    public DateTime ConnectedTime { get; set; } = DateTime.Now;
}

/// <summary>
/// Reports Bluetooth devices that become connected, using the Windows DeviceWatcher API.
/// Each connection is reported once, with its battery level when Windows exposes one.
/// </summary>
public class BluetoothWatcherService
{
    /// <summary>How long to wait for a device to publish its battery level before showing the card without one.</summary>
    private const int BatteryWaitAttempts = 6;
    private const int BatteryWaitStepMs = 450;

    /// <summary>The same device often shows up through two endpoints at once; one card covers both.</summary>
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(12);

    private static readonly Regex NoiseSuffix = new(
        @"\s*(Avrcp Transport|Hands-Free( HF| AG)?( Audio)?|Stereo|Audio)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public event Action<BluetoothDeviceInfo>? DeviceConnected;

    private DeviceWatcher? _watcher;
    private readonly HashSet<string> _knownConnectedIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _recentAnnouncements = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _announceLock = new();
    private bool _initialEnumerationCompleted = false;
    private readonly Dispatcher _dispatcher;

    public BluetoothWatcherService()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
    }

    public void Start()
    {
        try
        {
            // AQS selector for connected Bluetooth devices
            string aqs = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            string[] requestedProperties = new[]
            {
                "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2",
                "System.Devices.Aep.IsConnected",
                "System.ItemNameDisplay"
            };

            _watcher = DeviceInformation.CreateWatcher(aqs, requestedProperties, DeviceInformationKind.AssociationEndpoint);

            _watcher.Added += Watcher_Added;
            _watcher.Updated += Watcher_Updated;
            _watcher.Removed += Watcher_Removed;
            _watcher.EnumerationCompleted += (s, e) =>
            {
                _initialEnumerationCompleted = true;
                App.Log($"BluetoothWatcherService: Initial enumeration completed with {_knownConnectedIds.Count} connected devices.");
            };

            _watcher.Start();
            App.Log("BluetoothWatcherService started successfully.");
        }
        catch (Exception ex)
        {
            App.Log($"BluetoothWatcherService Start error: {ex.Message}");
        }
    }

    public void Stop()
    {
        try
        {
            if (_watcher != null)
            {
                _watcher.Stop();
                _watcher = null;
            }
        }
        catch (Exception ex)
        {
            App.Log($"BluetoothWatcherService Stop error: {ex.Message}");
        }
    }

    private void Watcher_Added(DeviceWatcher sender, DeviceInformation info)
    {
        bool wasNew = _knownConnectedIds.Add(info.Id);
        if (_initialEnumerationCompleted && wasNew)
        {
            HandleDeviceConnected(info);
        }
    }

    private void Watcher_Updated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        if (!_initialEnumerationCompleted) return;

        // Only a change to "connected" is news. A disconnect just forgets the device.
        if (update.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var isConnObj) && isConnObj is bool isConnected)
        {
            if (isConnected)
            {
                if (_knownConnectedIds.Add(update.Id))
                {
                    HandleDeviceConnected(update.Id);
                }
            }
            else
            {
                _knownConnectedIds.Remove(update.Id);
            }
        }
    }

    private void Watcher_Removed(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        _knownConnectedIds.Remove(update.Id);
    }

    public static BluetoothDeviceKind DetectDeviceKind(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return BluetoothDeviceKind.AudioHeadset;
        string lower = name.ToLowerInvariant();
        if (lower.Contains("phone") || lower.Contains("iphone") || lower.Contains("galaxy") ||
            lower.Contains("pixel") || lower.Contains("android") || lower.Contains("redmi") ||
            lower.Contains("xiaomi") || lower.Contains("oneplus") || lower.Contains("oppo") ||
            lower.Contains("vivo") || lower.Contains("realme") || lower.Contains("huawei") ||
            lower.Contains("motorola") || lower.Contains("moto") || lower.Contains("samsung"))
        {
            return BluetoothDeviceKind.Smartphone;
        }
        return BluetoothDeviceKind.AudioHeadset;
    }

    private void HandleDeviceConnected(DeviceInformation info)
    {
        string name = info.Name;
        if (string.IsNullOrWhiteSpace(name) || name.Contains("Generic Attribute", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string cleanName = CleanDeviceName(name);
        if (!ClaimAnnouncement(cleanName)) return;

        // The battery level often arrives a moment after the connection, so the read runs off the UI thread.
        string id = info.Id;
        int? fallbackBattery = ReadBatteryProperty(info);
        _ = Task.Run(() => AnnounceAsync(id, cleanName, fallbackBattery));
    }

    private async Task AnnounceAsync(string id, string name, int? fallbackBattery)
    {
        int? battery = fallbackBattery;
        for (int attempt = 0; attempt < BatteryWaitAttempts && battery is null; attempt++)
        {
            battery = BtBatteryReader.GetBattery(name);
            if (battery is null) await Task.Delay(BatteryWaitStepMs).ConfigureAwait(false);
        }

        var dev = new BluetoothDeviceInfo
        {
            Id = id,
            Name = name,
            DeviceKind = DetectDeviceKind(name),
            BatteryPercent = battery,
            ConnectedTime = DateTime.Now
        };

        App.Log($"Bluetooth device connected: Name='{dev.Name}', Kind={dev.DeviceKind}, Battery={(dev.BatteryPercent is int b ? b + "%" : "not reported")}");
        _ = _dispatcher.BeginInvoke(new Action(() => DeviceConnected?.Invoke(dev)));
    }

    private static int? ReadBatteryProperty(DeviceInformation info)
    {
        if (info.Properties.TryGetValue("{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", out var bVal))
        {
            int value = bVal switch
            {
                byte b => b,
                int i => i,
                short s => s,
                _ => -1
            };
            if (value > 0 && value <= 100) return value;
        }
        return null;
    }

    private bool ClaimAnnouncement(string name)
    {
        lock (_announceLock)
        {
            var now = DateTime.UtcNow;
            if (_recentAnnouncements.TryGetValue(name, out var last) && now - last < DuplicateWindow)
            {
                return false;
            }
            _recentAnnouncements[name] = now;
            return true;
        }
    }

    private async void HandleDeviceConnected(string deviceId)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(deviceId, new[] { "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", "System.ItemNameDisplay" });
            if (info != null)
            {
                HandleDeviceConnected(info);
            }
        }
        catch { }
    }

    /// <summary>
    /// Turns the raw Windows name into the one the user sees: "Buds T110 Hands-Free AG" becomes "Buds T110".
    /// </summary>
    internal static string CleanDeviceName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Bluetooth device";
        string cleaned = raw.Replace('’', '\'').Trim();
        string previous;
        do
        {
            previous = cleaned;
            cleaned = NoiseSuffix.Replace(cleaned, string.Empty).Trim();
        } while (cleaned != previous && cleaned.Length > 0);

        return string.IsNullOrWhiteSpace(cleaned) ? "Bluetooth device" : cleaned;
    }

    /// <summary>
    /// For instant testing / debugging: simulates a Bluetooth connection event.
    /// Pass no battery to show the card without a battery reading.
    /// </summary>
    public void SimulateConnection(string name = "Buds T110", int? battery = null)
    {
        var dev = new BluetoothDeviceInfo
        {
            Id = "simulated_" + Guid.NewGuid().ToString("N"),
            Name = name,
            DeviceKind = DetectDeviceKind(name),
            BatteryPercent = battery is int b && b > 0 && b <= 100 ? b : null,
            ConnectedTime = DateTime.Now
        };
        App.Log($"SimulateConnection: Name='{dev.Name}', Kind={dev.DeviceKind}, Battery={(dev.BatteryPercent is int v ? v + "%" : "not reported")}");
        DeviceConnected?.Invoke(dev);
    }
}

internal static class BtBatteryReader
{
    /// <summary>
    /// A reading older than this is ignored. Windows keeps the last value a headset reported, which can be days old.
    /// </summary>
    private static readonly TimeSpan MaxReadingAge = TimeSpan.FromHours(6);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
        public PROPERTYKEY(Guid guid, uint id)
        {
            fmtid = guid;
            pid = id;
        }
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceProperty(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, ref PROPERTYKEY propertyKey, out uint propertyType, IntPtr propertyBuffer, uint propertyBufferSize, out uint requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, uint property, out uint propertyRegDataType, StringBuilder propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_ALLCLASSES = 0x00000004;
    private const uint SPDRP_FRIENDLYNAME = 0x0000000C;

    private static readonly PROPERTYKEY BatteryPropertyKey = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly PROPERTYKEY BatteryTimestampKey = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 7);

    /// <summary>The battery level of the device whose name matches, or null when there is no fresh reading.</summary>
    public static int? GetBattery(string searchPattern)
    {
        try
        {
            // Scan BTHLE first (Low Energy / modern smartphones and earbuds), then BTHENUM, then BTH
            string[] enumerators = { "BTHLE", "BTHENUM", "BTH" };
            int bestBattery = -1;
            DateTime bestTime = DateTime.MinValue;

            foreach (var enumerator in enumerators)
            {
                IntPtr hDevInfo = SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
                if (hDevInfo == IntPtr.Zero || hDevInfo == (IntPtr)(-1)) continue;

                try
                {
                    var devInfoData = new SP_DEVINFO_DATA();
                    devInfoData.cbSize = (uint)Marshal.SizeOf(devInfoData);

                    uint memberIndex = 0;
                    while (SetupDiEnumDeviceInfo(hDevInfo, memberIndex, ref devInfoData))
                    {
                        memberIndex++;

                        uint dummyType, dummySize;
                        var sbName = new StringBuilder(256);
                        SetupDiGetDeviceRegistryProperty(hDevInfo, ref devInfoData, SPDRP_FRIENDLYNAME, out dummyType, sbName, (uint)sbName.Capacity, out dummySize);

                        var sbId = new StringBuilder(512);
                        SetupDiGetDeviceInstanceId(hDevInfo, ref devInfoData, sbId, (uint)sbId.Capacity, out dummySize);

                        string name = sbName.ToString();
                        string instId = sbId.ToString();

                        if (!Matches(searchPattern, name, instId))
                        {
                            continue;
                        }

                        uint propType, reqSize;
                        var key = BatteryPropertyKey;
                        SetupDiGetDeviceProperty(hDevInfo, ref devInfoData, ref key, out propType, IntPtr.Zero, 0, out reqSize, 0);
                        if (reqSize > 0)
                        {
                            IntPtr buf = Marshal.AllocHGlobal((int)reqSize);
                            try
                            {
                                uint written;
                                if (SetupDiGetDeviceProperty(hDevInfo, ref devInfoData, ref key, out propType, buf, reqSize, out written, 0))
                                {
                                    byte val = Marshal.ReadByte(buf);
                                    if (val > 0 && val <= 100)
                                    {
                                        DateTime updateTime = DateTime.MinValue;

                                        // Read timestamp (PID 7) if present
                                        var timeKey = BatteryTimestampKey;
                                        uint tPropType, tReqSize;
                                        SetupDiGetDeviceProperty(hDevInfo, ref devInfoData, ref timeKey, out tPropType, IntPtr.Zero, 0, out tReqSize, 0);
                                        if (tReqSize == 8)
                                        {
                                            IntPtr tBuf = Marshal.AllocHGlobal(8);
                                            try
                                            {
                                                uint tWritten;
                                                if (SetupDiGetDeviceProperty(hDevInfo, ref devInfoData, ref timeKey, out tPropType, tBuf, 8, out tWritten, 0))
                                                {
                                                    long ft = Marshal.ReadInt64(tBuf);
                                                    if (ft > 0)
                                                    {
                                                        updateTime = DateTime.FromFileTimeUtc(ft);
                                                    }
                                                }
                                            }
                                            finally
                                            {
                                                Marshal.FreeHGlobal(tBuf);
                                            }
                                        }

                                        // A stale reading is worse than none: skip it when the device last reported long ago.
                                        bool stale = updateTime != DateTime.MinValue && DateTime.UtcNow - updateTime > MaxReadingAge;
                                        if (stale) continue;

                                        // Choose the freshest timestamp or initial valid value
                                        if (updateTime > bestTime || bestBattery == -1)
                                        {
                                            bestBattery = val;
                                            bestTime = updateTime;
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                Marshal.FreeHGlobal(buf);
                            }
                        }
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(hDevInfo);
                }
            }

            return bestBattery > 0 ? bestBattery : null;
        }
        catch (Exception ex)
        {
            App.Log($"BtBatteryReader error: {ex.Message}");
            return null;
        }
    }

    private static bool Matches(string searchPattern, string name, string instId)
    {
        if (string.IsNullOrWhiteSpace(searchPattern)) return true;

        string normSearch = searchPattern.Replace("’", "'").Trim();
        string normName = name.Replace("’", "'").Trim();
        string normId = instId.Replace("’", "'").Trim();

        if (normName.IndexOf(normSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
            normId.IndexOf(normSearch, StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        var parts = normSearch.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts)
        {
            if (p.Length >= 3 && (normName.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  normId.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
        }

        return false;
    }
}
