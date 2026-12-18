using System.Diagnostics;
using System.Net.NetworkInformation;
using CellPilot.Models;
using CellPilot.Providers;

namespace CellPilot.Services;

public sealed class ModemPollingService : IDisposable
{
    private readonly ProfileStoreService _profileStore;
    private readonly object _stateLock = new();
    private readonly Queue<int> _pingWindow = new();
    private readonly HashSet<string> _knownSmsIndexes = new();

    private IModemProvider _provider;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private AppSettings _settings = new();

    private bool _isPaused;
    private bool _isSuspendedForControl;
    private bool _forceSlowNext = true;
    private bool _smsBaselineCaptured;
    private ConnectionHealth _lastHealth = ConnectionHealth.Connecting;
    private DateTime _lastSessionExpireUtc = DateTime.MinValue;
    private DateTime _lastPassiveRecordUtc = DateTime.MinValue;
    private DateTime _suppressAlertsUntilUtc = DateTime.MinValue;

    private long? _prevRxBytes;
    private long? _prevTxBytes;
    private long _prevTimestampTicks;
    private double _peakDlBps;
    private double _peakUlBps;

    private ModemSnapshot _latest = new();

    public event Action<ModemSnapshot>? SnapshotUpdated;
    public event Action<SmsMessageInfo>? NewSmsReceived;
    public event Action<ConnectionHealth>? ConnectionHealthChanged;

    public ModemPollingService(IModemProvider provider, ProfileStoreService profileStore)
    {
        _provider = provider;
        _profileStore = profileStore;
    }

    public IModemProvider Provider => _provider;
    public bool IsPaused => _isPaused;
    public ModemSnapshot LatestSnapshot => _latest;

    public void SuppressOfflineAlertsFor(TimeSpan duration)
    {
        _suppressAlertsUntilUtc = DateTime.UtcNow + duration;
    }

    public ModemSnapshot CreateSnapshotSeed() => ClonePreserved(_latest);

    public void PublishSnapshotDirect(ModemSnapshot snapshot)
    {
        snapshot.UpdatedAt = DateTime.Now;
        _latest = snapshot;
        _lastHealth = snapshot.Health;
        SnapshotUpdated?.Invoke(snapshot);
    }

    public void MarkDegradedSilently()
    {
        var degraded = ClonePreserved(_latest);
        degraded.Health = ConnectionHealth.Degraded;
        degraded.StatusNote = string.Empty;
        degraded.DownloadBytesPerSec = 0;
        degraded.UploadBytesPerSec = 0;
        degraded.UpdatedAt = DateTime.Now;
        _latest = degraded;
        _lastHealth = ConnectionHealth.Degraded;
        SnapshotUpdated?.Invoke(degraded);
    }

    public void SwitchProvider(IModemProvider newProvider, AppSettings settings)
    {
        _provider = newProvider;
        ApplySettings(settings, reconnectNow: true);
    }

    public void ApplySettings(AppSettings settings, bool reconnectNow = false)
    {
        _settings = settings;
        _provider.Configure(settings.ModemIp, settings.Username, settings.PlainPassword);
        if (reconnectNow)
        {
            _forceSlowNext = true;
            _prevRxBytes = null;
            _prevTxBytes = null;
            _smsBaselineCaptured = false;
            _knownSmsIndexes.Clear();
        }
    }

    public void Start(AppSettings settings)
    {
        Stop();
        ApplySettings(settings, reconnectNow: true);
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = null;
    }

    public void SetPaused(bool paused)
    {
        _isPaused = paused;
        if (!paused) _forceSlowNext = true;
    }

    /// <summary>
    /// Temporarily suspends background polling while applying a radio profile or running the optimizer
    /// so HTTP requests don't contend with radio control commands.
    /// </summary>
    public void SetSuspendedForControl(bool suspended)
    {
        _isSuspendedForControl = suspended;
        if (!suspended)
        {
            _prevRxBytes = null;
            _prevTxBytes = null;
            _forceSlowNext = true;
        }
    }

    public void RequestImmediateRefresh() => _forceSlowNext = true;

