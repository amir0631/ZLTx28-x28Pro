using System.IO;
using System.Text.Json;
using CellPilot.Helpers;
using CellPilot.Models;

namespace CellPilot.Services;

/// <summary>
/// Manages CellPilot's single unified configuration file (CellPilot.config.json).
/// Stores the config directly alongside the executable when writable (portable UX),
/// falling back gracefully to %AppData%\CellPilot\CellPilot.config.json if installed in a read-only folder.
/// Uses thread-safe atomic writes so instant auto-saving never corrupts settings.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _fileLock = new();

    private readonly string _dataDir;
    private readonly string _configFile;

    public SettingsService()
    {
        string appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CellPilot");

        string exeDir = AppContext.BaseDirectory;
        bool exeDirWritable = CanWriteDirectory(exeDir);

        _dataDir = exeDirWritable ? exeDir : appDataDir;
        _configFile = Path.Combine(_dataDir, "CellPilot.config.json");

        // Seamless migration from earlier settings locations so users keep credentials & layout
        if (!File.Exists(_configFile))
        {
            string[] legacyCandidates =
            {
                Path.Combine(appDataDir, "CellPilot.config.json"),
                Path.Combine(appDataDir, "settings.json"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "X28Monitor", "settings.json")
            };

            foreach (string legacy in legacyCandidates)
            {
                if (File.Exists(legacy) && !string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(_configFile), StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        Directory.CreateDirectory(_dataDir);
                        File.Copy(legacy, _configFile, overwrite: false);
                        break;
                    }
                    catch { }
                }
            }
        }
    }

    public string DataDirectory => _dataDir;
    public string ConfigFilePath => _configFile;

    public AppSettings Load()
    {
        lock (_fileLock)
        {
            try
            {
                if (File.Exists(_configFile))
                {
                    string json = File.ReadAllText(_configFile);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                    settings.ModemIp = NormalizeHost(settings.ModemIp);
                    settings.PlainPassword = DpapiHelper.Unprotect(settings.EncryptedPassword);
                    settings.FastPollSeconds = Math.Clamp(settings.FastPollSeconds, 1, 30);
                    settings.SlowPollSeconds = Math.Clamp(settings.SlowPollSeconds, 5, 120);
                    settings.SpeedTestDurationSeconds = Math.Clamp(settings.SpeedTestDurationSeconds, 2, 15);
                    settings.WindowOpacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);
                    if (string.IsNullOrWhiteSpace(settings.Theme)) settings.Theme = "auto";
                    if (string.IsNullOrWhiteSpace(settings.Language)) settings.Language = "en";
                    if (string.IsNullOrWhiteSpace(settings.ProviderId)) settings.ProviderId = "tozed-zlt-x28";
                    if (string.IsNullOrWhiteSpace(settings.PingHost)) settings.PingHost = "1.1.1.1";
                    if (string.IsNullOrWhiteSpace(settings.SpeedTestDownloadUrl))
                        settings.SpeedTestDownloadUrl = "https://speed.cloudflare.com/__down?bytes=50000000";
                    if (string.IsNullOrWhiteSpace(settings.SpeedTestUploadUrl))
                        settings.SpeedTestUploadUrl = "https://speed.cloudflare.com/__up";
                    settings.TaskbarItems = AppSettings.NormalizeTaskbarItems(settings.TaskbarItems);
                    return settings;
                }
            }
            catch { }

            var defaults = new AppSettings();
            Save(defaults);
            return defaults;
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_fileLock)
        {
            settings.ModemIp = NormalizeHost(settings.ModemIp);
            settings.EncryptedPassword = DpapiHelper.Protect(settings.PlainPassword);
            settings.FastPollSeconds = Math.Clamp(settings.FastPollSeconds, 1, 30);
            settings.SlowPollSeconds = Math.Clamp(settings.SlowPollSeconds, 5, 120);
            settings.SpeedTestDurationSeconds = Math.Clamp(settings.SpeedTestDurationSeconds, 2, 15);
            settings.WindowOpacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);
            settings.TaskbarItems = AppSettings.NormalizeTaskbarItems(settings.TaskbarItems);

            try
            {
                Directory.CreateDirectory(_dataDir);
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                string tempFile = _configFile + ".tmp";
                File.WriteAllText(tempFile, json);
                File.Move(tempFile, _configFile, overwrite: true);
            }
            catch { }
        }
    }

    private static bool CanWriteDirectory(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;

            string probe = Path.Combine(dir, $".cellpilot_write_test_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string NormalizeHost(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s[7..];
        else if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s[8..];
        int slash = s.IndexOf('/');
        if (slash >= 0) s = s[..slash];
        return s.Trim();
    }
}
