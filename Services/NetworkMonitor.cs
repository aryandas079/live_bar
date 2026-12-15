using System;
using System.Net.NetworkInformation;

namespace WindowsLive.Services;

/// <summary>One sample of the connection: round-trip ping, and download and upload speeds in bytes per second.</summary>
public sealed record NetworkSample(double? PingMs, double DownBytesPerSecond, double UpBytesPerSecond, bool Connected);

/// <summary>
/// Samples the network once a second. Speeds are the change in bytes on the active adapters, which needs no
/// administrator rights. The ping goes to 1.1.1.1 every few seconds; a PC that blocks ping shows no value.
/// </summary>
public sealed class NetworkMonitor : IDisposable
{
    private const string PingTarget = "1.1.1.1";
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(3);

    private readonly object _gate = new();
    private System.Threading.Timer? _timer;
    private bool _busy;
    private long _lastReceived;
    private long _lastSent;
    private DateTime _lastTime = DateTime.MinValue;
    private DateTime _nextPing = DateTime.MinValue;
    private double? _ping;
    private NetworkSample? _current;

    public event Action? Changed;

    public NetworkSample? Current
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
            var sample = Sample();
            lock (_gate) _current = sample;
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log($"NetworkMonitor: {ex.Message}");
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    private NetworkSample Sample()
    {
        long received = 0, sent = 0;
        bool connected = false;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up) continue;
            if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var stats = adapter.GetIPv4Statistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
                connected = true;
            }
            catch
            {
                // Some virtual adapters do not report statistics.
            }
        }

        var now = DateTime.UtcNow;
        double down = 0, up = 0;
        if (_lastTime != DateTime.MinValue)
        {
            double seconds = Math.Max(0.2, (now - _lastTime).TotalSeconds);
            down = Math.Max(0, (received - _lastReceived) / seconds);
            up = Math.Max(0, (sent - _lastSent) / seconds);
        }
        _lastReceived = received;
        _lastSent = sent;
        _lastTime = now;

        if (now >= _nextPing)
        {
            _ping = MeasurePing();
            _nextPing = now + PingEvery;
        }
        return new NetworkSample(_ping, down, up, connected);
    }

    private static double? MeasurePing()
    {
        try
        {
            using var ping = new Ping();
            var reply = ping.Send(PingTarget, 1500);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch
        {
            return null;
        }
    }
}
