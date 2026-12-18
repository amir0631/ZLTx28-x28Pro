using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.Providers;

namespace CellPilot.Services;

public sealed class OptimizerOptions
{
    public bool TestIndividualLteBands { get; set; } = true;
    public bool TestAutoCaCombos { get; set; } = true;
    public bool Test5gCombos { get; set; } = true;
    public bool ScanAndTestTopCells { get; set; } = false;
    public int SpeedTestSeconds { get; set; } = 4;
    public List<int>? SpecificLteBands { get; set; }
    public List<int>? SpecificNrBands { get; set; }
}

public sealed class OptimizerRunOutput
{
    public List<BenchmarkCandidateResult> AllResults { get; set; } = new();
    public List<RadioProfile> SuggestedProfiles { get; set; } = new();
    public List<ScannedCell> ScannedCells { get; set; } = new();
    public RadioProfile? BackupProfile { get; set; }
    public bool WasCancelled { get; set; }
}

/// <summary>
/// Orchestrates safe, automated RF benchmarking across Bands, Carrier Aggregation combos,
/// and scanned PCI/EARFCN cells, ranking results and generating suggested profiles.
/// Includes automatic rollback to the user's previous working modem state on cancel or completion.
/// </summary>
public sealed class RadioOptimizerService
{
    // High-value regional 4G & 5G bands tested first when auto-selecting
    private static readonly int[] PriorityLteBands = { 3, 7, 1, 42, 40, 41, 38, 20, 28, 8, 5 };
    private static readonly int[] PriorityNrBands = { 78, 77, 41, 1, 3, 28 };

    private readonly IModemProvider _provider;
    private readonly SpeedTestService _speedTest;

    public RadioOptimizerService(IModemProvider provider, SpeedTestService speedTest)
    {
        _provider = provider;
        _speedTest = speedTest;
    }