    private async Task RunLoopAsync(CancellationToken ct)
    {
        DateTime lastSlowUtc = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            int fastSec = Math.Clamp(_settings.FastPollSeconds, 1, 30);
            int slowSec = Math.Clamp(_settings.SlowPollSeconds, 5, 120);

            if (_isPaused || _isSuspendedForControl || !_settings.HasCredentials)
            {
                await SafeDelayAsync(TimeSpan.FromMilliseconds(600), ct);
                continue;
            }

            var snapshot = ClonePreserved(_latest);
            bool shouldFetchSlow = _forceSlowNext || (DateTime.UtcNow - lastSlowUtc).TotalSeconds >= slowSec;
            Task<(int? ms, bool failed)> pingTask = MeasurePingAsync(_settings.PingHost, ct);

            try
            {
                await PollModemOnceAsync(snapshot, shouldFetchSlow, ct);
                if (shouldFetchSlow)
                {
                    lastSlowUtc = DateTime.UtcNow;
                    _forceSlowNext = false;
                }

                bool hasCellSignal = !string.IsNullOrWhiteSpace(snapshot.LteBand)
                    || !string.IsNullOrWhiteSpace(snapshot.NrBand)
                    || snapshot.SignalBars > 0;
                snapshot.Health = hasCellSignal ? ConnectionHealth.Online : ConnectionHealth.Degraded;
                snapshot.StatusNote = string.Empty;
            }
            catch (SessionExpiredException)
            {
                bool rapidReExpire = (DateTime.UtcNow - _lastSessionExpireUtc).TotalSeconds < 12;
                _lastSessionExpireUtc = DateTime.UtcNow;

                if (rapidReExpire)
                {
                    snapshot.Health = ConnectionHealth.SessionConflict;
                    snapshot.StatusNote = "Session active in browser";
                    await ApplyPingAndPublishAsync(snapshot, pingTask);
                    await SafeDelayAsync(TimeSpan.FromSeconds(10), ct);
                    continue;
                }

                try
                {
                    await _provider.LoginAsync(ct);
                    await PollModemOnceAsync(snapshot, shouldFetchSlow, ct);
                    if (shouldFetchSlow)
                    {
                        lastSlowUtc = DateTime.UtcNow;
                        _forceSlowNext = false;
                    }
                    bool hasCellSignal = !string.IsNullOrWhiteSpace(snapshot.LteBand)
                        || !string.IsNullOrWhiteSpace(snapshot.NrBand)
                        || snapshot.SignalBars > 0;
                    snapshot.Health = hasCellSignal ? ConnectionHealth.Online : ConnectionHealth.Degraded;
                    snapshot.StatusNote = string.Empty;
                }
                catch (Exception ex)
                {
                    if (DateTime.UtcNow < _suppressAlertsUntilUtc)
                    {
                        snapshot.Health = ConnectionHealth.Degraded;
                        snapshot.StatusNote = string.Empty;
                    }
                    else
                    {
                        snapshot.Health = ConnectionHealth.Offline;
                        snapshot.StatusNote = ex.Message;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (DateTime.UtcNow < _suppressAlertsUntilUtc)
                {
                    snapshot.Health = ConnectionHealth.Degraded;
                    snapshot.StatusNote = string.Empty;
                }
                else
                {
                    snapshot.Health = ConnectionHealth.Offline;
                    snapshot.StatusNote = ex.Message;
                }
                snapshot.DownloadBytesPerSec = 0;
                snapshot.UploadBytesPerSec = 0;
                _prevRxBytes = null;
                _prevTxBytes = null;
            }

            await ApplyPingAndPublishAsync(snapshot, pingTask);
            await SafeDelayAsync(TimeSpan.FromSeconds(fastSec), ct);
        }
    }

    private async Task PollModemOnceAsync(ModemSnapshot snapshot, bool fetchSlow, CancellationToken ct)
    {
        var (rx, tx) = await _provider.PopulateFastMetricsAsync(snapshot, ct);

        long nowTicks = Stopwatch.GetTimestamp();
        if (_prevRxBytes.HasValue && _prevTxBytes.HasValue && _prevTimestampTicks > 0)
        {
            double elapsedSec = (nowTicks - _prevTimestampTicks) / (double)Stopwatch.Frequency;
            if (elapsedSec > 0.15)
            {
                long drx = rx >= _prevRxBytes.Value ? rx - _prevRxBytes.Value : 0;
                long dtx = tx >= _prevTxBytes.Value ? tx - _prevTxBytes.Value : 0;

                double dl = drx / elapsedSec;
                double ul = dtx / elapsedSec;

                snapshot.DownloadBytesPerSec = dl;
                snapshot.UploadBytesPerSec = ul;

                if (dl > _peakDlBps) _peakDlBps = dl;
                if (ul > _peakUlBps) _peakUlBps = ul;
                snapshot.PeakDownloadBytesPerSec = _peakDlBps;
                snapshot.PeakUploadBytesPerSec = _peakUlBps;
            }
        }

        _prevRxBytes = rx;
        _prevTxBytes = tx;
        _prevTimestampTicks = nowTicks;

        if (fetchSlow)
        {
            await _provider.PopulateSlowMetricsAsync(snapshot, ct);
            CheckForNewSms(snapshot);
        }
    }

    private void CheckForNewSms(ModemSnapshot snapshot)
    {
        if (!_smsBaselineCaptured)
        {
            foreach (var msg in snapshot.Messages) _knownSmsIndexes.Add(msg.Index);
            _smsBaselineCaptured = true;
            return;
        }

        foreach (var msg in snapshot.Messages)
        {
            if (_knownSmsIndexes.Add(msg.Index) && msg.IsUnread)
                NewSmsReceived?.Invoke(msg);
        }
    }

    private async Task ApplyPingAndPublishAsync(ModemSnapshot snapshot, Task<(int? ms, bool failed)> pingTask)
    {
        try
        {
            var (ms, failed) = await pingTask;
            snapshot.PingMs = ms;
            snapshot.PingFailed = failed;

            if (ms.HasValue)
            {
                lock (_stateLock)
                {
                    _pingWindow.Enqueue(ms.Value);
                    while (_pingWindow.Count > 30) _pingWindow.Dequeue();
                    snapshot.MinPingMs = _pingWindow.Min();
                    snapshot.AvgPingMs = _pingWindow.Average();
                }
            }
        }
        catch { snapshot.PingFailed = true; }

        snapshot.UpdatedAt = DateTime.Now;
        _latest = snapshot;

        // Passive telemetry learning (silently logs RF band/PCI performance every ~20s or on high speed burst)
        bool highSpeedBurst = (snapshot.DownloadBytesPerSec * 8.0) > 10_000_000.0;
        if (snapshot.Health == ConnectionHealth.Online &&
            (highSpeedBurst || (DateTime.UtcNow - _lastPassiveRecordUtc).TotalSeconds >= 20))
        {
            _lastPassiveRecordUtc = DateTime.UtcNow;
            _profileStore.RecordPassiveSample(snapshot);
        }

        bool alertsSuppressed = DateTime.UtcNow < _suppressAlertsUntilUtc;
        if (!alertsSuppressed && _lastHealth != snapshot.Health && _lastHealth != ConnectionHealth.Connecting)
            ConnectionHealthChanged?.Invoke(snapshot.Health);

        _lastHealth = snapshot.Health;
        SnapshotUpdated?.Invoke(snapshot);
    }

    private static async Task<(int? ms, bool failed)> MeasurePingAsync(string host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host)) return (null, false);
        string target = host.Trim();

