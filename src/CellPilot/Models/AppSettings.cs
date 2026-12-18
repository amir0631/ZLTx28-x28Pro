using System.Text.Json.Serialization;

namespace CellPilot.Models;

public sealed class AppSettings
{
    public string ProviderId { get; set; } = "tozed-zlt-x28";
    public string ModemIp { get; set; } = string.Empty;
    public string Username { get; set; } = "admin";

    /// <summary>
    /// DPAPI-encrypted Base64 string of the modem password (per current Windows user).
    /// </summary>
    public string EncryptedPassword { get; set; } = string.Empty;

    [JsonIgnore]
    public string PlainPassword { get; set; } = string.Empty;

    public string ActiveProfileId { get; set; } = "auto-unlock";

    // Speedtest settings (Cloudflare defaults; user can customize to domestic/custom endpoints)
    public string SpeedTestDownloadUrl { get; set; } = "https://speed.cloudflare.com/__down?bytes=50000000";
    public string SpeedTestUploadUrl { get; set; } = "https://speed.cloudflare.com/__up";
    public int SpeedTestDurationSeconds { get; set; } = 10;

    public string Language { get; set; } = "en"; // "en" or "fa"
    public string Theme { get; set; } = "auto";  // "auto", "dark", "light"
    public double WindowOpacity { get; set; } = 0.88; // Surface opacity (0.35 .. 1.00)
    public bool EnableBlur { get; set; } = true;      // Live Windows 11 background blur

    public int FastPollSeconds { get; set; } = 2;
    public int SlowPollSeconds { get; set; } = 15;
    public string PingHost { get; set; } = "1.1.1.1";

    public bool AlwaysOnTop { get; set; } = true;
    public bool LockPosition { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool NotifyNewSms { get; set; } = true;
    public bool NotifyConnectionChange { get; set; } = true;

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool IsMiniMode { get; set; } = false;
    public bool IsTaskbarMode { get; set; } = true;
    public bool IsExpanded { get; set; } = false;

    /// <summary>
    /// User-customizable ordered list of modules shown inside the Windows 11 Taskbar Pill.
    /// </summary>
    public List<TaskbarItemConfig> TaskbarItems { get; set; } = CreateDefaultTaskbarItems();

    [JsonIgnore]
    public bool HasCredentials =>
        !string.IsNullOrWhiteSpace(ModemIp) &&
        !string.IsNullOrWhiteSpace(Username) &&
        !string.IsNullOrWhiteSpace(PlainPassword);

    public static List<TaskbarItemConfig> CreateDefaultTaskbarItems() => new()
    {
        new TaskbarItemConfig { Id = "chart", IsVisible = true },
        new TaskbarItemConfig { Id = "signal", IsVisible = true },
        new TaskbarItemConfig { Id = "download", IsVisible = true },
        new TaskbarItemConfig { Id = "upload", IsVisible = true },
        new TaskbarItemConfig { Id = "ping", IsVisible = true },
        new TaskbarItemConfig { Id = "temp", IsVisible = true },
        new TaskbarItemConfig { Id = "devices", IsVisible = false },
        new TaskbarItemConfig { Id = "monthly", IsVisible = false },
        new TaskbarItemConfig { Id = "sms", IsVisible = false },
        new TaskbarItemConfig { Id = "band", IsVisible = false },
        new TaskbarItemConfig { Id = "profile", IsVisible = true }
    };

    public static List<TaskbarItemConfig> NormalizeTaskbarItems(List<TaskbarItemConfig>? existing)
    {
        var defaults = CreateDefaultTaskbarItems();
        if (existing is null || existing.Count == 0)
            return defaults;

        var validIds = defaults.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<TaskbarItemConfig>();

        foreach (var item in existing)
        {
            if (item is not null && !string.IsNullOrWhiteSpace(item.Id) && validIds.Contains(item.Id) && seen.Add(item.Id))
            {
                result.Add(new TaskbarItemConfig { Id = item.Id.ToLowerInvariant(), IsVisible = item.IsVisible });
            }
        }

        foreach (var def in defaults)
        {
            if (seen.Add(def.Id))
                result.Add(new TaskbarItemConfig { Id = def.Id, IsVisible = def.IsVisible });
        }

        if (!result.Any(x => x.IsVisible))
            result[0].IsVisible = true;

        return result;
    }
}

public sealed class TaskbarItemConfig
{
    public string Id { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
}
