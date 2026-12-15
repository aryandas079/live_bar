using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace WindowsLive.Services;

/// <summary>One sample of the PC's load. A value is null when Windows does not report it.</summary>
public sealed record SystemStats(double? CpuPercent, double? GpuPercent, double RamPercent, double RamUsedGb, double RamTotalGb, double? TempC);

/// <summary>
/// Samples CPU, GPU, memory and temperature once a second. CPU and GPU come from performance counters
/// and memory from the Windows memory API, so none of it needs administrator rights. Temperature comes
/// from ACPI thermal zones: many PCs do not report it to Windows, and then it stays null.
/// </summary>
public sealed class SystemMonitor : IDisposable
{
    private readonly object _gate = new();
    private System.Threading.Timer? _timer;
    private PerformanceCounter? _cpu;
    private List<(string Engine, PerformanceCounter Counter)> _gpu = new();
    private DateTime _gpuNextRefresh = DateTime.MinValue;
    private DateTime _tempNextRead = DateTime.MinValue;
    private double? _temp;
    private bool _busy;
    private SystemStats? _current;

    public event Action? Changed;

    public SystemStats? Current
    {
        get { lock (_gate) return _current; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_timer != null) return;
            _timer = new System.Threading.Timer(_ => Tick(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Tick()
    {
        lock (_gate)
        {
            if (_busy || _timer == null) return;
            _busy = true;
        }
        try
        {
            var stats = Sample();
            lock (_gate) _current = stats;
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log($"SystemMonitor: {ex.Message}");
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    private SystemStats Sample()
    {
        _cpu ??= TryCounter("Processor", "% Processor Time", "_Total");
        double? cpu = _cpu == null ? null : Math.Clamp(_cpu.NextValue(), 0, 100);

        if (DateTime.UtcNow >= _gpuNextRefresh) RefreshGpuCounters();
        double? gpu = _gpu.Count == 0 ? null : GpuUsage();

        var (ramPercent, usedGb, totalGb) = ReadMemory();

        if (DateTime.UtcNow >= _tempNextRead)
        {
            _temp = ReadTemperature();
            _tempNextRead = DateTime.UtcNow.AddSeconds(_temp == null ? 30 : 10);
        }
        return new SystemStats(cpu, gpu, ramPercent, usedGb, totalGb, _temp);
    }

    private static PerformanceCounter? TryCounter(string category, string counter, string instance)
    {
        try { return new PerformanceCounter(category, counter, instance, readOnly: true); }
        catch { return null; }
    }

    /// <summary>GPU engine counters, one per process and engine. Refreshed every 10 seconds, since processes come and go.</summary>
    private void RefreshGpuCounters()
    {
        _gpuNextRefresh = DateTime.UtcNow.AddSeconds(10);
        foreach (var (_, counter) in _gpu) counter.Dispose();
        _gpu = new();
        try
        {
            foreach (var name in new PerformanceCounterCategory("GPU Engine").GetInstanceNames())
            {
                int at = name.LastIndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                var counter = TryCounter("GPU Engine", "Utilization Percentage", name);
                if (counter != null) _gpu.Add((name[(at + 8)..], counter));
            }
        }
        catch
        {
            // No GPU engine counters on this PC (for example, no supported GPU driver).
        }
    }

    /// <summary>Task Manager's GPU figure: the busiest engine type (3D, copy, video...), summed over processes.</summary>
    private double GpuUsage()
    {
        var totals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (engine, counter) in _gpu)
        {
            try { totals[engine] = totals.GetValueOrDefault(engine) + counter.NextValue(); }
            catch { /* the process ended since the last refresh */ }
        }
        return totals.Count == 0 ? 0 : Math.Clamp(totals.Values.Max(), 0, 100);
    }

    private static (double Percent, double UsedGb, double TotalGb) ReadMemory()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return (0, 0, 0);
        const double gib = 1024.0 * 1024 * 1024;
        return (status.dwMemoryLoad,
            (status.ullTotalPhys - status.ullAvailPhys) / gib,
            status.ullTotalPhys / gib);
    }

    /// <summary>The hottest thermal zone, in °C, or null when Windows reports none.</summary>
    private static double? ReadTemperature()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            double? hottest = null;
            foreach (ManagementObject zone in searcher.Get())
            {
                // The value is in tenths of a kelvin.
                double celsius = Convert.ToDouble(zone["CurrentTemperature"]) / 10.0 - 273.15;
                if (celsius > 0 && celsius < 150) hottest = Math.Max(hottest ?? celsius, celsius);
            }
            return hottest;
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile;
        public ulong ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
