# Contributing to CellPilot

Contributions — especially new **modem drivers (`IModemProvider`)** — are warmly welcomed!

## How to Add a New Modem Driver

CellPilot decouples all vendor-specific HTTP/JSON/XML/SSH protocols from the Windows UI through two interfaces:

1. **`src/CellPilot/Providers/IModemProvider.cs`** (Required)
   - `TestConnectionAsync(ip, username, password)`
   - `LoginAsync()` / `LogoutAsync()`
   - `PopulateFastMetricsAsync(ModemSnapshot)` — called every 1–5s for byte counters & RF signal (`RSRP`, `SINR`, `Band`, `PCI`, `EARFCN`)
   - `PopulateSlowMetricsAsync(ModemSnapshot)` — called every 15–30s for WAN IP, hardware health, connected clients, and SMS inbox

2. **`src/CellPilot/Providers/IRadioControlProvider.cs`** (Optional — enables Profiles & Auto-Optimizer!)
   - `GetLockStateAsync()` — returns supported & currently locked bands/cells
   - `ApplyProfileAsync(RadioProfile)` — applies network mode, band masks, and/or PCI/EARFCN cell locks
   - `UnlockAllAsync()` — resets all band/cell locks back to Auto
   - `ScanCellsAsync()` — returns nearby scanned 4G/5G cells (`PCI`, `EARFCN`, `RSRP`)

### Step-by-Step

1. Create a folder under `src/CellPilot/Providers/<Vendor>/` (for example `Providers/Huawei/HuaweiHiLinkProvider.cs`).
2. Implement `IModemProvider` (and optionally `IRadioControlProvider`), declaring exact `ModemCapabilities` flags in a static `ProviderDescriptor`.
3. Register your `ProviderDescriptor` in `src/CellPilot/Providers/ModemProviderRegistry.cs`.
4. Test with `.\build.ps1` on Windows 11 and open a Pull Request!

### Guidelines

- Keep **zero external NuGet dependencies** unless strictly necessary — CellPilot relies on built-in .NET 8 BCL (`HttpClient`, `System.Text.Json`, `System.Xml.Linq`, `System.Security.Cryptography`).
- Never hardcode credentials or personal IPs/IMEIs/IMSIs.
- Handle missing/empty JSON fields defensively so firmware variants don't crash the UI.
