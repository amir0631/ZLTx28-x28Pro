using CellPilot.Models;

namespace CellPilot.Providers;

/// <summary>
/// Optional radio-control contract implemented by modem providers that support
/// Band Locking, PCI/EARFCN Cell Locking, Network Mode switching, or Cell Scanning.
/// </summary>
public interface IRadioControlProvider
{
    Task<RadioLockState> GetLockStateAsync(CancellationToken ct = default);

    Task ApplyProfileAsync(RadioProfile profile, CancellationToken ct = default);

    Task UnlockAllAsync(CancellationToken ct = default);

    Task<List<ScannedCell>> ScanCellsAsync(CancellationToken ct = default);
}