        // 1) Try standard ICMP Echo first (fastest when not blocked by VPN)
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(target, 1100);
            if (reply.Status == IPStatus.Success)
                return ((int)reply.RoundtripTime, false);
        }
        catch { }

        // 2) VPN-safe fallback: measure TCP handshake RTT (works through TUN / V2Ray / Clash / WireGuard / OpenVPN)
        int? tcpMs = await MeasureTcpRttAsync(target, 443, 1800, ct)
                  ?? await MeasureTcpRttAsync(target, 53, 1500, ct)
                  ?? await MeasureTcpRttAsync(target, 80, 1500, ct);

        // If custom PingHost doesn't accept TCP (e.g. ICMP-only host) while VPN blocks ICMP, probe Cloudflare/Google 443
        if (!tcpMs.HasValue && !string.Equals(target, "1.1.1.1", StringComparison.OrdinalIgnoreCase))
            tcpMs = await MeasureTcpRttAsync("1.1.1.1", 443, 1500, ct);
        if (!tcpMs.HasValue && !string.Equals(target, "8.8.8.8", StringComparison.OrdinalIgnoreCase))
            tcpMs = await MeasureTcpRttAsync("8.8.8.8", 443, 1500, ct);

        return tcpMs.HasValue ? (tcpMs.Value, false) : (null, true);
    }

    private static async Task<int?> MeasureTcpRttAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(host, port, timeoutCts.Token);
            sw.Stop();
            return Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds));
        }
        catch
        {
            return null;
        }
    }

    private static ModemSnapshot ClonePreserved(ModemSnapshot src) => new()
    {
        OperatorName = src.OperatorName,
        NetworkType = src.NetworkType,
        Plmn = src.Plmn,
        ApnName = src.ApnName,
        SignalBars = src.SignalBars,
        LockState = src.LockState,
        WanIp = src.WanIp,
        WanIpv6 = src.WanIpv6,
        WanGateway = src.WanGateway,
        WanDns1 = src.WanDns1,
        WanDns2 = src.WanDns2,
        LanIp = src.LanIp,
        UptimeSeconds = src.UptimeSeconds,
        DialTimeSeconds = src.DialTimeSeconds,
        Devices = src.Devices,
        SmsTotal = src.SmsTotal,
        SmsUnread = src.SmsUnread,
        SmsInboxFull = src.SmsInboxFull,
        Messages = src.Messages,
        TemperatureC = src.TemperatureC,
        CpuLoad = src.CpuLoad,
        CpuUsage = src.CpuUsage,
        MemoryTotalMb = src.MemoryTotalMb,
        MemoryUsedMb = src.MemoryUsedMb,
        MemoryUsedPercent = src.MemoryUsedPercent,
        FlashTotalMb = src.FlashTotalMb,
        FlashAvailableMb = src.FlashAvailableMb,
        FlashUsedPercent = src.FlashUsedPercent,
        DeviceModel = src.DeviceModel,
        HardwareVersion = src.HardwareVersion,
        FirmwareVersion = src.FirmwareVersion,
        ModuleType = src.ModuleType,
        OsVersion = src.OsVersion,
        Wifi24gEnabled = src.Wifi24gEnabled,
        Wifi5gEnabled = src.Wifi5gEnabled,
        PeakDownloadBytesPerSec = src.PeakDownloadBytesPerSec,
        PeakUploadBytesPerSec = src.PeakUploadBytesPerSec,
        MinPingMs = src.MinPingMs,
        AvgPingMs = src.AvgPingMs
    };

    private static async Task SafeDelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, ct); }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => Stop();
}
