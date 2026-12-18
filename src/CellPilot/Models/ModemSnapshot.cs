namespace CellPilot.Models;

public enum ConnectionHealth
{
    Connecting,
    Online,
    Degraded,
    SessionConflict,
    Offline
}

public sealed class ConnectedDeviceInfo
{
    public string Hostname { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string ConnectionType { get; set; } = "LAN";
    public string Ssid { get; set; } = string.Empty;
    public string RssiDbm { get; set; } = string.Empty;
    public string TxRateMbps { get; set; } = string.Empty;
    public string RxRateMbps { get; set; } = string.Empty;
    public bool IsBlocked { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Hostname) ? MacAddress : Hostname;
    public string SignalSummary => string.IsNullOrWhiteSpace(RssiDbm)
        ? ConnectionType
        : $"{ConnectionType} • {RssiDbm} dBm" + (string.IsNullOrWhiteSpace(TxRateMbps) ? "" : $" • {TxRateMbps} Mbps");
}

public sealed class SmsMessageInfo
{
    public string Index { get; set; } = string.Empty;
    public bool IsUnread { get; set; }
    public string Sender { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
}

public sealed class ModemSnapshot
{
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public ConnectionHealth Health { get; set; } = ConnectionHealth.Connecting;
    public string StatusNote { get; set; } = string.Empty;

    // Network & Signal (4G LTE)
    public string OperatorName { get; set; } = "—";
    public string NetworkType { get; set; } = "—";
    public string Plmn { get; set; } = "—";
    public string ApnName { get; set; } = "—";
    public int SignalBars { get; set; }

    public string LteBand { get; set; } = string.Empty;
    public string LteBandwidth { get; set; } = string.Empty;
    public string LteRsrp { get; set; } = string.Empty;
    public string LteRsrq { get; set; } = string.Empty;
    public string LteRssi { get; set; } = string.Empty;
    public string LteSinr { get; set; } = string.Empty;
    public string LtePci { get; set; } = string.Empty;
    public string LteFreq { get; set; } = string.Empty;
    public string LteEnbId { get; set; } = string.Empty;
    public string LteCellId { get; set; } = string.Empty;
    public string LteCqi { get; set; } = string.Empty;
    public string LteDlMcs { get; set; } = string.Empty;
    public string LteUlMcs { get; set; } = string.Empty;
    public string LteMaxDlQam { get; set; } = string.Empty;
    public string LteMaxUlQam { get; set; } = string.Empty;
    public string LteRank { get; set; } = string.Empty;
    public string LteBler { get; set; } = string.Empty;
    public string LteTac { get; set; } = string.Empty;

    // Network & Signal (5G NR)
    public string NrBand { get; set; } = string.Empty;
    public string NrBandwidth { get; set; } = string.Empty;
    public string NrRsrp { get; set; } = string.Empty;
    public string NrRsrq { get; set; } = string.Empty;
    public string NrRssi { get; set; } = string.Empty;
    public string NrSinr { get; set; } = string.Empty;
    public string NrPci { get; set; } = string.Empty;
    public string NrFreq { get; set; } = string.Empty;
    public string NrCellId { get; set; } = string.Empty;
    public string NrMaxDlQam { get; set; } = string.Empty;
    public string NrMaxUlQam { get; set; } = string.Empty;
    public string NrRank { get; set; } = string.Empty;

    public bool Has5gSignal =>
        !string.IsNullOrWhiteSpace(NrRsrp) ||
        !string.IsNullOrWhiteSpace(NrBand) ||
        NetworkType.Contains("5G", StringComparison.OrdinalIgnoreCase);

    // Current Modem Lock State (populated during slow poll)
    public RadioLockState? LockState { get; set; }

    // Speed & Traffic
    public double DownloadBytesPerSec { get; set; }
    public double UploadBytesPerSec { get; set; }
    public double PeakDownloadBytesPerSec { get; set; }
    public double PeakUploadBytesPerSec { get; set; }
    public long SessionRxBytes { get; set; }
    public long SessionTxBytes { get; set; }
    public double SessionDownloadMb { get; set; }
    public double SessionUploadMb { get; set; }
    public double MonthlyTotalMb { get; set; }

    // Connection & IP & Ping
    public string WanIp { get; set; } = "—";
    public string WanIpv6 { get; set; } = string.Empty;
    public string WanGateway { get; set; } = "—";
    public string WanDns1 { get; set; } = "—";
    public string WanDns2 { get; set; } = string.Empty;
    public string LanIp { get; set; } = "—";
    public long UptimeSeconds { get; set; }
    public long DialTimeSeconds { get; set; }

    public int? PingMs { get; set; }
    public int? MinPingMs { get; set; }
    public double? AvgPingMs { get; set; }
    public bool PingFailed { get; set; }

    // Devices
    public List<ConnectedDeviceInfo> Devices { get; set; } = new();

    // SMS
    public int SmsTotal { get; set; }
    public int SmsUnread { get; set; }
    public bool SmsInboxFull { get; set; }
    public List<SmsMessageInfo> Messages { get; set; } = new();

    // Hardware & System
    public int? TemperatureC { get; set; }
    public string CpuLoad { get; set; } = "—";
    public string CpuUsage { get; set; } = string.Empty;
    public double MemoryTotalMb { get; set; }
    public double MemoryUsedMb { get; set; }
    public double MemoryUsedPercent { get; set; }
    public double FlashTotalMb { get; set; }
    public double FlashAvailableMb { get; set; }
    public double FlashUsedPercent { get; set; }
    public string DeviceModel { get; set; } = "—";
    public string HardwareVersion { get; set; } = "—";
    public string FirmwareVersion { get; set; } = "—";
    public string ModuleType { get; set; } = "—";
    public string OsVersion { get; set; } = "—";
    public bool Wifi24gEnabled { get; set; }
    public bool Wifi5gEnabled { get; set; }
}
