using CellPilot.Providers.Tozed;

namespace CellPilot.Providers;

/// <summary>
/// Central registry of all supported modem drivers.
/// To add a new modem model, register its <see cref="ProviderDescriptor"/> here.
/// </summary>
public static class ModemProviderRegistry
{
    private static readonly List<ProviderDescriptor> _providers = new()
    {
        TozedZltX28Provider.ProviderInfo
        // Future community providers:
        // HuaweiHiLinkProvider.ProviderInfo,
        // ZteMc801aProvider.ProviderInfo,
        // OpenWrtLuciProvider.ProviderInfo,
    };

    public static IReadOnlyList<ProviderDescriptor> All => _providers;

    public static ProviderDescriptor GetOrDefault(string? providerId)
    {
        if (!string.IsNullOrWhiteSpace(providerId))
        {
            var match = _providers.FirstOrDefault(p =>
                string.Equals(p.Id, providerId, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return _providers[0];
    }

    public static IModemProvider Create(string? providerId) => GetOrDefault(providerId).Factory();
}
