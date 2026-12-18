using System.Globalization;

namespace CellPilot.Helpers;

public static class FormatHelper
{
    public static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0 || double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec))
            return "0.0 KB/s";

        double bitsPerSec = bytesPerSec * 8.0;
        if (bitsPerSec >= 1_000_000.0)
            return $"{bitsPerSec / 1_000_000.0:0.0} Mbps";

        if (bytesPerSec >= 1024.0)
            return $"{bytesPerSec / 1024.0:0.0} KB/s";

        return $"{bytesPerSec:0} B/s";
    }

    public static string FormatMegabytes(double mb)
    {
        if (mb <= 0 || double.IsNaN(mb)) return "0 MB";
        if (mb >= 1024.0) return $"{mb / 1024.0:0.00} GB";
        return $"{mb:0.0} MB";
    }

    public static string FormatBytes(long bytes) =>
        bytes <= 0 ? "0 B" : FormatMegabytes(bytes / (1024.0 * 1024.0));

    public static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds <= 0) return "—";
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.Days > 0) return $"{ts.Days}d {ts.Hours:00}h {ts.Minutes:00}m";
        if (ts.Hours > 0) return $"{ts.Hours}h {ts.Minutes:00}m {ts.Seconds:00}s";
        return $"{ts.Minutes}m {ts.Seconds:00}s";
    }

    public static string FormatBands(string rawBands, bool isNr = false)
    {
        if (string.IsNullOrWhiteSpace(rawBands)) return string.Empty;
        string prefix = isNr ? "n" : "B";
        var parts = rawBands.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("+", parts.Select(p =>
            p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? p : prefix + p));
    }

    public static List<int> ParseDistinctBands(string? rawBands)
    {
        var result = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(rawBands)) return new List<int>();

        foreach (string token in rawBands.Split(new[] { '+', ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string digits = token.TrimStart('B', 'b', 'N', 'n');
            if (int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) && b > 0)
                result.Add(b);
        }

        return result.OrderBy(b => b).ToList();
    }

    public static string FirstSegment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return raw.Split(new[] { '+', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
    }

    public static double ParseDoubleSafe(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        return double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v) ? v : 0;
    }

    public static long ParseLongSafe(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        return long.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out long v) ? v : 0;
    }

    public static int? ParseFirstInt(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        string first = s.Split('+', ',', ' ')[0].Trim();
        return int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;
    }

    public static string GetRsrpQuality(string? rsrpRaw)
    {
        int? v = ParseFirstInt(rsrpRaw);
        if (v is null) return "neutral";
        if (v >= -85) return "good";
        if (v >= -100) return "fair";
        return "poor";
    }

    public static string GetSinrQuality(string? sinrRaw)
    {
        int? v = ParseFirstInt(sinrRaw);
        if (v is null) return "neutral";
        if (v >= 13) return "good";
        if (v >= 0) return "fair";
        return "poor";
    }

    public static string GetTempQuality(int? tempC)
    {
        if (tempC is null) return "neutral";
        if (tempC < 60) return "good";
        if (tempC < 75) return "fair";
        return "poor";
    }
}
