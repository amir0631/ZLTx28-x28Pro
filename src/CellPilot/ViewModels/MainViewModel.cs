using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using CellPilot.Helpers;
using CellPilot.Models;

namespace CellPilot.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private static readonly string CachedVersion = ResolveAssemblyVersion();

    public string AppVersionText => CachedVersion;
    public string AuthorEmail => "sina.hardani1991@gmail.com";
    public string FooterCreditsText => $"CellPilot {CachedVersion}  •  Sina Hardani";

    private static string ResolveAssemblyVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is not null ? $"v{v.Major}.{v.Minor}.{v.Build}" : "v0.8.16";
    }

    private ModemSnapshot _snapshot = new();
    private bool _isExpanded;
    private bool _isMiniMode;
    private bool _isTaskbarMode;
    private bool _isHoverPeeking;
    private int _selectedTabIndex;
    private bool _alwaysOnTop = true;
    private bool _lockPosition;
    private bool _isPaused;
    private double _windowOpacity = 0.88;
    private bool _enableBlur = true;
    private System.Windows.FlowDirection _flowDirection = System.Windows.FlowDirection.LeftToRight;

    // Profile & Optimizer state
    private RadioProfile? _activeProfile;
    private bool _isApplyingProfile;
    private string _profileStatusMessage = string.Empty;
    private bool _supportsRadioControl = true;
    private bool _supportsDeviceControl = true;

    // Custom profile creation fields
    private string _newProfileName = string.Empty;
    private string _newProfileLteBands = string.Empty;
    private string _newProfileNrBands = string.Empty;
    private string _newProfileEarfcn = string.Empty;
    private string _newProfilePci = string.Empty;
    private string _newProfileNetMode = "AUTO";
    private bool _includePciOnSaveCurrent;

    // Settings editor fields
    private string _editModemIp = string.Empty;
    private string _editUsername = "admin";
    private string _editLanguage = "en";
    private string _editTheme = "auto";
    private int _editFastPollSeconds = 2;
    private string _editPingHost = "1.1.1.1";
    private string _editSpeedDlUrl = string.Empty;
    private string _editSpeedUlUrl = string.Empty;
    private bool _editStartWithWindows;
    private bool _editNotifySms = true;
    private bool _editNotifyDisconnect = true;
    private string _settingsFeedback = string.Empty;
    private bool _copiedIpVisible;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<RadioProfile> Profiles { get; } = new();
    public ObservableCollection<PassiveTelemetryEntry> ObservedCombos { get; } = new();
    public ObservableCollection<ConnectedDeviceInfo> Devices { get; } = new();
    public ObservableCollection<SmsMessageInfo> Messages { get; } = new();
    public ObservableCollection<TaskbarModuleRow> TaskbarItems { get; } = new();

    public ModemSnapshot Snapshot => _snapshot;

    public bool SupportsRadioControl
    {
        get => _supportsRadioControl;
        set { if (_supportsRadioControl != value) { _supportsRadioControl = value; OnPropertyChanged(); } }
    }

    public bool SupportsDeviceControl
    {
        get => _supportsDeviceControl;
        set { if (_supportsDeviceControl != value) { _supportsDeviceControl = value; OnPropertyChanged(); } }
    }

    public RadioProfile? ActiveProfile
    {
        get => _activeProfile;
        set
        {
            if (_activeProfile != value)
            {
                _activeProfile = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActiveProfileTitle));
            }
        }
    }

    public string ActiveProfileTitle => _activeProfile?.DisplayTitle ?? "🔄 Auto";

    public bool IsApplyingProfile
    {
        get => _isApplyingProfile;
        set { if (_isApplyingProfile != value) { _isApplyingProfile = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanApplyProfile)); } }
    }

    public bool CanApplyProfile => !_isApplyingProfile && _supportsRadioControl;

    public string ProfileStatusMessage
    {
        get => _profileStatusMessage;
        set { if (_profileStatusMessage != value) { _profileStatusMessage = value; OnPropertyChanged(); } }
    }

    public bool HasNoObserved => ObservedCombos.Count == 0;

    public string CurrentLockSummary
    {
        get
        {
            var ls = _snapshot.LockState;
            if (ls is null) return "—";

            var parts = new List<string>();
            if (ls.LteBandLockEnabled && ls.LockedLteBands.Count > 0)
                parts.Add("4G: " + string.Join("+", ls.LockedLteBands.Select(b => $"B{b}")));
            if (ls.NrBandLockEnabled && ls.LockedNrBands.Count > 0)
                parts.Add("5G: " + string.Join("+", ls.LockedNrBands.Select(b => $"n{b}")));
            if (ls.LteCellLockEnabled && ls.LockedLteCells.Count > 0)
                parts.Add("4G Cell: " + string.Join(", ", ls.LockedLteCells.Select(c => c.ToString())));
            if (ls.NrCellLockEnabled && ls.LockedNrCells.Count > 0)
                parts.Add("5G Cell: " + string.Join(", ", ls.LockedNrCells.Select(c => c.ToString())));

            return parts.Count > 0 ? string.Join("  •  ", parts) : $"Auto ({ls.NetworkMode})";
        }
    }

    // Custom profile editor bindings
    public string NewProfileName { get => _newProfileName; set { _newProfileName = value; OnPropertyChanged(); } }
    public string NewProfileLteBands { get => _newProfileLteBands; set { _newProfileLteBands = value; OnPropertyChanged(); } }
    public string NewProfileNrBands { get => _newProfileNrBands; set { _newProfileNrBands = value; OnPropertyChanged(); } }
    public string NewProfileEarfcn { get => _newProfileEarfcn; set { _newProfileEarfcn = value; OnPropertyChanged(); } }
    public string NewProfilePci { get => _newProfilePci; set { _newProfilePci = value; OnPropertyChanged(); } }
    public string NewProfileNetMode { get => _newProfileNetMode; set { _newProfileNetMode = value; OnPropertyChanged(); } }
    public bool IncludePciOnSaveCurrent { get => _includePciOnSaveCurrent; set { _includePciOnSaveCurrent = value; OnPropertyChanged(); } }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ExpandChevron));
                OnPropertyChanged(nameof(IsShowingMini));
                OnPropertyChanged(nameof(IsShowingFullCard));
            }
        }
    }

    public bool IsMiniMode
    {
        get => _isMiniMode;
        set
        {
            if (_isMiniMode != value)
            {
                _isMiniMode = value;
                if (!value) _isHoverPeeking = false;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsShowingMini));
                OnPropertyChanged(nameof(IsShowingFullCard));
                OnPropertyChanged(nameof(MiniToggleGlyph));
                OnPropertyChanged(nameof(MiniModeBadgeOpacity));
            }
        }
    }

    public bool IsHoverPeeking
    {
        get => _isHoverPeeking;
        set
        {
            if (_isHoverPeeking != value)
            {
                _isHoverPeeking = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsShowingMini));
                OnPropertyChanged(nameof(IsShowingFullCard));
            }
        }
    }

    public bool IsShowingMini => _isMiniMode && !_isHoverPeeking && !_isExpanded && !_isTaskbarMode;
    public bool IsShowingFullCard => !IsShowingMini;
    public string MiniToggleGlyph => _isMiniMode ? "🔓" : "▬";
    public double MiniModeBadgeOpacity => _isMiniMode ? 1.0 : 0.65;

    public bool IsTaskbarMode
    {
        get => _isTaskbarMode;
        set
        {
            if (_isTaskbarMode != value)
            {
                _isTaskbarMode = value;
                if (value) { _isMiniMode = false; _isHoverPeeking = false; }
                OnPropertyChanged();
                OnPropertyChanged(nameof(TaskbarModeBadgeOpacity));
                OnPropertyChanged(nameof(IsMiniMode));
                OnPropertyChanged(nameof(MiniToggleGlyph));
                OnPropertyChanged(nameof(MiniModeBadgeOpacity));
                OnPropertyChanged(nameof(IsShowingMini));
                OnPropertyChanged(nameof(IsShowingFullCard));
            }
        }
    }

    public double TaskbarModeBadgeOpacity => _isTaskbarMode ? 1.0 : 0.65;

    public string ExpandChevron => _isExpanded ? "▲" : "▼";

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set { if (_selectedTabIndex != value) { _selectedTabIndex = value; OnPropertyChanged(); } }
    }

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        set { if (_alwaysOnTop != value) { _alwaysOnTop = value; OnPropertyChanged(); OnPropertyChanged(nameof(PinOpacity)); } }
    }

    public double PinOpacity => _alwaysOnTop ? 1.0 : 0.45;

    public bool LockPosition
    {
        get => _lockPosition;
        set { if (_lockPosition != value) { _lockPosition = value; OnPropertyChanged(); } }
    }

    public bool IsPaused
    {
        get => _isPaused;
        set { if (_isPaused != value) { _isPaused = value; OnPropertyChanged(); OnPropertyChanged(nameof(HealthKey)); } }
    }

    public double WindowOpacity
    {
        get => _windowOpacity;
        set
        {
            if (Math.Abs(_windowOpacity - value) > 0.005)
            {
                _windowOpacity = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(OpacityPercentText));
            }
        }
    }

    public string OpacityPercentText => $"{(int)Math.Round(_windowOpacity * 100)}%";

    public bool EnableBlur
    {
        get => _enableBlur;
        set { if (_enableBlur != value) { _enableBlur = value; OnPropertyChanged(); } }
    }

    public System.Windows.FlowDirection AppFlowDirection
    {
        get => _flowDirection;
        set { if (_flowDirection != value) { _flowDirection = value; OnPropertyChanged(); } }
    }

    // ---- Header & Compact Card ----
    public string HealthKey => _isPaused ? "Paused" : _snapshot.Health.ToString();
    public string OperatorName => _snapshot.OperatorName;
    public string NetworkType => _snapshot.NetworkType;
    public bool Is5gActive => _snapshot.Has5gSignal;

    public string ActiveBandsSummary
    {
        get
        {
            string lte = FormatHelper.FormatBands(_snapshot.LteBand, isNr: false);
            string nr = FormatHelper.FormatBands(_snapshot.NrBand, isNr: true);
            if (!string.IsNullOrEmpty(nr) && !string.IsNullOrEmpty(lte)) return $"{nr} + {lte}";
            if (!string.IsNullOrEmpty(nr)) return nr;
            return string.IsNullOrEmpty(lte) ? "—" : lte;
        }
    }

    public int SignalBars => _snapshot.SignalBars;
    public bool Bar1Active => _snapshot.SignalBars >= 1;
    public bool Bar2Active => _snapshot.SignalBars >= 2;
    public bool Bar3Active => _snapshot.SignalBars >= 3;
    public bool Bar4Active => _snapshot.SignalBars >= 4;
    public bool Bar5Active => _snapshot.SignalBars >= 5;

    public string DownloadSpeedText => FormatHelper.FormatSpeed(_snapshot.DownloadBytesPerSec);
    public string UploadSpeedText => FormatHelper.FormatSpeed(_snapshot.UploadBytesPerSec);
    public string MiniDownloadShort => FormatCompactSpeed(_snapshot.DownloadBytesPerSec);
    public string MiniUploadShort => FormatCompactSpeed(_snapshot.UploadBytesPerSec);
    public string PeakDownloadText => FormatHelper.FormatSpeed(_snapshot.PeakDownloadBytesPerSec);
    public string PeakUploadText => FormatHelper.FormatSpeed(_snapshot.PeakUploadBytesPerSec);

    public string PingText => _snapshot.PingMs.HasValue ? $"{_snapshot.PingMs} ms" : (_snapshot.PingFailed ? "Timeout" : "—");
    public string MiniPingShort => _snapshot.PingMs.HasValue ? $"{_snapshot.PingMs}ms" : "—";
    public string PingMinText => _snapshot.MinPingMs.HasValue ? $"{_snapshot.MinPingMs} ms" : "—";
    public string PingAvgText => _snapshot.AvgPingMs.HasValue ? $"{_snapshot.AvgPingMs:0.0} ms" : "—";

    public string CompactRsrp => string.IsNullOrWhiteSpace(_snapshot.LteRsrp) ? "—" : $"{_snapshot.LteRsrp} dBm";
    public string CompactSinr => string.IsNullOrWhiteSpace(_snapshot.LteSinr) ? "—" : $"{_snapshot.LteSinr} dB";
    public string CompactRsrq => string.IsNullOrWhiteSpace(_snapshot.LteRsrq) ? "—" : $"{_snapshot.LteRsrq} dB";
    public string RsrpQuality => FormatHelper.GetRsrpQuality(_snapshot.LteRsrp);
    public string SinrQuality => FormatHelper.GetSinrQuality(_snapshot.LteSinr);

    public string CompactNrRsrp => string.IsNullOrWhiteSpace(_snapshot.NrRsrp) ? "—" : $"{_snapshot.NrRsrp} dBm";
    public string CompactNrSinr => string.IsNullOrWhiteSpace(_snapshot.NrSinr) ? "—" : $"{_snapshot.NrSinr} dB";
    public string CompactNrRsrq => string.IsNullOrWhiteSpace(_snapshot.NrRsrq) ? "—" : $"{_snapshot.NrRsrq} dB";
    public string NrRsrpQuality => FormatHelper.GetRsrpQuality(_snapshot.NrRsrp);

    public string TemperatureText => _snapshot.TemperatureC.HasValue ? $"{_snapshot.TemperatureC}°C" : "—";
    public string MiniTempShort => _snapshot.TemperatureC.HasValue ? $"{_snapshot.TemperatureC}°" : "—";
    public double TemperaturePercent => _snapshot.TemperatureC.HasValue ? Math.Clamp(_snapshot.TemperatureC.Value, 0, 100) : 0;
    public string TempQuality => FormatHelper.GetTempQuality(_snapshot.TemperatureC);

    public int DeviceCount => _snapshot.Devices.Count(d => !string.Equals(d.ConnectionType, "Blocked", StringComparison.OrdinalIgnoreCase));
    public int SmsUnreadCount => _snapshot.SmsUnread;
    public int SmsTotalCount => _snapshot.SmsTotal;
    public bool HasUnreadSms => _snapshot.SmsUnread > 0;
    public bool HasNoDevices => _snapshot.Devices.Count == 0;
    public bool HasNoMessages => _snapshot.Messages.Count == 0;

    public string MonthlyFlowCompact => FormatHelper.FormatMegabytes(_snapshot.MonthlyTotalMb);
    public string SessionDownloadText => _snapshot.SessionDownloadMb > 0
        ? FormatHelper.FormatMegabytes(_snapshot.SessionDownloadMb)
        : FormatHelper.FormatBytes(_snapshot.SessionRxBytes);
    public string SessionUploadText => _snapshot.SessionUploadMb > 0
        ? FormatHelper.FormatMegabytes(_snapshot.SessionUploadMb)
        : FormatHelper.FormatBytes(_snapshot.SessionTxBytes);

    // ---- Detailed Signal & WAN ----
    public string LteBandFormatted => string.IsNullOrEmpty(_snapshot.LteBand) ? "—" : FormatHelper.FormatBands(_snapshot.LteBand, false);
    public string LteBandwidthText => string.IsNullOrWhiteSpace(_snapshot.LteBandwidth) ? "—" : $"{_snapshot.LteBandwidth} MHz";
    public string LteRssiText => string.IsNullOrWhiteSpace(_snapshot.LteRssi) ? "—" : $"{_snapshot.LteRssi} dBm";
    public string LtePciText => OrDash(_snapshot.LtePci);
    public string LteFreqText => OrDash(_snapshot.LteFreq);
    public string LteEnbText => OrDash(_snapshot.LteEnbId);
    public string LteCellIdText => OrDash(_snapshot.LteCellId);
    public string LteQamMcsText => $"{OrDash(_snapshot.LteMaxDlQam)}/{OrDash(_snapshot.LteMaxUlQam)}  •  MCS {OrDash(_snapshot.LteDlMcs)}/{OrDash(_snapshot.LteUlMcs)}";
    public string LteCqiRankText => $"CQI {OrDash(_snapshot.LteCqi)}  •  Rank {OrDash(_snapshot.LteRank)}  •  BLER {OrDash(_snapshot.LteBler)}%";

    public string NrBandFormatted => string.IsNullOrEmpty(_snapshot.NrBand) ? "—" : FormatHelper.FormatBands(_snapshot.NrBand, true);
    public string NrBandwidthText => string.IsNullOrWhiteSpace(_snapshot.NrBandwidth) ? "—" : $"{_snapshot.NrBandwidth} MHz";
    public string NrPciText => OrDash(_snapshot.NrPci);
    public string NrFreqText => OrDash(_snapshot.NrFreq);

    public string WanIp => _snapshot.WanIp;
    public string WanGateway => _snapshot.WanGateway;
    public string WanDns => string.IsNullOrWhiteSpace(_snapshot.WanDns2) ? _snapshot.WanDns1 : $"{_snapshot.WanDns1}, {_snapshot.WanDns2}";
    public string ApnName => _snapshot.ApnName;
    public string DialTimeText => FormatHelper.FormatDuration(_snapshot.DialTimeSeconds);
    public string UptimeText => FormatHelper.FormatDuration(_snapshot.UptimeSeconds);
    public string StatusNote => _snapshot.StatusNote;

    // ---- Hardware & System ----
    public string MemorySummary => _snapshot.MemoryTotalMb > 0
        ? $"{_snapshot.MemoryUsedMb:0} / {_snapshot.MemoryTotalMb:0} MB ({_snapshot.MemoryUsedPercent:0}%)"
        : "—";
    public double MemoryUsedPercent => _snapshot.MemoryUsedPercent;

    public string FlashSummary => _snapshot.FlashTotalMb > 0
        ? $"{(_snapshot.FlashTotalMb - _snapshot.FlashAvailableMb):0} / {_snapshot.FlashTotalMb:0} MB ({_snapshot.FlashUsedPercent:0}%)"
        : "—";
    public double FlashUsedPercent => _snapshot.FlashUsedPercent;

    public string CpuLoad => _snapshot.CpuLoad;
    public string DeviceModel => _snapshot.DeviceModel;
    public string HardwareVersion => _snapshot.HardwareVersion;
    public string FirmwareVersion => _snapshot.FirmwareVersion;
    public string ModuleType => _snapshot.ModuleType;
    public string OsVersion => _snapshot.OsVersion;
    public string Wifi24gState => _snapshot.Wifi24gEnabled ? "ON" : "OFF";
    public string Wifi5gState => _snapshot.Wifi5gEnabled ? "ON" : "OFF";

    public bool CopiedIpVisible
    {
        get => _copiedIpVisible;
        set { if (_copiedIpVisible != value) { _copiedIpVisible = value; OnPropertyChanged(); } }
    }

    // ---- Settings Editor ----
    private string _configFilePath = string.Empty;
    public string ConfigFilePath { get => _configFilePath; set { if (_configFilePath != value) { _configFilePath = value; OnPropertyChanged(); } } }

    public string EditModemIp { get => _editModemIp; set { _editModemIp = value; OnPropertyChanged(); } }
    public string EditUsername { get => _editUsername; set { _editUsername = value; OnPropertyChanged(); } }
    public string EditLanguage
    {
        get => _editLanguage;
        set
        {
            if (_editLanguage != value)
            {
                _editLanguage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsLangEn));
                OnPropertyChanged(nameof(IsLangFa));
            }
        }
    }
    public bool IsLangEn => !string.Equals(_editLanguage, "fa", StringComparison.OrdinalIgnoreCase);
    public bool IsLangFa => string.Equals(_editLanguage, "fa", StringComparison.OrdinalIgnoreCase);

    public string EditTheme
    {
        get => _editTheme;
        set
        {
            if (_editTheme != value)
            {
                _editTheme = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsThemeAuto));
                OnPropertyChanged(nameof(IsThemeDark));
                OnPropertyChanged(nameof(IsThemeLight));
            }
        }
    }
    public bool IsThemeAuto => string.Equals(_editTheme, "auto", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(_editTheme);
    public bool IsThemeDark => string.Equals(_editTheme, "dark", StringComparison.OrdinalIgnoreCase);
    public bool IsThemeLight => string.Equals(_editTheme, "light", StringComparison.OrdinalIgnoreCase);

    public int EditFastPollSeconds { get => _editFastPollSeconds; set { _editFastPollSeconds = value; OnPropertyChanged(); } }
    public string EditPingHost { get => _editPingHost; set { _editPingHost = value; OnPropertyChanged(); } }
    public string EditSpeedDlUrl { get => _editSpeedDlUrl; set { _editSpeedDlUrl = value; OnPropertyChanged(); } }
    public string EditSpeedUlUrl { get => _editSpeedUlUrl; set { _editSpeedUlUrl = value; OnPropertyChanged(); } }
    public bool EditStartWithWindows { get => _editStartWithWindows; set { _editStartWithWindows = value; OnPropertyChanged(); } }
    public bool EditNotifySms { get => _editNotifySms; set { _editNotifySms = value; OnPropertyChanged(); } }
    public bool EditNotifyDisconnect { get => _editNotifyDisconnect; set { _editNotifyDisconnect = value; OnPropertyChanged(); } }
    public string SettingsFeedback { get => _settingsFeedback; set { _settingsFeedback = value; OnPropertyChanged(); } }

    public void LoadSettings(AppSettings s)
    {
        EditModemIp = s.ModemIp;
        EditUsername = s.Username;
        EditLanguage = s.Language;
        EditTheme = s.Theme;
        EditFastPollSeconds = s.FastPollSeconds;
        EditPingHost = s.PingHost;
        EditSpeedDlUrl = s.SpeedTestDownloadUrl;
        EditSpeedUlUrl = s.SpeedTestUploadUrl;
        EditStartWithWindows = s.StartWithWindows;
        EditNotifySms = s.NotifyNewSms;
        EditNotifyDisconnect = s.NotifyConnectionChange;

        AlwaysOnTop = s.AlwaysOnTop;
        LockPosition = s.LockPosition;
        WindowOpacity = s.WindowOpacity;
        EnableBlur = s.EnableBlur;
        IsTaskbarMode = s.IsTaskbarMode;
        IsMiniMode = false; // Dynamic Island temporarily disabled
        IsExpanded = s.IsExpanded && !s.IsTaskbarMode;
        AppFlowDirection = s.Language == "fa"
            ? System.Windows.FlowDirection.RightToLeft
            : System.Windows.FlowDirection.LeftToRight;
        RefreshTaskbarItems(s.TaskbarItems, s.Language == "fa");
    }

    public void RefreshTaskbarItems(IReadOnlyList<TaskbarItemConfig> items, bool isPersian)
    {
        var normalized = AppSettings.NormalizeTaskbarItems(items.ToList());
        TaskbarItems.Clear();
        for (int i = 0; i < normalized.Count; i++)
        {
            var item = normalized[i];
            TaskbarItems.Add(new TaskbarModuleRow
            {
                Id = item.Id,
                IsVisible = item.IsVisible,
                Label = GetTaskbarModuleLabel(item.Id, isPersian),
                CanMoveUp = i > 0,
                CanMoveDown = i < normalized.Count - 1
            });
        }
    }

    private static string GetTaskbarModuleLabel(string id, bool isFa) => id.ToLowerInvariant() switch
    {
        "chart" => isFa ? "نمودار زنده ترافیک" : "Live Traffic Bars",
        "signal" => isFa ? "وضعیت، نوع شبکه (5G/4G+) و آنتن" : "Status, 5G/4G+ & Signal Bars",
        "download" => isFa ? "سرعت دانلود (↓)" : "Download Speed (↓)",
        "upload" => isFa ? "سرعت آپلود (↑)" : "Upload Speed (↑)",
        "ping" => isFa ? "پینگ زنده (ms)" : "Live Ping (ms)",
        "temp" => isFa ? "دمای مودم" : "Modem Temperature",
        "devices" => isFa ? "تعداد دستگاه‌های متصل" : "Connected Devices",
        "monthly" => isFa ? "مصرف ترافیک ماهانه" : "Monthly Traffic",
        "sms" => isFa ? "پیامک‌ها (SMS)" : "SMS Messages",
        "band" => isFa ? "باندهای فعال (B3+B7 / n78)" : "Active Bands (B3+B7 / n78)",
        "profile" => isFa ? "پروفایل شبکه فعال" : "Active Radio Profile",
        _ => id
    };

    public void RefreshProfiles(IReadOnlyList<RadioProfile> profiles, string? activeProfileId)
    {
        Profiles.Clear();
        foreach (var p in profiles) Profiles.Add(p);

        ActiveProfile = Profiles.FirstOrDefault(p => p.Id == activeProfileId)
                        ?? Profiles.FirstOrDefault();
    }

    public void RefreshObservedCombos(List<PassiveTelemetryEntry> combos)
    {
        ObservedCombos.Clear();
        foreach (var c in combos) ObservedCombos.Add(c);
        OnPropertyChanged(nameof(HasNoObserved));
    }

    public void ApplySnapshot(ModemSnapshot snapshot)
    {
        _snapshot = snapshot;

        Devices.Clear();
        foreach (var d in snapshot.Devices) Devices.Add(d);

        Messages.Clear();
        foreach (var m in snapshot.Messages) Messages.Add(m);

        OnPropertyChanged(string.Empty);
    }

    public void RefreshAllBindings() => OnPropertyChanged(string.Empty);

    private static string FormatCompactSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0 || double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec)) return "0K";
        double bitsPerSec = bytesPerSec * 8.0;
        if (bitsPerSec >= 100_000_000.0) return $"{bitsPerSec / 1_000_000.0:0}M";
        if (bitsPerSec >= 1_000_000.0) return $"{bitsPerSec / 1_000_000.0:0.0}M";
        if (bytesPerSec >= 1024.0) return $"{bytesPerSec / 1024.0:0}K";
        return $"{bytesPerSec:0}B";
    }

    private static string OrDash(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class TaskbarModuleRow
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
    public bool CanMoveUp { get; set; }
    public bool CanMoveDown { get; set; }
}
