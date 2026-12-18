using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.Providers;
using CellPilot.Services;

namespace CellPilot.Views;

public partial class SetupWindow : Window
{
    private readonly AppSettings _settings;
    private bool _passwordVisible;

    public SetupWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        ProviderCombo.ItemsSource = ModemProviderRegistry.All;
        var selected = ModemProviderRegistry.GetOrDefault(settings.ProviderId);
        ProviderCombo.SelectedItem = selected;

        IpTextBox.Text = string.IsNullOrWhiteSpace(settings.ModemIp) ? selected.DefaultIp : settings.ModemIp;
        UserTextBox.Text = string.IsNullOrWhiteSpace(settings.Username) ? selected.DefaultUsername : settings.Username;
        PasswordBox.Password = settings.PlainPassword;
        VisiblePasswordBox.Text = settings.PlainPassword;
        SurfaceBackdrop.Opacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);

        SourceInitialized += (_, _) =>
        {
            WindowSurfaceHelper.ApplyMaterialBackdrop(this, App.ResolveIsDark(_settings.Theme), _settings.EnableBlur, hideFromAltTab: false);
        };

        ApplyFlowDirection();
    }

    private string CurrentPassword => _passwordVisible ? VisiblePasswordBox.Text : PasswordBox.Password;

    private ProviderDescriptor SelectedDescriptor =>
        ProviderCombo.SelectedItem as ProviderDescriptor ?? ModemProviderRegistry.GetOrDefault(null);

    public void ApplyUnifiedAppearance(AppSettings settings, bool isDark, System.Windows.FlowDirection flow)
    {
        FlowDirection = flow;
        SurfaceBackdrop.Opacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);
        WindowSurfaceHelper.ApplyMaterialBackdrop(this, isDark, settings.EnableBlur, hideFromAltTab: false);
    }

    private void ApplyFlowDirection()
    {
        FlowDirection = _settings.Language == "fa"
            ? System.Windows.FlowDirection.RightToLeft
            : System.Windows.FlowDirection.LeftToRight;
    }

    private void ProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var desc = SelectedDescriptor;
        if (string.IsNullOrWhiteSpace(IpTextBox.Text)) IpTextBox.Text = desc.DefaultIp;
        if (string.IsNullOrWhiteSpace(UserTextBox.Text)) UserTextBox.Text = desc.DefaultUsername;
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            try { DragMove(); } catch { }
    }

    private void LangBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Language = _settings.Language == "fa" ? "en" : "fa";
        App.ApplyUnifiedAppearance(_settings);
        ApplyFlowDirection();
    }

    private void TogglePwdBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_passwordVisible)
        {
            PasswordBox.Password = VisiblePasswordBox.Text;
            VisiblePasswordBox.Visibility = Visibility.Collapsed;
            PasswordBox.Visibility = Visibility.Visible;
            _passwordVisible = false;
        }
        else
        {
            VisiblePasswordBox.Text = PasswordBox.Password;
            PasswordBox.Visibility = Visibility.Collapsed;
            VisiblePasswordBox.Visibility = Visibility.Visible;
            _passwordVisible = true;
        }
    }

    private async void TestBtn_Click(object sender, RoutedEventArgs e) => await RunTestAsync(saveOnSuccess: false);
    private async void SaveBtn_Click(object sender, RoutedEventArgs e) => await RunTestAsync(saveOnSuccess: true);

    private async Task RunTestAsync(bool saveOnSuccess)
    {
        string ip = SettingsService.NormalizeHost(IpTextBox.Text);
        string user = UserTextBox.Text.Trim();
        string pass = CurrentPassword;
        var desc = SelectedDescriptor;

        if (string.IsNullOrWhiteSpace(ip) || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
        {
            ShowStatus(
                _settings.Language == "fa"
                    ? "لطفاً آدرس IP، نام کاربری و رمز عبور مودم را کامل وارد کنید."
                    : "Please enter the modem IP address, username, and password.",
                isError: true);
            return;
        }

        SetBusy(true);
        ShowStatus((string)FindResource("Str.Testing"), isError: false);

        ConnectionTestResult result;
        using (var testProvider = desc.Factory())
        {
            result = await testProvider.TestConnectionAsync(ip, user, pass);
        }

        SetBusy(false);

        if (result.Success)
        {
            string prefix = (string)FindResource("Str.ConnectedDetected");
            string info = string.IsNullOrWhiteSpace(result.Firmware)
                ? result.Model
                : $"{result.Model} (FW {result.Firmware})";
            ShowStatus($"{prefix} {info}", isError: false, isSuccess: true);

            if (saveOnSuccess)
            {
                _settings.ProviderId = desc.Id;
                _settings.ModemIp = ip;
                _settings.Username = user;
                _settings.PlainPassword = pass;
                DialogResult = true;
                Close();
            }
        }
        else
        {
            ShowStatus(result.Message, isError: true);
        }
    }

    private void SetBusy(bool busy)
    {
        ProviderCombo.IsEnabled = !busy;
        TestBtn.IsEnabled = !busy;
        SaveBtn.IsEnabled = !busy;
        IpTextBox.IsEnabled = !busy;
        UserTextBox.IsEnabled = !busy;
        PasswordBox.IsEnabled = !busy;
        VisiblePasswordBox.IsEnabled = !busy;
    }

    private void ShowStatus(string message, bool isError, bool isSuccess = false)
    {
        StatusBanner.Visibility = Visibility.Visible;
        StatusText.Text = message;

        if (isError) StatusText.Foreground = (System.Windows.Media.Brush)FindResource("PoorBrush");
        else if (isSuccess) StatusText.Foreground = (System.Windows.Media.Brush)FindResource("GoodBrush");
        else StatusText.Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush");
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
