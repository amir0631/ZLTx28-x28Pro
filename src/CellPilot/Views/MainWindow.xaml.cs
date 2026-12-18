using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.Providers;
using CellPilot.Services;
using CellPilot.ViewModels;

namespace CellPilot.Views;

public partial class MainWindow : Window
{
    private const double MiniWidth = 368;
    private const double FullWidth = 368;

    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly ProfileStoreService _profileStore;
    private readonly ModemPollingService _pollingService;
    private readonly TrayIconService _trayService;
    private readonly MainViewModel _vm;

    private readonly DispatcherTimer _hoverOpenTimer;
    private readonly DispatcherTimer _hoverCloseTimer;
    private readonly DispatcherTimer _themeSyncTimer;
    private readonly TaskbarPillWindow _taskbarPill;
    private bool _suppressComboApply;
    private bool _isMorphingWidth;
    private bool _isDialogOpen;
    private bool _isSyncingAppearance;
    private bool _lastAppliedAppIsDark;
    private bool _lastAppliedTaskbarIsDark;
    private DateTime _lastFlyoutOpenedUtc = DateTime.MinValue;
    private Rect _flyoutPillBounds = Rect.Empty;
    private Rect _flyoutTaskbarRect = Rect.Empty;

    public event Action? ExitRequested;

