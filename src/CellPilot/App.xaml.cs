using System.Threading;
using System.Windows;
using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.Providers;
using CellPilot.Services;
using CellPilot.Views;

namespace CellPilot;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService _settingsService = null!;
    private ProfileStoreService _profileStore = null!;
    private AppSettings _settings = null!;
    private IModemProvider _provider = null!;
    private ModemPollingService _pollingService = null!;
    private TrayIconService _trayService = null!;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "CellPilot_SingleInstance_Mutex_v1", out bool isNewInstance);
        if (!isNewInstance)
        {
            Shutdown();
            return;
        }

        _settingsService = new SettingsService();
        _settings = _settingsService.Load();
        _profileStore = new ProfileStoreService(_settingsService.DataDirectory);

        ApplyTheme(_settings.Theme);
        ApplyLanguage(_settings.Language);

        if (!_settings.HasCredentials)
        {
            var setup = new SetupWindow(_settings);
            if (setup.ShowDialog() != true)
            {
                Shutdown();
                return;
            }
            _settingsService.Save(_settings);
        }

        _provider = ModemProviderRegistry.Create(_settings.ProviderId);
        _pollingService = new ModemPollingService(_provider, _profileStore);
        _trayService = new TrayIconService();
        _mainWindow = new MainWindow(_settings, _settingsService, _profileStore, _pollingService, _trayService);
        _mainWindow.ExitRequested += ShutdownCleanly;

        _trayService.ToggleVisibilityRequested += () => Dispatcher.Invoke(() => _mainWindow?.ToggleVisibility());
        _trayService.TaskbarModeToggled += enabled => Dispatcher.Invoke(() => _mainWindow?.SetTaskbarMode(enabled));
        _trayService.MiniModeToggled += mini => Dispatcher.Invoke(() =>
        {
            if (_mainWindow is null) return;
            if (!mini && !_mainWindow.IsVisible && !_settings.IsTaskbarMode) { _mainWindow.Show(); _mainWindow.Activate(); }
            _mainWindow.SetMiniMode(mini);
        });
        _trayService.ToggleExpandRequested += () => Dispatcher.Invoke(() =>
        {
            if (_mainWindow is null) return;
            if (!_mainWindow.IsVisible)
            {
                if (_settings.IsTaskbarMode) _mainWindow.ToggleVisibility();
                else { _mainWindow.Show(); _mainWindow.Activate(); }
            }
            _mainWindow.ToggleExpand();
        });
        _trayService.ProfileSelected += profile => Dispatcher.Invoke(async () =>
        {
            if (_mainWindow is not null)
                await _mainWindow.ApplyProfileAsync(profile);
        });
        _trayService.OptimizerRequested += () => Dispatcher.Invoke(() =>
        {
            if (_mainWindow is null) return;
            _mainWindow.OpenOptimizerDialog();
        });
        _trayService.AlwaysOnTopToggled += val => Dispatcher.Invoke(() => _mainWindow?.SetAlwaysOnTop(val));
        _trayService.PauseToggled += paused => Dispatcher.Invoke(() => _mainWindow?.SetPaused(paused));
        _trayService.SetupRequested += () => Dispatcher.Invoke(OpenSetupFromTray);
        _trayService.ExitRequested += () => Dispatcher.Invoke(ShutdownCleanly);

        MainWindow = _mainWindow;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        _mainWindow.InitializeTaskbarModeOnStartup();
        _pollingService.Start(_settings);
    }

    private void OnSystemPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
        {
            Dispatcher.BeginInvoke(() => _mainWindow?.HandleSystemThemeChanged());
        }
    }

    private void OpenSetupFromTray()
    {
        string prevProviderId = _settings.ProviderId;
        var setup = new SetupWindow(_settings);
        if (_mainWindow is { IsVisible: true })
            setup.Owner = _mainWindow;

        if (setup.ShowDialog() == true)
        {
            _settingsService.Save(_settings);
            IModemProvider? newProvider = null;
            if (!string.Equals(prevProviderId, _settings.ProviderId, StringComparison.OrdinalIgnoreCase))
            {
                var old = _provider;
                newProvider = ModemProviderRegistry.Create(_settings.ProviderId);
                _provider = newProvider;
                _ = Task.Run(async () => { await old.LogoutAsync(); old.Dispose(); });
            }
            _mainWindow?.ReloadAfterSetup(newProvider);
        }
    }

    private async void ShutdownCleanly()
    {
        try
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _pollingService?.Stop();
            await _provider.LogoutAsync();
        }
        catch { }
        finally
        {
            _trayService?.Dispose();
            _pollingService?.Dispose();
            _provider?.Dispose();
            _singleInstanceMutex?.Dispose();
            Shutdown();
        }
    }

    public static bool ResolveIsDark(string theme) => theme?.ToLowerInvariant() switch
    {
        "light" => false,
        "dark" => true,
        _ => !WindowSurfaceHelper.IsWindowsLightTheme()
    };

    public static bool ResolveTaskbarIsDark(string theme) => theme?.ToLowerInvariant() switch
    {
        "light" => false,
        "dark" => true,
        _ => !WindowSurfaceHelper.IsWindowsTaskbarLightTheme()
    };

    public static void ApplyUnifiedAppearance(AppSettings settings)
    {
        ApplyTheme(settings.Theme);
        ApplyLanguage(settings.Language);

        var app = Current;
        if (app is null) return;

        bool isDark = ResolveIsDark(settings.Theme);
        var flow = string.Equals(settings.Language, "fa", StringComparison.OrdinalIgnoreCase)
            ? System.Windows.FlowDirection.RightToLeft
            : System.Windows.FlowDirection.LeftToRight;

        foreach (Window win in app.Windows)
        {
            if (win is MainWindow mw)
            {
                mw.ApplyUnifiedAppearance(settings);
            }
            else if (win is TaskbarPillWindow pill)
            {
                pill.ApplyUnifiedAppearance(settings);
            }
            else if (win is SetupWindow setup)
            {
                setup.ApplyUnifiedAppearance(settings, isDark, flow);
            }
            else if (win is OptimizerWindow opt)
            {
                opt.ApplyUnifiedAppearance(settings, isDark, flow);
            }
        }
    }

    public static void ApplyTheme(string theme)
    {
        string uri = ResolveIsDark(theme) ? "Resources/Theme.Dark.xaml" : "Resources/Theme.Light.xaml";
        ReplaceMergedDictionary("Resources/Theme.", uri);
    }

    public static void ApplyLanguage(string language)
    {
        string uri = string.Equals(language, "fa", StringComparison.OrdinalIgnoreCase)
            ? "Resources/Strings.fa.xaml"
            : "Resources/Strings.en.xaml";
        ReplaceMergedDictionary("Resources/Strings.", uri);
    }

    private static void ReplaceMergedDictionary(string prefix, string newRelativeUri)
    {
        var app = Current;
        if (app is null) return;

        var dicts = app.Resources.MergedDictionaries;
        int index = -1;
        for (int i = 0; i < dicts.Count; i++)
        {
            if (dicts[i].Source?.OriginalString.Contains(prefix, StringComparison.OrdinalIgnoreCase) == true)
            {
                index = i;
                break;
            }
        }

        var next = new ResourceDictionary { Source = new Uri(newRelativeUri, UriKind.Relative) };
        if (index >= 0) dicts[index] = next;
        else dicts.Insert(0, next);
    }
}
