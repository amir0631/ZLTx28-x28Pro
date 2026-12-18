using System.Text.Json.Serialization;

namespace CellPilot.Models;

public sealed class CellLockEntry
{
    public string Earfcn { get; set; } = string.Empty;
    public string Pci { get; set; } = string.Empty;
    public string Band { get; set; } = string.Empty; // Required for 5G NR cell locks

    public override string ToString()
    {
        string b = string.IsNullOrWhiteSpace(Band) ? "" : $"n{Band}:";
        return string.IsNullOrWhiteSpace(Pci) ? $"{b}F{Earfcn}" : $"{b}F{Earfcn}/P{Pci}";
    }
}

public sealed class RadioProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "Custom Profile";
    public string Icon { get; set; } = "⚡";
    public string Tag { get; set; } = "Custom"; // "Auto", "Download", "Upload", "Gaming", "Balanced", "Custom"
    public bool IsBuiltInUnlock { get; set; }

    /// <summary>
    /// Normalized network mode: "AUTO", "5G_4G", "4G_ONLY", "5G_SA", "5G_NSA"
    /// </summary>
    public string NetworkMode { get; set; } = "AUTO";

    public List<int> LteBands { get; set; } = new();
    public List<int> NrBands { get; set; } = new();
    public List<CellLockEntry> LteCellLocks { get; set; } = new();
    public List<CellLockEntry> NrCellLocks { get; set; } = new();

    // Benchmark / observed stats stored alongside the profile
    public double? LastDownloadMbps { get; set; }
    public double? LastUploadMbps { get; set; }
    public double? LastPingMs { get; set; }
    public int? LastRsrp { get; set; }
    public int? LastSinr { get; set; }
    public DateTime? LastTestedAt { get; set; }

    [JsonIgnore]
    public string DisplayTitle => $"{Icon} {Name}";

    public override string ToString() => DisplayTitle;

    [JsonIgnore]
    public string ConfigSummary
    {
        get
        {
            if (IsBuiltInUnlock) return "Unlock All Bands & Cells (Auto)";

            var parts = new List<string>();
            if (!string.Equals(NetworkMode, "AUTO", StringComparison.OrdinalIgnoreCase))
                parts.Add(NetworkMode.Replace('_', ' '));

            if (NrBands.Count > 0)
                parts.Add(string.Join("+", NrBands.OrderBy(b => b).Select(b => $"n{b}")));

            if (LteBands.Count > 0)
                parts.Add(string.Join("+", LteBands.OrderBy(b => b).Select(b => $"B{b}")));

            if (LteCellLocks.Count > 0)
                parts.Add("4G " + string.Join(", ", LteCellLocks.Select(c => c.ToString())));

            if (NrCellLocks.Count > 0)
                parts.Add("5G " + string.Join(", ", NrCellLocks.Select(c => c.ToString())));

            return parts.Count > 0 ? string.Join(" • ", parts) : "Auto";
        }
    }

    [JsonIgnore]
    public string BenchmarkSummary
    {
        get
        {
            if (!LastDownloadMbps.HasValue && !LastUploadMbps.HasValue && !LastPingMs.HasValue)
                return string.Empty;

            var parts = new List<string>();
            if (LastDownloadMbps.HasValue) parts.Add($"↓ {LastDownloadMbps:0.0} Mbps");
            if (LastUploadMbps.HasValue) parts.Add($"↑ {LastUploadMbps:0.0} Mbps");
            if (LastPingMs.HasValue) parts.Add($"{LastPingMs:0} ms");
            if (LastRsrp.HasValue) parts.Add($"RSRP {LastRsrp}");
            return string.Join("  •  ", parts);
        }
    }

    public static RadioProfile CreateUnlockAll() => new()
    {
        Id = "auto-unlock",
        Name = "Auto (Unlock All)",
        Icon = "🔄",
        Tag = "Auto",
        IsBuiltInUnlock = true,
        NetworkMode = "AUTO"
    };
}

public sealed class RadioLockState
{
    public string NetworkMode { get; set; } = "AUTO";
    public List<int> SupportedLteBands { get; set; } = new();
    public List<int> SupportedNrBands { get; set; } = new();

    public bool LteBandLockEnabled { get; set; }
    public List<int> LockedLteBands { get; set; } = new();

    public bool NrBandLockEnabled { get; set; }
    public List<int> LockedNrBands { get; set; } = new();

    public bool LteCellLockEnabled { get; set; }
    public List<CellLockEntry> LockedLteCells { get; set; } = new();

    public bool NrCellLockEnabled { get; set; }
    public List<CellLockEntry> LockedNrCells { get; set; } = new();

    public RadioProfile ToSnapshotProfile(string name) => new()
    {
        Name = name,
        Icon = "💾",
        Tag = "Backup",
        IsBuiltInUnlock = !LteBandLockEnabled && !NrBandLockEnabled && !LteCellLockEnabled && !NrCellLockEnabled,
        NetworkMode = NetworkMode,
        LteBands = LteBandLockEnabled ? new List<int>(LockedLteBands) : new List<int>(),
        NrBands = NrBandLockEnabled ? new List<int>(LockedNrBands) : new List<int>(),
        LteCellLocks = LteCellLockEnabled ? new List<CellLockEntry>(LockedLteCells) : new List<CellLockEntry>(),
        NrCellLocks = NrCellLockEnabled ? new List<CellLockEntry>(LockedNrCells) : new List<CellLockEntry>()
    };
}
