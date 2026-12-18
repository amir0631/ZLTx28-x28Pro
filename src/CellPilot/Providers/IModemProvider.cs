using CellPilot.Models;

namespace CellPilot.Providers;

[Flags]
public enum ModemCapabilities
{
    None = 0,
    SignalTelemetry = 1 << 0,
    TrafficCounters = 1 << 1,
    ConnectedDevices = 1 << 2,
    SmsInbox = 1 << 3,
    HardwareHealth = 1 << 4,
    BandLock = 1 << 5,
    CellPciLock = 1 << 6,
    CellScan = 1 << 7,
    NetworkModeSwitch = 1 << 8
}

public sealed record ProviderDescriptor(
    string Id,
    string DisplayName,
    string Vendor,
    string DefaultIp,
    string DefaultUsername,
    ModemCapabilities Capabilities,
    Func<IModemProvider> Factory)
{
    public override string ToString() => DisplayName;
}

public sealed record ConnectionTestResult(
    bool Success,
    string ErrorCode,
    string Message,
    string Model = "",
    string Firmware = "");

public sealed class SessionExpiredException : Exception
{
    public SessionExpiredException(string message) : base(message) { }
}

/// <summary>
/// Core contract for every modem driver in CellPilot.
/// Implement this interface (and optionally <see cref="IRadioControlProvider"/>) to add support
/// for a new 4G/5G CPE or router model.
/// </summary>
public interface IModemProvider : IDisposable
{
    ProviderDescriptor Descriptor { get; }
    bool IsAuthenticated { get; }

    void Configure(string ip, string username, string password);

    Task<ConnectionTestResult> TestConnectionAsync(
        string ip,
        string username,
        string password,
        CancellationToken ct = default);

    Task LoginAsync(CancellationToken ct = default);
    Task LogoutAsync();

    Task<(long RxBytes, long TxBytes)> PopulateFastMetricsAsync(ModemSnapshot target, CancellationToken ct = default);
    Task PopulateSlowMetricsAsync(ModemSnapshot target, CancellationToken ct = default);
}
