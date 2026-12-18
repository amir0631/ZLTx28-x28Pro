using System.IO;
using System.Text.Json;
using CellPilot.Helpers;
using CellPilot.Models;

namespace CellPilot.Services;

public sealed class ProfileStoreService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();
    private readonly string _profilesFile;
    private readonly string _telemetryFile;

    private List<RadioProfile> _profiles = new();
    private Dictionary<string, PassiveTelemetryEntry> _telemetry = new(StringComparer.OrdinalIgnoreCase);

    public ProfileStoreService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _profilesFile = Path.Combine(dataDirectory, "profiles.json");
        _telemetryFile = Path.Combine(dataDirectory, "telemetry.json");
        LoadAll();
    }

    public IReadOnlyList<RadioProfile> GetProfiles()
    {
        lock (_lock) return _profiles.ToList();
    }

    public RadioProfile? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_lock) return _profiles.FirstOrDefault(p => p.Id == id);
    }

    public void UpsertProfile(RadioProfile profile)
    {
        lock (_lock)
        {
            int idx = _profiles.FindIndex(p => p.Id == profile.Id);
            if (idx >= 0) _profiles[idx] = profile;
            else _profiles.Add(profile);
            EnsureUnlockBuiltIn();
            SaveProfilesLocked();
        }
    }

    public bool DeleteProfile(string id)
    {
        lock (_lock)
        {
            var existing = _profiles.FirstOrDefault(p => p.Id == id);
            if (existing is null || existing.IsBuiltInUnlock) return false;
            _profiles.Remove(existing);
            SaveProfilesLocked();
            return true;
        }
    }

    public void RecordPassiveSample(ModemSnapshot s)
    {
        if (s.Health != ConnectionHealth.Online) return;
        string lteBands = FormatHelper.FormatBands(s.LteBand, false);
        string nrBands = FormatHelper.FormatBands(s.NrBand, true);
        string combinedBands = string.Join("+", new[] { nrBands, lteBands }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(combinedBands)) return;

        string primaryPci = FormatHelper.FirstSegment(s.Has5gSignal && !string.IsNullOrWhiteSpace(s.NrPci) ? s.NrPci : s.LtePci);
        string primaryEarfcn = FormatHelper.FirstSegment(s.Has5gSignal && !string.IsNullOrWhiteSpace(s.NrFreq) ? s.NrFreq : s.LteFreq);

        string key = $"{s.NetworkType}|{combinedBands}|{primaryPci}|{primaryEarfcn}";
        double dlMbps = (s.DownloadBytesPerSec * 8.0) / 1_000_000.0;
        double ulMbps = (s.UploadBytesPerSec * 8.0) / 1_000_000.0;
        int? rsrp = FormatHelper.ParseFirstInt(s.Has5gSignal && !string.IsNullOrWhiteSpace(s.NrRsrp) ? s.NrRsrp : s.LteRsrp);
        int? sinr = FormatHelper.ParseFirstInt(s.Has5gSignal && !string.IsNullOrWhiteSpace(s.NrSinr) ? s.NrSinr : s.LteSinr);

        lock (_lock)
        {
            if (!_telemetry.TryGetValue(key, out var entry))
            {
                entry = new PassiveTelemetryEntry
                {
                    Key = key,
                    NetworkType = s.NetworkType,
                    BandsRaw = combinedBands,
                    NrBandsRaw = nrBands,
                    PrimaryPci = primaryPci,
                    PrimaryEarfcn = primaryEarfcn
                };
                _telemetry[key] = entry;
            }

            int n = entry.SampleCount;
            entry.SampleCount = n + 1;
            if (rsrp.HasValue) entry.AvgRsrp = (entry.AvgRsrp * n + rsrp.Value) / (n + 1);
            if (sinr.HasValue) entry.AvgSinr = (entry.AvgSinr * n + sinr.Value) / (n + 1);
            if (s.PingMs.HasValue)
                entry.AvgPingMs = entry.AvgPingMs <= 0 ? s.PingMs.Value : (entry.AvgPingMs * 0.8 + s.PingMs.Value * 0.2);

            if (dlMbps > entry.PeakDownloadMbps) entry.PeakDownloadMbps = dlMbps;
            if (ulMbps > entry.PeakUploadMbps) entry.PeakUploadMbps = ulMbps;
            entry.LastSeenUtc = DateTime.UtcNow;

            // Keep top 40 most recent/relevant combos
            if (_telemetry.Count > 40)
            {
                var oldest = _telemetry.Values.OrderBy(v => v.LastSeenUtc).First();
                _telemetry.Remove(oldest.Key);
            }

            SaveTelemetryLocked();
        }
    }

    public List<PassiveTelemetryEntry> GetTopObservedCombos(int maxCount = 6)
    {
        lock (_lock)
        {
            return _telemetry.Values
                .OrderByDescending(v => v.PeakDownloadMbps * 0.6 + v.PeakUploadMbps * 0.2 + Math.Max(0, v.AvgSinr) * 1.5)
                .ThenByDescending(v => v.SampleCount)
                .Take(maxCount)
                .ToList();
        }
    }

    public RadioProfile ConvertObservedToProfile(PassiveTelemetryEntry entry, bool includePciLock)
    {
        var lteBands = FormatHelper.ParseDistinctBands(entry.BandsRaw.Replace(entry.NrBandsRaw, "", StringComparison.OrdinalIgnoreCase));
        var nrBands = FormatHelper.ParseDistinctBands(entry.NrBandsRaw);

        var profile = new RadioProfile
        {
            Name = $"{entry.BandsRaw}" + (includePciLock && !string.IsNullOrWhiteSpace(entry.PrimaryPci) ? $" (PCI {entry.PrimaryPci})" : ""),
            Icon = "📊",
            Tag = "Observed",
            NetworkMode = entry.NetworkType.Contains("5G", StringComparison.OrdinalIgnoreCase) ? "5G_4G" : "AUTO",
            LteBands = lteBands,
            NrBands = nrBands,
            LastDownloadMbps = entry.PeakDownloadMbps > 0 ? entry.PeakDownloadMbps : null,
            LastUploadMbps = entry.PeakUploadMbps > 0 ? entry.PeakUploadMbps : null,
            LastPingMs = entry.AvgPingMs > 0 ? entry.AvgPingMs : null,
            LastRsrp = entry.AvgRsrp != 0 ? (int)Math.Round(entry.AvgRsrp) : null,
            LastSinr = entry.AvgSinr != 0 ? (int)Math.Round(entry.AvgSinr) : null,
            LastTestedAt = entry.LastSeenUtc.ToLocalTime()
        };

        if (includePciLock && !string.IsNullOrWhiteSpace(entry.PrimaryEarfcn))
        {
            profile.LteCellLocks.Add(new CellLockEntry
            {
                Earfcn = entry.PrimaryEarfcn,
                Pci = entry.PrimaryPci
            });
        }

        return profile;
    }

    private void LoadAll()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_profilesFile))
                {
                    var loaded = JsonSerializer.Deserialize<List<RadioProfile>>(File.ReadAllText(_profilesFile), JsonOptions);
                    if (loaded is not null) _profiles = loaded;
                }
            }
            catch { _profiles = new(); }

            EnsureUnlockBuiltIn();

            try
            {
                if (File.Exists(_telemetryFile))
                {
                    var loaded = JsonSerializer.Deserialize<List<PassiveTelemetryEntry>>(File.ReadAllText(_telemetryFile), JsonOptions);
                    if (loaded is not null)
                        _telemetry = loaded.ToDictionary(x => x.Key, x => x, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { _telemetry = new(StringComparer.OrdinalIgnoreCase); }
        }
    }

    private void EnsureUnlockBuiltIn()
    {
        if (!_profiles.Any(p => p.IsBuiltInUnlock))
            _profiles.Insert(0, RadioProfile.CreateUnlockAll());
    }

    private void SaveProfilesLocked()
    {
        try { File.WriteAllText(_profilesFile, JsonSerializer.Serialize(_profiles, JsonOptions)); }
        catch { }
    }

    private void SaveTelemetryLocked()
    {
        try { File.WriteAllText(_telemetryFile, JsonSerializer.Serialize(_telemetry.Values.ToList(), JsonOptions)); }
        catch { }
    }
}
