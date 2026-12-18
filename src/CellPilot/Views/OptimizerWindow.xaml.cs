using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.Services;

namespace CellPilot.Views;

public partial class OptimizerWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ModemPollingService _pollingService;
    private readonly ProfileStoreService _profileStore;
    private readonly Func<RadioProfile, Task> _applyProfileCallback;

    private readonly ObservableCollection<BenchmarkCandidateResult> _results = new();
    private readonly ObservableCollection<RadioProfile> _suggestions = new();
    private CancellationTokenSource? _cts;
    private bool _isRunning;

    public bool ProfilesChanged { get; private set; }

    public OptimizerWindow(
        AppSettings settings,
        ModemPollingService pollingService,
        ProfileStoreService profileStore,
        Func<RadioProfile, Task> applyProfileCallback)
    {
        InitializeComponent();

        _settings = settings;
        _pollingService = pollingService;
        _profileStore = profileStore;
        _applyProfileCallback = applyProfileCallback;

        FlowDirection = settings.Language == "fa"
            ? System.Windows.FlowDirection.RightToLeft
            : System.Windows.FlowDirection.LeftToRight;

        SurfaceBackdrop.Opacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);
        SourceInitialized += (_, _) =>
        {
            WindowSurfaceHelper.ApplyMaterialBackdrop(this, App.ResolveIsDark(_settings.Theme), _settings.EnableBlur, hideFromAltTab: false);
        };

        ResultsItems.ItemsSource = _results;
        SuggestionsItems.ItemsSource = _suggestions;
    }

    public void ApplyUnifiedAppearance(AppSettings settings, bool isDark, System.Windows.FlowDirection flow)
    {
        FlowDirection = flow;
        SurfaceBackdrop.Opacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);
        WindowSurfaceHelper.ApplyMaterialBackdrop(this, isDark, settings.EnableBlur, hideFromAltTab: false);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            try { DragMove(); } catch { }
    }

    private async void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isRunning) return;

        _results.Clear();
        _suggestions.Clear();
        SuggestionsSection.Visibility = Visibility.Collapsed;
        FooterStatusText.Text = string.Empty;

        int speedSec = 4;
        if (DurationCombo.SelectedItem is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int parsed))
            speedSec = parsed;

        var options = new OptimizerOptions
        {
            TestIndividualLteBands = ChkIndividual4g.IsChecked == true,
            TestAutoCaCombos = ChkAutoCa.IsChecked == true,
            Test5gCombos = Chk5g.IsChecked == true,
            ScanAndTestTopCells = ChkScanCells.IsChecked == true,
            SpeedTestSeconds = speedSec
        };

        SetRunningState(true);
        _cts = new CancellationTokenSource();
        _pollingService.SetSuspendedForControl(true);

        var progress = new Progress<BenchmarkProgress>(p =>
        {
            PhaseText.Text = p.Phase;
            DetailText.Text = p.Detail;
            StepCounterText.Text = p.TotalSteps > 0 ? $"{p.CurrentStep} / {p.TotalSteps}" : "";
            BenchProgressBar.Value = p.Percent;
        });

        try
        {
            using var speedTest = new SpeedTestService();
            var optimizer = new RadioOptimizerService(_pollingService.Provider, speedTest);

            var output = await optimizer.RunOptimizationAsync(
                _settings,
                options,
                progress,
                candidateResult => Dispatcher.BeginInvoke(() => _results.Add(candidateResult)),
                _cts.Token);

            foreach (var suggested in output.SuggestedProfiles)
                _suggestions.Add(suggested);

            if (_suggestions.Count > 0)
                SuggestionsSection.Visibility = Visibility.Visible;

            FooterStatusText.Text = output.WasCancelled
                ? (_settings.Language == "fa" ? "بنچمارک متوقف شد و تنظیمات قبلی بازگردانده شد." : "Benchmark cancelled — previous modem settings restored.")
                : (_settings.Language == "fa" ? $"بنچمارک کامل شد ({_results.Count} تست). پروفایل دلخواه را ذخیره کنید!" : $"Benchmark complete ({_results.Count} tested). Save or apply any suggested profile!");
        }
        catch (Exception ex)
        {
            FooterStatusText.Text = ex.Message;
        }
        finally
        {
            _pollingService.SetSuspendedForControl(false);
            _pollingService.RequestImmediateRefresh();
            _cts?.Dispose();
            _cts = null;
            SetRunningState(false);
        }
    }

    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        StopBtn.IsEnabled = false;
        _cts?.Cancel();
    }

    private void SaveSuggested_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is RadioProfile profile)
        {
            _profileStore.UpsertProfile(profile);
            ProfilesChanged = true;
            FooterStatusText.Text = _settings.Language == "fa"
                ? $"پروفایل «{profile.Name}» ذخیره شد."
                : $"Saved profile \"{profile.Name}\".";
        }
    }

    private async void SaveAndApplySuggested_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is RadioProfile profile)
        {
            btn.IsEnabled = false;
            _profileStore.UpsertProfile(profile);
            ProfilesChanged = true;

            FooterStatusText.Text = (string)FindResource("Str.ApplyingProfile");
            await _applyProfileCallback(profile);
            FooterStatusText.Text = (string)FindResource("Str.ProfileApplied");
            btn.IsEnabled = true;
        }
    }

    private void SaveCandidateRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is BenchmarkCandidateResult row)
        {
            var profile = new RadioProfile
            {
                Name = row.Label,
                Icon = "⭐",
                Tag = "Custom",
                IsBuiltInUnlock = row.CandidateProfile.IsBuiltInUnlock,
                NetworkMode = row.CandidateProfile.NetworkMode,
                LteBands = new List<int>(row.CandidateProfile.LteBands),
                NrBands = new List<int>(row.CandidateProfile.NrBands),
                LteCellLocks = row.CandidateProfile.LteCellLocks.Select(c => new CellLockEntry { Earfcn = c.Earfcn, Pci = c.Pci, Band = c.Band }).ToList(),
                NrCellLocks = row.CandidateProfile.NrCellLocks.Select(c => new CellLockEntry { Earfcn = c.Earfcn, Pci = c.Pci, Band = c.Band }).ToList(),
                LastDownloadMbps = row.Succeeded ? row.DownloadMbps : null,
                LastUploadMbps = row.Succeeded ? row.UploadMbps : null,
                LastPingMs = row.PingMs,
                LastRsrp = row.Rsrp,
                LastSinr = row.Sinr,
                LastTestedAt = DateTime.Now
            };

            _profileStore.UpsertProfile(profile);
            ProfilesChanged = true;
            FooterStatusText.Text = _settings.Language == "fa"
                ? $"پروفایل «{profile.Name}» ذخیره شد."
                : $"Saved profile \"{profile.Name}\".";
        }
    }

    private void SetRunningState(bool running)
    {
        _isRunning = running;
        StartBtn.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        StopBtn.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        StopBtn.IsEnabled = true;
        ProgressCard.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

        ChkIndividual4g.IsEnabled = !running;
        ChkAutoCa.IsEnabled = !running;
        Chk5g.IsEnabled = !running;
        ChkScanCells.IsEnabled = !running;
        DurationCombo.IsEnabled = !running;
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isRunning)
            _cts?.Cancel();
        Close();
    }
}
