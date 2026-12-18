namespace CellPilot.Providers;

/// <summary>
/// Optional modem capability interface for blocking / unblocking connected client devices
/// (cutting or restoring their internet access via router-level MAC filtering).
/// </summary>
public interface IDeviceControlProvider
{
    Task<HashSet<string>> GetBlockedMacsAsync(CancellationToken ct = default);
    Task SetDeviceBlockedAsync(string macAddress, string deviceName, bool block, CancellationToken ct = default);
}
