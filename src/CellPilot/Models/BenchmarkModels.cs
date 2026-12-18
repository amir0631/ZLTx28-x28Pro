namespace CellPilot.Models;

public sealed class ScannedCell
{
    public bool Is5g { get; set; }
    public string Pci { get; set; } = string.Empty;
    public string Earfcn { get; set; } = string.Empty;
    public int? Rsrp { get; set; }
    public string CellId { get; set; } = string.Empty;
    public string Band { get; set; } = string.Empty;

    public string TechLabel => Is5g ? "5G NR" : "4G LTE";
    public string DisplaySummary =>
        $"{TechLabel} • EARFCN {Earfcn} • PCI {Pci} • RSRP {(Rsrp.HasValue ? Rsrp + " dBm" : "—")}";
}

public sealed class SpeedTestResult
{
    public bool Success { get; set; }
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double? PingMs { get; set; }
    public double? JitterMs { get; set; }
    public double BytesTransferredMb { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public sealed class BenchmarkCandidateResult
{
    public RadioProfile CandidateProfile { get; set; } = new();
    public string Label { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending"; // "OK", "No Signal", "Timeout", "Error"
    public bool Succeeded { get; set; }

    public string RegisteredNetwork { get; set; } = "—";
    public string RegisteredBands { get; set; } = "—";
    public string RegisteredPci { get; set; } = "—";
    public string RegisteredEarfcn { get; set; } = "—";
    public int? Rsrp { get; set; }
    public int? Sinr { get; set; }

    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double? PingMs { get; set; }
    public double BalancedScore { get; set; }

    public string DownloadText => Succeeded ? $"{DownloadMbps:0.0} Mbps" : Status;
    public string UploadText => Succeeded ? $"{UploadMbps:0.0} Mbps" : "—";
    public string PingText => PingMs.HasValue ? $"{PingMs:0} ms" : "—";
    public string SignalText => Rsrp.HasValue ? $"{Rsrp} dBm / {(Sinr.HasValue ? Sinr + " dB" : "—")}" : "—";
}

public sealed class BenchmarkProgress
{
    public int CurrentStep { get; set; }
    public int TotalSteps { get; set; }
    public string Phase { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public double Percent => TotalSteps > 0 ? Math.Clamp((CurrentStep * 100.0) / TotalSteps, 0, 100) : 0;
}

public sealed class PassiveTelemetryEntry
{
    public string Key { get; set; } = string.Empty; // "{NetType}|{Bands}|{PrimaryPci}|{PrimaryEarfcn}"
    public string NetworkType { get; set; } = string.Empty;
    public string BandsRaw { get; set; } = string.Empty;
    public string NrBandsRaw { get; set; } = string.Empty;
    public string PrimaryPci { get; set; } = string.Empty;
    public string PrimaryEarfcn { get; set; } = string.Empty;

    public int SampleCount { get; set; }
    public double AvgRsrp { get; set; }
    public double AvgSinr { get; set; }
    public double AvgPingMs { get; set; }
    public double PeakDownloadMbps { get; set; }
    public double PeakUploadMbps { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    public string DisplayTitle =>
        $"{NetworkType} • {(string.IsNullOrWhiteSpace(BandsRaw) ? "Auto" : BandsRaw)}" +
        (string.IsNullOrWhiteSpace(PrimaryPci) ? "" : $" (PCI {PrimaryPci})");

    public string MetricsSummary =>
        $"Peak ↓{PeakDownloadMbps:0.0} / ↑{PeakUploadMbps:0.0} Mbps • {(AvgPingMs > 0 ? $"{AvgPingMs:0}ms • " : "")}RSRP {AvgRsrp:0} • {SampleCount}×";
}