    public async Task<OptimizerRunOutput> RunOptimizationAsync(
        AppSettings settings,
        OptimizerOptions options,
        IProgress<BenchmarkProgress>? progress,
        Action<BenchmarkCandidateResult>? onCandidateCompleted,
        CancellationToken ct)
    {
        if (_provider is not IRadioControlProvider radio)
            throw new NotSupportedException("Selected modem provider does not support radio band/cell control.");

        var output = new OptimizerRunOutput();
        RadioLockState? initialLockState = null;

        try
        {
            // Step 0: Snapshot current radio lock state for automatic rollback safety net
            progress?.Report(new BenchmarkProgress { CurrentStep = 0, TotalSteps = 10, Phase = "Backup", Detail = "Reading current modem radio lock state..." });
            initialLockState = await radio.GetLockStateAsync(ct);
            output.BackupProfile = initialLockState.ToSnapshotProfile("Previous Modem State");

            // Step 1: Optional nearby cell scan (PCI + EARFCN)
            if (options.ScanAndTestTopCells &&
                _provider.Descriptor.Capabilities.HasFlag(ModemCapabilities.CellScan))
            {
                progress?.Report(new BenchmarkProgress { CurrentStep = 1, TotalSteps = 10, Phase = "Cell Scan", Detail = "Scanning nearby 4G/5G towers (PCI & EARFCN — may take 20–40s)..." });
                try
                {
                    output.ScannedCells = await radio.ScanCellsAsync(ct);
                }
                catch (OperationCanceledException) { throw; }
                catch { /* Continue with band tests even if scan is busy */ }
            }

            // Step 2: Build initial candidate list (Baseline Auto + Individual 4G bands + 5G NR)
            var candidates = new List<RadioProfile>
            {
                RadioProfile.CreateUnlockAll()
            };

            List<int> supportedLte = initialLockState.SupportedLteBands;
            List<int> supportedNr = initialLockState.SupportedNrBands;

            List<int> lteToTest = options.SpecificLteBands is { Count: > 0 }
                ? options.SpecificLteBands.Where(b => supportedLte.Count == 0 || supportedLte.Contains(b)).Distinct().ToList()
                : PriorityLteBands.Where(b => supportedLte.Contains(b)).Take(7).ToList();

            if (options.TestIndividualLteBands)
            {
                foreach (int band in lteToTest)
                {
                    candidates.Add(new RadioProfile
                    {
                        Name = $"LTE B{band}",
                        Icon = "📶",
                        Tag = "SingleBand",
                        NetworkMode = "4G_ONLY",
                        LteBands = new List<int> { band }
                    });
                }
            }

            if (options.Test5gCombos && supportedNr.Count > 0)
            {
                List<int> nrToTest = options.SpecificNrBands is { Count: > 0 }
                    ? options.SpecificNrBands.Where(b => supportedNr.Contains(b)).Distinct().ToList()
                    : PriorityNrBands.Where(b => supportedNr.Contains(b)).Take(2).ToList();

                foreach (int nrBand in nrToTest)
                {
                    candidates.Add(new RadioProfile
                    {
                        Name = $"5G n{nrBand} + 4G Auto",
                        Icon = "⚡",
                        Tag = "5G",
                        NetworkMode = "5G_4G",
                        NrBands = new List<int> { nrBand }
                    });
                }
            }

            // Add top 3 scanned 4G (EARFCN, PCI) cells if scan succeeded
            if (options.ScanAndTestTopCells && output.ScannedCells.Count > 0)
            {
                foreach (var cell in output.ScannedCells.Where(c => !c.Is5g).Take(3))
                {
                    candidates.Add(new RadioProfile
                    {
                        Name = $"Cell PCI {cell.Pci} (F{cell.Earfcn})",
                        Icon = "📡",
                        Tag = "CellLock",
                        NetworkMode = "4G_ONLY",
                        LteCellLocks = new List<CellLockEntry>
                        {
                            new() { Earfcn = cell.Earfcn, Pci = cell.Pci }
                        }
                    });
                }
            }

            int estimatedTotal = candidates.Count + (options.TestAutoCaCombos ? 2 : 0);
            int step = 0;

            // Step 3: Benchmark base candidates
            var singleBandWinners = new List<(int Band, double DlMbps)>();
            foreach (var cand in candidates)
            {
                ct.ThrowIfCancellationRequested();
                step++;
                var res = await BenchmarkSingleCandidateAsync(radio, cand, settings, options.SpeedTestSeconds, step, estimatedTotal, progress, ct);
                output.AllResults.Add(res);
                onCandidateCompleted?.Invoke(res);

                if (res.Succeeded && cand.Tag == "SingleBand" && cand.LteBands.Count == 1)
                {
                    singleBandWinners.Add((cand.LteBands[0], res.DownloadMbps));
                }
            }

            // Step 4: Automatically synthesize & test Top-2 and Top-3 Carrier Aggregation combos!
            if (options.TestAutoCaCombos && singleBandWinners.Count >= 2)
            {
                var orderedBands = singleBandWinners.OrderByDescending(x => x.DlMbps).Select(x => x.Band).ToList();
                var caCandidates = new List<RadioProfile>();

                var top2 = orderedBands.Take(2).OrderBy(b => b).ToList();
                caCandidates.Add(new RadioProfile
                {
                    Name = "CA " + string.Join("+", top2.Select(b => $"B{b}")),
                    Icon = "🚀",
                    Tag = "CA",
                    NetworkMode = "5G_4G",
                    LteBands = top2
                });

                if (orderedBands.Count >= 3)
                {
                    var top3 = orderedBands.Take(3).OrderBy(b => b).ToList();
                    caCandidates.Add(new RadioProfile
                    {
                        Name = "CA " + string.Join("+", top3.Select(b => $"B{b}")),
                        Icon = "🚀",
                        Tag = "CA",
                        NetworkMode = "5G_4G",
                        LteBands = top3
                    });
                }

                if (orderedBands.Count >= 4)
                {
                    var top4 = orderedBands.Take(4).OrderBy(b => b).ToList();
                    caCandidates.Add(new RadioProfile
                    {
                        Name = "CA " + string.Join("+", top4.Select(b => $"B{b}")),
                        Icon = "🔥",
                        Tag = "CA",
                        NetworkMode = "5G_4G",
                        LteBands = top4
                    });
                }

                estimatedTotal = step + caCandidates.Count;
                foreach (var ca in caCandidates)
                {
                    ct.ThrowIfCancellationRequested();
                    step++;
                    var res = await BenchmarkSingleCandidateAsync(radio, ca, settings, options.SpeedTestSeconds, step, estimatedTotal, progress, ct);
                    output.AllResults.Add(res);
                    onCandidateCompleted?.Invoke(res);
                }
            }

            // Step 5: Compute balanced scores & generate suggested profiles
            ScoreAndBuildSuggestions(output);

            progress?.Report(new BenchmarkProgress
            {
                CurrentStep = estimatedTotal,
                TotalSteps = estimatedTotal,
                Phase = "Complete",
                Detail = "Benchmark finished! Restoring previous radio state until you choose a profile..."
            });
        }
        catch (OperationCanceledException)
        {
            output.WasCancelled = true;
            progress?.Report(new BenchmarkProgress { CurrentStep = 1, TotalSteps = 1, Phase = "Cancelled", Detail = "Restoring previous modem configuration..." });
        }
        finally
        {
            // SAFETY NET: Always restore the previous modem configuration so the user is never left on a dead/test band
            if (output.BackupProfile is not null)
            {
                try
                {
                    using var restoreCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await radio.ApplyProfileAsync(output.BackupProfile, restoreCts.Token);
                }
                catch { }
            }
        }

        return output;
    }

