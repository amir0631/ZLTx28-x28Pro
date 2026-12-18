using System.Globalization;
using System.Numerics;

namespace CellPilot.Providers.Tozed;

/// <summary>
/// Encodes and decodes Tozed 128-bit hex band masks used by cmd=161 (LOCK_BAND).
/// Bit index i (0-based from LSB) corresponds to Band (i + 1).
/// Example verified on ZLT X28 1.5.13:
///   all_band_4g = "7A0880800D5" -> B1, B3, B5, B7, B8, B20, B28, B32, B38, B40, B41, B42, B43.
/// </summary>
public static class TozedBandBitmask
{
    // 5G SUL-only bands that Tozed firmware forbids locking standalone
    public static readonly HashSet<int> SulOnly5gBands = new() { 75, 76, 80, 81, 82, 83, 84, 86 };

    public static List<int> DecodeHexMask(string? hex)
    {
        var bands = new List<int>();
        if (string.IsNullOrWhiteSpace(hex)) return bands;

        string clean = hex.Trim();
        if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            clean = clean[2..];

        // Prepend '0' so BigInteger parses as unsigned positive hex
        if (!BigInteger.TryParse("0" + clean, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var mask) || mask <= 0)
            return bands;

        for (int i = 0; i < 128; i++)
        {
            if (((mask >> i) & BigInteger.One) != BigInteger.Zero)
                bands.Add(i + 1);
        }

        return bands;
    }

    public static string EncodeHexMask(IEnumerable<int>? bands)
    {
        if (bands is null) return string.Empty;

        BigInteger mask = BigInteger.Zero;
        foreach (int b in bands)
        {
            if (b >= 1 && b <= 128)
                mask |= BigInteger.One << (b - 1);
        }

        if (mask == BigInteger.Zero) return string.Empty;

        // Lowercase hex without leading zeros (matching lockBand.js bin_to_hex output)
        return mask.ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
    }
}