    public MainWindow(
        AppSettings settings,
        SettingsService settingsService,
        ProfileStoreService profileStore,
        ModemPollingService pollingService,
        TrayIconService trayService)
    {
        InitializeComponent();

        _settings = settings;
        _settingsService = settingsService;
        _profileStore = profileStore;
        _pollingService = pollingService;
        _trayService = trayService;

        _lastAppliedAppIsDark = App.ResolveIsDark(settings.Theme);
        _lastAppliedTaskbarIsDark = App.ResolveTaskbarIsDark(settings.Theme);

        _vm = new MainViewModel();
        _vm.LoadSettings(settings);
        _vm.ConfigFilePath = settingsService.ConfigFilePath;
        _vm.SupportsRadioControl = _pollingService.Provider is IRadioControlProvider;
        _vm.SupportsDeviceControl = _pollingService.Provider is IDeviceControlProvider;
        DataContext = _vm;
        SettingsPasswordBox.Password = settings.PlainPassword;

        _taskbarPill = new TaskbarPillWindow(_vm);
        _taskbarPill.ApplyUnifiedAppearance(settings);
        _taskbarPill.ApplyLayout(settings.TaskbarItems);
        _taskbarPill.FlyoutToggleRequested += (pillRect, tbRect) => ToggleTaskbarFlyout(pillRect, tbRect);
        _taskbarPill.ProfileSelected += async profile => await ApplyProfileAsync(profile);
        _taskbarPill.OptimizerRequested += OpenOptimizerDialog;
        _taskbarPill.CustomizeRequested += OpenTaskbarCustomization;
        _taskbarPill.SwitchToDesktopRequested += () => SetTaskbarMode(false);
        _taskbarPill.SwitchToMiniRequested += () => SetMiniMode(false);
        _taskbarPill.PauseToggled += SetPaused;
        _taskbarPill.ExitRequested += () => ExitRequested?.Invoke();

        _hoverOpenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _hoverOpenTimer.Tick += (_, _) =>
        {
            _hoverOpenTimer.Stop();
            if (_vm.IsMiniMode && !_vm.IsTaskbarMode && IsMouseOver && !_vm.IsHoverPeeking)
            {
                _vm.IsHoverPeeking = true;
                UpdateWindowWidthAnchored(FullWidth);
            }
        };

        _hoverCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _hoverCloseTimer.Tick += (_, _) =>
        {
            _hoverCloseTimer.Stop();
            if (_vm.IsMiniMode && !_vm.IsTaskbarMode && _vm.IsHoverPeeking && !_vm.IsExpanded && !IsMouseOver && !QuickProfileCombo.IsDropDownOpen)
            {
                _vm.IsHoverPeeking = false;
                UpdateWindowWidthAnchored(MiniWidth);
            }
        };

        // Lightweight fallback watcher so Auto theme reacts immediately even if a 3rd-party tool flips the Windows theme
        _themeSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _themeSyncTimer.Tick += (_, _) => HandleSystemThemeChanged();
        _themeSyncTimer.Start();

        SyncProfilesToUi();

        SourceInitialized += (_, _) =>
        {
            bool isDark = App.ResolveIsDark(_settings.Theme);
            _lastAppliedAppIsDark = isDark;
            WindowSurfaceHelper.ApplyMaterialBackdrop(this, isDark, _settings.EnableBlur, hideFromAltTab: true);
            Width = FullWidth;
            if (!_vm.IsTaskbarMode)
                RestoreOrPlaceWindow();
        };

        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            ApplyUnifiedAppearance(_settings);
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                if (IsVisible)
                    WindowSurfaceHelper.ApplyMaterialBackdrop(this, App.ResolveIsDark(_settings.Theme), _settings.EnableBlur, hideFromAltTab: true);
            });
        };

        LocationChanged += (_, _) => SaveWindowPosition();
        SizeChanged += (_, _) =>
        {
            if (_vm.IsTaskbarMode && IsVisible)
                PositionAsTaskbarFlyout(_flyoutPillBounds, _flyoutTaskbarRect);
        };
        Deactivated += (_, _) =>
        {
            if (_vm.IsTaskbarMode && IsVisible && !_isDialogOpen && !QuickProfileCombo.IsDropDownOpen
                && (DateTime.UtcNow - _lastFlyoutOpenedUtc).TotalMilliseconds > 250)
            {
                Hide();
            }
        };

        _pollingService.SnapshotUpdated += OnSnapshotUpdated;
        _pollingService.NewSmsReceived += OnNewSmsReceived;
        _pollingService.ConnectionHealthChanged += OnConnectionHealthChanged;

        UpdateTrayMenuState();
    }

    public void ApplyUnifiedAppearance(AppSettings settings)
    {
        _isSyncingAppearance = true;
        try
        {
            bool appIsDark = App.ResolveIsDark(settings.Theme);
            _lastAppliedAppIsDark = appIsDark;
            _lastAppliedTaskbarIsDark = App.ResolveTaskbarIsDark(settings.Theme);

            _vm.EditLanguage = settings.Language;
            _vm.EditTheme = settings.Theme;
            _vm.WindowOpacity = settings.WindowOpacity;
            _vm.EnableBlur = settings.EnableBlur;
            _vm.AppFlowDirection = string.Equals(settings.Language, "fa", StringComparison.OrdinalIgnoreCase)
                ? System.Windows.FlowDirection.RightToLeft
                : System.Windows.FlowDirection.LeftToRight;

            WindowSurfaceHelper.ApplyMaterialBackdrop(this, appIsDark, settings.EnableBlur, hideFromAltTab: true);
            _vm.RefreshTaskbarItems(settings.TaskbarItems, settings.Language == "fa");
            _vm.RefreshAllBindings();
            SpeedSparkline.Redraw();
            UpdateTrayMenuState();
        }
        finally
        {
            _isSyncingAppearance = false;
        }
    }

    public void HandleSystemThemeChanged()
    {
        if (!string.Equals(_settings.Theme, "auto", StringComparison.OrdinalIgnoreCase))
            return;

        bool appIsDark = App.ResolveIsDark("auto");
        bool tbIsDark = App.ResolveTaskbarIsDark("auto");
        if (appIsDark == _lastAppliedAppIsDark && tbIsDark == _lastAppliedTaskbarIsDark)
            return;

        App.ApplyUnifiedAppearance(_settings);
    }

    public void InitializeTaskbarModeOnStartup()
    {
        // Dynamic Island is temporarily disabled
        _settings.IsMiniMode = false;
        _vm.IsMiniMode = false;

        if (_settings.IsTaskbarMode)
        {
            _vm.IsTaskbarMode = true;
            _taskbarPill.SetTaskbarActive(true);
            UpdateTrayMenuState();
        }
        else
        {
            Show();
        }
    }

    public void ToggleVisibility()
    {
        if (_vm.IsTaskbarMode)
        {
            ToggleTaskbarFlyout(_taskbarPill.GetPillDipBounds(), _taskbarPill.LastTaskbarRect);
            return;
        }

        if (IsVisible) Hide();
        else { Show(); Activate(); }
    }

    public void ToggleExpand()
    {
        if (!_vm.IsExpanded && _vm.IsMiniMode && !_vm.IsTaskbarMode)
        {
            _vm.IsHoverPeeking = true;
            UpdateWindowWidthAnchored(FullWidth);
        }

        _vm.IsExpanded = !_vm.IsExpanded;
        _settings.IsExpanded = _vm.IsExpanded;
        _settingsService.Save(_settings);

        if (!_vm.IsExpanded && _vm.IsMiniMode && !_vm.IsTaskbarMode && !IsMouseOver)
        {
            _vm.IsHoverPeeking = false;
            UpdateWindowWidthAnchored(MiniWidth);
        }
    }

    public void SetTaskbarMode(bool enabled)
    {
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();

        _vm.IsTaskbarMode = enabled;
        _settings.IsTaskbarMode = enabled;

        if (enabled)
        {
            _vm.IsMiniMode = false;
            _vm.IsHoverPeeking = false;
            _vm.IsExpanded = false;
            _settings.IsMiniMode = false;
            _settings.IsExpanded = false;

            _taskbarPill.SetTaskbarActive(true);
            if (IsVisible) Hide();
        }
        else
        {
            _taskbarPill.SetTaskbarActive(false);
            Width = FullWidth;
            RestoreOrPlaceWindow();
            if (!IsVisible) Show();
            ApplyUnifiedAppearance(_settings);
            Activate();
        }

        _settingsService.Save(_settings);
        UpdateTrayMenuState();
    }

    public void ToggleTaskbarFlyout(Rect pillBounds, Rect taskbarRect)
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        HandleSystemThemeChanged();

        _flyoutPillBounds = pillBounds;
        _flyoutTaskbarRect = taskbarRect;
        _vm.IsMiniMode = false;
        _vm.IsHoverPeeking = false;
        Width = FullWidth;

        _lastFlyoutOpenedUtc = DateTime.UtcNow;
        PositionAsTaskbarFlyout(pillBounds, taskbarRect);
        Show();
        ApplyUnifiedAppearance(_settings);
        UpdateLayout();
        PositionAsTaskbarFlyout(pillBounds, taskbarRect);
        Activate();
    }

    private void PositionAsTaskbarFlyout(Rect pillBounds, Rect taskbarRect)
    {
        _isMorphingWidth = true;
        try
        {
            var workArea = SystemParameters.WorkArea;
            double targetLeft = pillBounds.IsEmpty ? workArea.Left + 10 : pillBounds.Left;
            double anchorBottom = (taskbarRect.IsEmpty ? workArea.Bottom : taskbarRect.Top) - 10.0;
            double h = ActualHeight > 0 ? ActualHeight : 290.0;

            Left = Math.Clamp(targetLeft, workArea.Left + 6, Math.Max(workArea.Left + 6, workArea.Right - Width - 6));
            Top = Math.Clamp(anchorBottom - h, workArea.Top + 8, Math.Max(workArea.Top + 8, workArea.Bottom - h - 8));
        }
        finally
        {
            _isMorphingWidth = false;
        }
    }

    public void SetMiniMode(bool mini)
    {
        // Dynamic Island is temporarily disabled
        mini = false;
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();

        _vm.IsMiniMode = false;
        _vm.IsHoverPeeking = false;
        _settings.IsMiniMode = false;
        UpdateWindowWidthAnchored(FullWidth);
        if (!IsVisible && !_vm.IsTaskbarMode) Show();

        _settingsService.Save(_settings);
        UpdateTrayMenuState();
    }

    public void SetAlwaysOnTop(bool value)
    {
        _vm.AlwaysOnTop = value;
        _settings.AlwaysOnTop = value;
        _settingsService.Save(_settings);
        UpdateTrayMenuState();
    }

    public void SetPaused(bool paused)
    {
        _pollingService.SetPaused(paused);
        _vm.IsPaused = paused;
        UpdateTrayMenuState();
    }

    public void ReloadAfterSetup(IModemProvider? newProvider = null)
    {
        if (newProvider is not null)
            _pollingService.SwitchProvider(newProvider, _settings);
        else
            _pollingService.ApplySettings(_settings, reconnectNow: true);

        _vm.SupportsRadioControl = _pollingService.Provider is IRadioControlProvider;
        _vm.SupportsDeviceControl = _pollingService.Provider is IDeviceControlProvider;
        _vm.LoadSettings(_settings);
        SettingsPasswordBox.Password = _settings.PlainPassword;
        SpeedSparkline.Clear();
        _taskbarPill.ClearChart();
        SyncProfilesToUi();
        UpdateTrayMenuState();
    }

    private void UpdateTrayMenuState()
    {
        _trayService.UpdateMenuLocalization(
            _settings.Language == "fa",
            _settings.AlwaysOnTop,
            _pollingService.IsPaused,
            _settings.IsMiniMode,
            _settings.IsTaskbarMode);
    }

    public async Task ApplyProfileAsync(RadioProfile profile)
    {
        if (_pollingService.Provider is not IRadioControlProvider radio || _vm.IsApplyingProfile)
            return;

        _vm.IsApplyingProfile = true;
        _vm.ProfileStatusMessage = string.Empty;
        StatusAlertBorder.Visibility = Visibility.Collapsed;

        // Suppress false "modem disconnected" notifications while radio resets & re-registers
        _pollingService.SuppressOfflineAlertsFor(TimeSpan.FromSeconds(22));
        _pollingService.SetSuspendedForControl(true);

        try
        {
            await radio.ApplyProfileAsync(profile);

            _settings.ActiveProfileId = profile.Id;
            _settingsService.Save(_settings);
            SyncProfilesToUi();

            // Keep the circular spinner active until the modem actually registers on the new band/cell
            var registered = await WaitForRegistrationAsync(maxWaitMs: 14000);
            if (registered is not null)
            {
                _pollingService.PublishSnapshotDirect(registered);
            }
            else
            {
                // Silent amber indicator (no noisy error text) so user can pick Auto or another profile
                _pollingService.MarkDegradedSilently();
            }
        }
        catch
        {
            // Keep UI calm: no error banner, just amber status dot so user can retry or switch profile
            SyncProfilesToUi();
            _pollingService.MarkDegradedSilently();
        }
        finally
        {
            _pollingService.SetSuspendedForControl(false);
            _pollingService.RequestImmediateRefresh();
            _vm.IsApplyingProfile = false;
        }
    }

    private async Task<ModemSnapshot?> WaitForRegistrationAsync(int maxWaitMs)
    {
        // Give the modem's RF stack an initial settle moment before polling
        await Task.Delay(2500);
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(2000, maxWaitMs - 2500));

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var probe = _pollingService.CreateSnapshotSeed();
                await _pollingService.Provider.PopulateFastMetricsAsync(probe);

                int? rsrp4g = FormatHelper.ParseFirstInt(probe.LteRsrp);
                int? rsrp5g = FormatHelper.ParseFirstInt(probe.NrRsrp);
                bool hasBand = !string.IsNullOrWhiteSpace(probe.LteBand) || !string.IsNullOrWhiteSpace(probe.NrBand);
                bool validSignal = (rsrp4g.HasValue && rsrp4g.Value > -135)
                                   || (rsrp5g.HasValue && rsrp5g.Value > -135)
                                   || probe.SignalBars > 0;

                if (hasBand && validSignal)
                {
                    try { await _pollingService.Provider.PopulateSlowMetricsAsync(probe); } catch { }
                    probe.Health = ConnectionHealth.Online;
                    probe.StatusNote = string.Empty;
                    return probe;
                }
            }
            catch (SessionExpiredException)
            {
                try { await _pollingService.Provider.LoginAsync(); } catch { }
            }
            catch
            {
                // Transient socket reset during RF re-attachment — keep spinning quietly
            }

            await Task.Delay(1100);
        }

        return null;
    }

    public void OpenOptimizerDialog()
    {
        if (_pollingService.Provider is not IRadioControlProvider)
            return;

        _isDialogOpen = true;
        try
        {
            var dialog = new OptimizerWindow(
                _settings,
                _pollingService,
                _profileStore,
                ApplyProfileAsync);

            if (IsVisible) dialog.Owner = this;
            dialog.ShowDialog();

            if (dialog.ProfilesChanged)
                SyncProfilesToUi();
        }
        finally
        {
            _isDialogOpen = false;
        }
    }

    private void UpdateWindowWidthAnchored(double targetWidth)
    {
        if (Math.Abs(Width - targetWidth) < 1) return;

        _isMorphingWidth = true;
        try
        {
            var workArea = SystemParameters.WorkArea;
            double oldWidth = ActualWidth > 0 ? ActualWidth : Width;
            bool nearRightHalf = (Left + oldWidth / 2.0) > (workArea.Left + workArea.Width / 2.0);

            if (nearRightHalf)
            {
                double rightEdge = Left + oldWidth;
                Width = targetWidth;
                Left = Math.Clamp(rightEdge - targetWidth, workArea.Left, Math.Max(workArea.Left, workArea.Right - targetWidth));
            }
            else
            {
                Width = targetWidth;
                Left = Math.Clamp(Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - targetWidth));
            }
        }
        finally
        {
            _isMorphingWidth = false;
        }
    }

    private void SurfaceRoot_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverCloseTimer.Stop();
        if (_vm.IsMiniMode && !_vm.IsTaskbarMode && !_vm.IsHoverPeeking && !_vm.IsExpanded)
            _hoverOpenTimer.Start();
    }

    private void SurfaceRoot_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverOpenTimer.Stop();
        if (_vm.IsMiniMode && !_vm.IsTaskbarMode && _vm.IsHoverPeeking && !_vm.IsExpanded)
            _hoverCloseTimer.Start();
    }

    private void MiniCapsule_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            SetMiniMode(false);
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed && !_vm.LockPosition)
            try { DragMove(); } catch { }
    }

    private void MiniToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        SetMiniMode(!_vm.IsMiniMode);
    }

    private void TaskbarToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        SetTaskbarMode(!_vm.IsTaskbarMode);
    }

    private void TaskbarSettingCheck_Click(object sender, RoutedEventArgs e)
    {
        SetTaskbarMode(!_vm.IsTaskbarMode);
    }

    private void OpenTaskbarCustomization()
    {
        if (!IsVisible)
            ToggleTaskbarFlyout(_taskbarPill.GetPillDipBounds(), _taskbarPill.LastTaskbarRect);

        _vm.IsExpanded = true;
        _vm.SelectedTabIndex = 6; // Settings tab
        TaskbarLayoutExpander.IsExpanded = true;
        Activate();
    }

    private void TaskbarItemChanged_Click(object sender, RoutedEventArgs e)
    {
        var updated = _vm.TaskbarItems
            .Select(r => new TaskbarItemConfig { Id = r.Id, IsVisible = r.IsVisible })
            .ToList();

        // Always keep at least one item visible so the taskbar pill cannot become empty
        if (!updated.Any(x => x.IsVisible) && updated.Count > 0)
            updated[0].IsVisible = true;

        CommitTaskbarLayout(updated);
    }

    private void MoveTaskbarItemUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
            ReorderTaskbarItem(id, delta: -1);
    }

    private void MoveTaskbarItemDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
            ReorderTaskbarItem(id, delta: +1);
    }

    private void ResetTaskbarItems_Click(object sender, RoutedEventArgs e)
    {
        CommitTaskbarLayout(AppSettings.CreateDefaultTaskbarItems());
    }

    private void ReorderTaskbarItem(string id, int delta)
    {
        var list = _vm.TaskbarItems
            .Select(r => new TaskbarItemConfig { Id = r.Id, IsVisible = r.IsVisible })
            .ToList();

        int idx = list.FindIndex(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        int next = idx + delta;
        if (idx < 0 || next < 0 || next >= list.Count)
            return;

        (list[idx], list[next]) = (list[next], list[idx]);
        CommitTaskbarLayout(list);
    }

    private void CommitTaskbarLayout(List<TaskbarItemConfig> items)
    {
        var normalized = AppSettings.NormalizeTaskbarItems(items);
        _settings.TaskbarItems = normalized;
        _settingsService.Save(_settings);
        _vm.RefreshTaskbarItems(normalized, _settings.Language == "fa");
        _taskbarPill.ApplyLayout(normalized);
    }

    private void SyncProfilesToUi()
    {
        _suppressComboApply = true;
        try
        {
            var profiles = _profileStore.GetProfiles();
            _vm.RefreshProfiles(profiles, _settings.ActiveProfileId);
            _vm.RefreshObservedCombos(_profileStore.GetTopObservedCombos());
            _trayService.UpdateProfilesMenu(profiles, _settings.ActiveProfileId);
        }
        finally
        {
            _suppressComboApply = false;
        }
    }

    private async Task ClearProfileStatusDelayedAsync()
    {
        await Task.Delay(3500);
        if (!_vm.IsApplyingProfile)
            _vm.ProfileStatusMessage = string.Empty;
    }

    private void RestoreOrPlaceWindow()
    {
        var workArea = SystemParameters.WorkArea;
        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue)
        {
            Left = Math.Clamp(_settings.WindowLeft.Value, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
            Top = Math.Clamp(_settings.WindowTop.Value, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - 120));
        }
        else
        {
            Left = workArea.Right - Width - 18;
            Top = workArea.Top + 18;
        }
    }

    private void SaveWindowPosition()
    {
        if (!IsLoaded || _isMorphingWidth || _vm.IsTaskbarMode) return;
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settingsService.Save(_settings);
    }

    private void OnSnapshotUpdated(ModemSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _vm.ApplySnapshot(snapshot);
            _vm.RefreshObservedCombos(_profileStore.GetTopObservedCombos());

            StatusAlertBorder.Visibility = string.IsNullOrWhiteSpace(snapshot.StatusNote)
                ? Visibility.Collapsed
                : Visibility.Visible;

            if (snapshot.Health == ConnectionHealth.Online)
            {
                SpeedSparkline.AddSample(snapshot.DownloadBytesPerSec, snapshot.UploadBytesPerSec);
                _taskbarPill.AddSpeedSample(snapshot.DownloadBytesPerSec, snapshot.UploadBytesPerSec);
            }

            _trayService.UpdateFromSnapshot(snapshot);
        });
    }

    private void OnNewSmsReceived(SmsMessageInfo sms)
    {
        if (!_settings.NotifyNewSms) return;
        Dispatcher.BeginInvoke(() =>
        {
            string title = (string)FindResource("Str.NewSmsTitle");
            string preview = sms.Body.Length > 100 ? sms.Body[..100] + "..." : sms.Body;
            _trayService.ShowNotification($"{title} ({sms.Sender})", preview);
        });
    }

    private void OnConnectionHealthChanged(ConnectionHealth newHealth)
    {
        if (!_settings.NotifyConnectionChange) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (newHealth == ConnectionHealth.Offline)
            {
                _trayService.ShowNotification("CellPilot",
                    _settings.Language == "fa" ? "اتصال به مودم قطع شد." : "Connection to modem was lost.",
                    isWarning: true);
            }
            else if (newHealth == ConnectionHealth.Online)
            {
                _trayService.ShowNotification("CellPilot",
                    _settings.Language == "fa" ? "اتصال به مودم برقرار شد." : "Reconnected to modem.");
            }
        });
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && !_vm.LockPosition && !_vm.IsTaskbarMode)
            try { DragMove(); } catch { }
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e) => SetAlwaysOnTop(!_vm.AlwaysOnTop);
    private void RefreshBtn_Click(object sender, RoutedEventArgs e) => _pollingService.RequestImmediateRefresh();
    private void ExpandBtn_Click(object sender, RoutedEventArgs e) => ToggleExpand();
    private void HideBtn_Click(object sender, RoutedEventArgs e) => Hide();
    private void OpenOptimizerBtn_Click(object sender, RoutedEventArgs e) => OpenOptimizerDialog();

    private async void ToggleBlockDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not ConnectedDeviceInfo device)
            return;
        if (_pollingService.Provider is not IDeviceControlProvider devControl)
            return;
        if (string.IsNullOrWhiteSpace(device.MacAddress))
            return;

        bool targetBlock = !device.IsBlocked;
        btn.IsEnabled = false;
        _pollingService.SetSuspendedForControl(true);

        try
        {
            await devControl.SetDeviceBlockedAsync(device.MacAddress, device.DisplayName, targetBlock);

            // Refresh device list immediately so Block/Unblock state flips right away
            var fresh = _pollingService.CreateSnapshotSeed();
            await _pollingService.Provider.PopulateFastMetricsAsync(fresh);
            fresh.Health = ConnectionHealth.Online;
            fresh.StatusNote = string.Empty;
            _pollingService.PublishSnapshotDirect(fresh);
        }
        catch
        {
            // Keep UI calm on transient socket glitch
        }
        finally
        {
            _pollingService.SetSuspendedForControl(false);
            _pollingService.RequestImmediateRefresh();
            btn.IsEnabled = true;
        }
    }

    private async void QuickProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressComboApply || !IsLoaded) return;
        if (QuickProfileCombo.SelectedItem is RadioProfile chosen && chosen.Id != _settings.ActiveProfileId)
            await ApplyProfileAsync(chosen);
    }

    private async void ApplyProfileCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is RadioProfile profile)
            await ApplyProfileAsync(profile);
    }

    private void DeleteProfileCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is RadioProfile profile)
        {
            if (_profileStore.DeleteProfile(profile.Id))
            {
                if (_settings.ActiveProfileId == profile.Id)
                {
                    _settings.ActiveProfileId = "auto-unlock";
                    _settingsService.Save(_settings);
                }
                SyncProfilesToUi();
            }
        }
    }

    private void SaveCurrentProfile_Click(object sender, RoutedEventArgs e)
    {
        var snap = _pollingService.LatestSnapshot;
        var lteBands = FormatHelper.ParseDistinctBands(snap.LteBand);
        var nrBands = FormatHelper.ParseDistinctBands(snap.NrBand);

        string name = string.IsNullOrWhiteSpace(_vm.NewProfileName)
            ? $"Current ({_vm.ActiveBandsSummary})"
            : _vm.NewProfileName.Trim();

        var profile = new RadioProfile
        {
            Name = name,
            Icon = "⭐",
            Tag = "Custom",
            NetworkMode = snap.LockState?.NetworkMode ?? (snap.Has5gSignal ? "5G_4G" : "AUTO"),
            LteBands = lteBands,
            NrBands = nrBands,
            LastRsrp = FormatHelper.ParseFirstInt(snap.LteRsrp),
            LastSinr = FormatHelper.ParseFirstInt(snap.LteSinr),
            LastPingMs = snap.PingMs,
            LastTestedAt = DateTime.Now
        };

        if (_vm.IncludePciOnSaveCurrent)
        {
            string f4 = FormatHelper.FirstSegment(snap.LteFreq);
            string p4 = FormatHelper.FirstSegment(snap.LtePci);
            if (!string.IsNullOrWhiteSpace(f4))
                profile.LteCellLocks.Add(new CellLockEntry { Earfcn = f4, Pci = p4 });

            string f5 = FormatHelper.FirstSegment(snap.NrFreq);
            string p5 = FormatHelper.FirstSegment(snap.NrPci);
            string b5 = FormatHelper.FirstSegment(snap.NrBand);
            if (!string.IsNullOrWhiteSpace(f5) && !string.IsNullOrWhiteSpace(b5))
                profile.NrCellLocks.Add(new CellLockEntry { Earfcn = f5, Pci = p5, Band = b5 });
        }

        _profileStore.UpsertProfile(profile);
        _vm.NewProfileName = string.Empty;
        SyncProfilesToUi();
        _vm.ProfileStatusMessage = _settings.Language == "fa" ? $"پروفایل «{profile.Name}» ذخیره شد." : $"Saved \"{profile.Name}\".";
        _ = ClearProfileStatusDelayedAsync();
    }

    private void SaveCustomProfile_Click(object sender, RoutedEventArgs e)
    {
        var lteBands = FormatHelper.ParseDistinctBands(_vm.NewProfileLteBands);
        var nrBands = FormatHelper.ParseDistinctBands(_vm.NewProfileNrBands);
        string earfcn = _vm.NewProfileEarfcn.Trim();
        string pci = _vm.NewProfilePci.Trim();

        string autoName = lteBands.Count > 0 || nrBands.Count > 0
            ? string.Join("+", nrBands.Select(b => $"n{b}").Concat(lteBands.Select(b => $"B{b}")))
            : (!string.IsNullOrEmpty(earfcn) ? $"Cell F{earfcn}/P{pci}" : "Custom Profile");

        var profile = new RadioProfile
        {
            Name = string.IsNullOrWhiteSpace(_vm.NewProfileName) ? autoName : _vm.NewProfileName.Trim(),
            Icon = "🎛",
            Tag = "Custom",
            NetworkMode = string.IsNullOrWhiteSpace(_vm.NewProfileNetMode) ? "AUTO" : _vm.NewProfileNetMode,
            LteBands = lteBands,
            NrBands = nrBands
        };

        if (!string.IsNullOrWhiteSpace(earfcn))
            profile.LteCellLocks.Add(new CellLockEntry { Earfcn = earfcn, Pci = pci });

        _profileStore.UpsertProfile(profile);
        _vm.NewProfileName = string.Empty;
        _vm.NewProfileLteBands = string.Empty;
        _vm.NewProfileNrBands = string.Empty;
        _vm.NewProfileEarfcn = string.Empty;
        _vm.NewProfilePci = string.Empty;

        SyncProfilesToUi();
        _vm.ProfileStatusMessage = _settings.Language == "fa" ? $"پروفایل «{profile.Name}» ذخیره شد." : $"Saved \"{profile.Name}\".";
        _ = ClearProfileStatusDelayedAsync();
    }

    private void SaveObservedCombo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is PassiveTelemetryEntry entry)
        {
            var profile = _profileStore.ConvertObservedToProfile(entry, _vm.IncludePciOnSaveCurrent);
            _profileStore.UpsertProfile(profile);
            SyncProfilesToUi();
            _vm.ProfileStatusMessage = _settings.Language == "fa" ? $"پروفایل «{profile.Name}» ذخیره شد." : $"Saved \"{profile.Name}\".";
            _ = ClearProfileStatusDelayedAsync();
        }
    }

    private void QuickPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && int.TryParse(btn.Tag?.ToString(), out int tabIndex))
        {
            if (_vm.IsExpanded && _vm.SelectedTabIndex == tabIndex) ToggleExpand();
            else
            {
                _vm.SelectedTabIndex = tabIndex;
                if (!_vm.IsExpanded) ToggleExpand();
            }
        }
    }

    private async void CopyWanIp_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.WanIp) || _vm.WanIp == "—") return;
        try
        {
            System.Windows.Clipboard.SetText(_vm.WanIp);
            _vm.CopiedIpVisible = true;
            await Task.Delay(1800);
            _vm.CopiedIpVisible = false;
        }
        catch { }
    }

    private void SetLang_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string lang)
        {
            _settings.Language = lang;
            _settingsService.Save(_settings);
            App.ApplyUnifiedAppearance(_settings);
        }
    }

    private void SetTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string theme)
        {
            _settings.Theme = theme;
            _settingsService.Save(_settings);
            App.ApplyUnifiedAppearance(_settings);
        }
    }

    private void BlurCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isSyncingAppearance) return;
        _settings.EnableBlur = _vm.EnableBlur;
        _settingsService.Save(_settings);
        App.ApplyUnifiedAppearance(_settings);
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _isSyncingAppearance) return;
        double clamped = Math.Clamp(e.NewValue, 0.35, 1.0);
        if (Math.Abs(_settings.WindowOpacity - clamped) < 0.005) return;

        _settings.WindowOpacity = clamped;
        _settingsService.Save(_settings);
        _taskbarPill.ApplyUnifiedAppearance(_settings);
    }

    private void BehaviorCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _settings.AlwaysOnTop = _vm.AlwaysOnTop;
        _settings.LockPosition = _vm.LockPosition;
        _settings.StartWithWindows = _vm.EditStartWithWindows;
        _settings.NotifyNewSms = _vm.EditNotifySms;
        _settings.NotifyConnectionChange = _vm.EditNotifyDisconnect;

        StartupHelper.SetEnabled(_settings.StartWithWindows);
        _settingsService.Save(_settings);
        UpdateTrayMenuState();
    }

    private void OpenConfigFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settingsService.Save(_settings);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _settingsService.ConfigFilePath,
                UseShellExecute = true
            });
        }
        catch
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{_settingsService.ConfigFilePath}\"",
                    UseShellExecute = true
                });
            }
            catch { }
        }
    }

    private async void SaveSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        bool connectionChanged =
            !string.Equals(_settings.ModemIp, SettingsService.NormalizeHost(_vm.EditModemIp), StringComparison.OrdinalIgnoreCase) ||
            _settings.Username != _vm.EditUsername.Trim() ||
            (!string.IsNullOrEmpty(SettingsPasswordBox.Password) && _settings.PlainPassword != SettingsPasswordBox.Password);

        _settings.ModemIp = SettingsService.NormalizeHost(_vm.EditModemIp);
        _settings.Username = _vm.EditUsername.Trim();
        if (!string.IsNullOrEmpty(SettingsPasswordBox.Password))
            _settings.PlainPassword = SettingsPasswordBox.Password;

        _settings.FastPollSeconds = Math.Clamp(_vm.EditFastPollSeconds, 1, 30);
        _settings.PingHost = string.IsNullOrWhiteSpace(_vm.EditPingHost) ? "1.1.1.1" : _vm.EditPingHost.Trim();
        if (!string.IsNullOrWhiteSpace(_vm.EditSpeedDlUrl))
            _settings.SpeedTestDownloadUrl = _vm.EditSpeedDlUrl.Trim();
        _settings.SpeedTestUploadUrl = _vm.EditSpeedUlUrl.Trim();

        _settings.AlwaysOnTop = _vm.AlwaysOnTop;
        _settings.LockPosition = _vm.LockPosition;
        _settings.WindowOpacity = _vm.WindowOpacity;
        _settings.EnableBlur = _vm.EnableBlur;
        _settings.StartWithWindows = _vm.EditStartWithWindows;
        _settings.NotifyNewSms = _vm.EditNotifySms;
        _settings.NotifyConnectionChange = _vm.EditNotifyDisconnect;

        StartupHelper.SetEnabled(_settings.StartWithWindows);
        _settingsService.Save(_settings);

        if (connectionChanged)
        {
            SpeedSparkline.Clear();
            _taskbarPill.ClearChart();
        }

        _pollingService.ApplySettings(_settings, reconnectNow: connectionChanged);
        _pollingService.RequestImmediateRefresh();
        UpdateTrayMenuState();

        _vm.SettingsFeedback = (string)FindResource("Str.SavedOk");
        await Task.Delay(2200);
        _vm.SettingsFeedback = string.Empty;
    }

    private void OpenEmail_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = $"mailto:{_vm.AuthorEmail}",
                UseShellExecute = true
            });
        }
        catch
        {
            try { System.Windows.Clipboard.SetText(_vm.AuthorEmail); } catch { }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _themeSyncTimer.Stop();
        _pollingService.SnapshotUpdated -= OnSnapshotUpdated;
        _pollingService.NewSmsReceived -= OnNewSmsReceived;
        _pollingService.ConnectionHealthChanged -= OnConnectionHealthChanged;
        try { _taskbarPill.Close(); } catch { }
        base.OnClosed(e);
    }
}