    private async Task<BenchmarkCandidateResult> BenchmarkSingleCandidateAsync(
        IRadioControlProvider radio,
        RadioProfile candidate,
        AppSettings settings,
        int speedDurationSec,
        int step,
        int totalSteps,
        IProgress<BenchmarkProgress>? progress,
        CancellationToken ct)
    {
        var result = new BenchmarkCandidateResult
        {
            CandidateProfile = candidate,
            Label = candidate.Name
        };

        try
        {
            progress?.Report(new BenchmarkProgress
            {
                CurrentStep = step,
                TotalSteps = totalSteps,
                Phase = $"Applying {candidate.Name}",
                Detail = $"Locking modem to {candidate.ConfigSummary}..."
            });

            await radio.ApplyProfileAsync(candidate, ct);

            // Wait for cellular registration (up to 18s)
            progress?.Report(new BenchmarkProgress
            {
                CurrentStep = step,
                TotalSteps = totalSteps,
                Phase = $"Registering {candidate.Name}",
                Detail = "Waiting for tower lock & cellular registration..."
            });

            var registered = await WaitForRegistrationAsync(TimeSpan.FromSeconds(18), ct);
            if (registered is null)
            {
                result.Status = "No Signal";
                result.Succeeded = false;
                return result;
            }

            result.RegisteredNetwork = registered.NetworkType;
            result.RegisteredBands = string.Join("+", new[]
            {
                FormatHelper.FormatBands(registered.NrBand, true),
                FormatHelper.FormatBands(registered.LteBand, false)
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
            result.RegisteredPci = registered.Has5gSignal && !string.IsNullOrWhiteSpace(registered.NrPci) ? registered.NrPci : registered.LtePci;
            result.RegisteredEarfcn = registered.Has5gSignal && !string.IsNullOrWhiteSpace(registered.NrFreq) ? registered.NrFreq : registered.LteFreq;
            result.Rsrp = FormatHelper.ParseFirstInt(registered.Has5gSignal && !string.IsNullOrWhiteSpace(registered.NrRsrp) ? registered.NrRsrp : registered.LteRsrp);
            result.Sinr = FormatHelper.ParseFirstInt(registered.Has5gSignal && !string.IsNullOrWhiteSpace(registered.NrSinr) ? registered.NrSinr : registered.LteSinr);

            // Brief settle pause before speed test
            await Task.Delay(1500, ct);

            progress?.Report(new BenchmarkProgress
            {
                CurrentStep = step,
                TotalSteps = totalSteps,
                Phase = $"Speedtest {candidate.Name}",
                Detail = $"Testing Download / Upload / Ping ({result.RegisteredBands}, RSRP {result.Rsrp})..."
            });

            var speed = await _speedTest.RunBenchmarkAsync(
                settings.SpeedTestDownloadUrl,
                settings.SpeedTestUploadUrl,
                settings.PingHost,
                speedDurationSec,
                ct);

            result.DownloadMbps = speed.DownloadMbps;
            result.UploadMbps = speed.UploadMbps;
            result.PingMs = speed.PingMs;
            result.Succeeded = speed.Success;
            result.Status = speed.Success ? "OK" : (string.IsNullOrWhiteSpace(speed.ErrorMessage) ? "No Internet" : "Error");

            // Stamp metrics onto candidate profile copy
            candidate.LastDownloadMbps = speed.DownloadMbps;
            candidate.LastUploadMbps = speed.UploadMbps;
            candidate.LastPingMs = speed.PingMs;
            candidate.LastRsrp = result.Rsrp;
            candidate.LastSinr = result.Sinr;
            candidate.LastTestedAt = DateTime.Now;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            result.Status = "Error";
            result.Succeeded = false;
            System.Diagnostics.Debug.WriteLine($"Candidate {candidate.Name} failed: {ex.Message}");
        }

        return result;
    }

    private async Task<ModemSnapshot?> WaitForRegistrationAsync(TimeSpan maxWait, CancellationToken ct)
    {
        // Initial delay so modem drops old cell and starts re-registering
        await Task.Delay(2500, ct);

        DateTime deadline = DateTime.UtcNow + maxWait;
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            try
            {
                var snap = new ModemSnapshot();
                await _provider.PopulateFastMetricsAsync(snap, ct);

                int? rsrp = FormatHelper.ParseFirstInt(snap.Has5gSignal && !string.IsNullOrWhiteSpace(snap.NrRsrp) ? snap.NrRsrp : snap.LteRsrp);
                bool hasBand = !string.IsNullOrWhiteSpace(snap.LteBand) || !string.IsNullOrWhiteSpace(snap.NrBand);

                if (rsrp.HasValue && rsrp.Value > -135 && hasBand)
                    return snap;
            }
            catch (SessionExpiredException)
            {
                try { await _provider.LoginAsync(ct); } catch { }
            }
            catch { }

            await Task.Delay(1500, ct);
        }

        return null;
    }

    private static void ScoreAndBuildSuggestions(OptimizerRunOutput output)
    {
        var valid = output.AllResults.Where(r => r.Succeeded).ToList();
        if (valid.Count == 0) return;

        double maxDl = Math.Max(1.0, valid.Max(r => r.DownloadMbps));
        double maxUl = Math.Max(1.0, valid.Max(r => r.UploadMbps));
        double minPing = Math.Max(1.0, valid.Where(r => r.PingMs.HasValue).Select(r => r.PingMs!.Value).DefaultIfEmpty(50).Min());

        foreach (var r in valid)
        {
            double dlNorm = r.DownloadMbps / maxDl;
            double ulNorm = r.UploadMbps / maxUl;
            double pingNorm = r.PingMs.HasValue && r.PingMs.Value > 0 ? Math.Min(1.0, minPing / r.PingMs.Value) : 0.4;
            r.BalancedScore = Math.Round((dlNorm * 0.50 + ulNorm * 0.25 + pingNorm * 0.25) * 100.0, 1);
        }

        var usedIds = new HashSet<string>();

        void AddSuggestion(BenchmarkCandidateResult winner, string title, string icon, string tag)
        {
            var clone = CloneWithLabel(winner.CandidateProfile, title, icon, tag);
            clone.LastDownloadMbps = winner.DownloadMbps;
            clone.LastUploadMbps = winner.UploadMbps;
            clone.LastPingMs = winner.PingMs;
            clone.LastRsrp = winner.Rsrp;
            clone.LastSinr = winner.Sinr;
            clone.LastTestedAt = DateTime.Now;

            string sig = clone.ConfigSummary;
            if (usedIds.Add(sig))
                output.SuggestedProfiles.Add(clone);
        }

        var bestDl = valid.OrderByDescending(r => r.DownloadMbps).First();
        AddSuggestion(bestDl, $"Best Download ({bestDl.Label})", "🚀", "Download");

        var bestUl = valid.OrderByDescending(r => r.UploadMbps).First();
        AddSuggestion(bestUl, $"Best Upload ({bestUl.Label})", "📤", "Upload");

        var withPing = valid.Where(r => r.PingMs.HasValue).OrderBy(r => r.PingMs!.Value).ThenByDescending(r => r.Sinr ?? -99).FirstOrDefault();
        if (withPing is not null)
            AddSuggestion(withPing, $"Best Gaming ({withPing.Label})", "🎮", "Gaming");

        var bestBalanced = valid.OrderByDescending(r => r.BalancedScore).First();
        AddSuggestion(bestBalanced, $"Best Balanced ({bestBalanced.Label})", "⚖️", "Balanced");
    }

    private static RadioProfile CloneWithLabel(RadioProfile src, string name, string icon, string tag) => new()
    {
        Id = Guid.NewGuid().ToString("N")[..10],
        Name = name,
        Icon = icon,
        Tag = tag,
        IsBuiltInUnlock = src.IsBuiltInUnlock,
        NetworkMode = src.NetworkMode,
        LteBands = new List<int>(src.LteBands),
        NrBands = new List<int>(src.NrBands),
        LteCellLocks = src.LteCellLocks.Select(c => new CellLockEntry { Earfcn = c.Earfcn, Pci = c.Pci, Band = c.Band }).ToList(),
        NrCellLocks = src.NrCellLocks.Select(c => new CellLockEntry { Earfcn = c.Earfcn, Pci = c.Pci, Band = c.Band }).ToList()
    };
}
