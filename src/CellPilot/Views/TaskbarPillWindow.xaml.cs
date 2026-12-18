using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CellPilot.Controls;
using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.ViewModels;

namespace CellPilot.Views;

/// <summary>
/// Authentic Windows 11 Fluent Design 2 Taskbar Pill anchored on the left side of the taskbar.
/// Automatically harmonizes with Windows 11's Light/Dark taskbar palette, uses crisp vector glyphs
/// with tabular numerals, and dynamically renders user-selected modules in the user's chosen order.
/// </summary>
public partial class TaskbarPillWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _dockTimer;
    private readonly MiniBarSparkline _miniBars;
    private readonly Dictionary<string, FrameworkElement> _moduleElements = new(StringComparer.OrdinalIgnoreCase);

    private List<TaskbarItemConfig> _currentLayout = AppSettings.CreateDefaultTaskbarItems();
    private string _themePreference = "auto";
    private bool _isDarkTaskbar = true;
    private bool _isActiveMode;
    private bool _contextMenuOpen;
    private ContextMenu? _activeContextMenu;
    private bool _isHovering;
    private bool _isPressed;
    private bool _signalModuleVisible = true;
    private Rect _lastTaskbarRect = Rect.Empty;

    // Native Windows 11 Fluent 2 palette brushes (updated dynamically on theme change)
    private Brush _pillRestingBg = Brushes.Transparent;
    private Brush _pillHoverBg = Brushes.Transparent;
    private Brush _pillPressedBg = Brushes.Transparent;
    private Brush _pillBorderBrush = Brushes.Transparent;
    private Brush _primaryTextBrush = Brushes.White;
    private Brush _secondaryTextBrush = Brushes.LightGray;
    private Brush _chipBgBrush = Brushes.Transparent;
    private Brush _chipBorderBrush = Brushes.Transparent;
    private Brush _dividerBrush = Brushes.Transparent;
    private Brush _dlAccentBrush = Brushes.DeepSkyBlue;
    private Brush _ulAccentBrush = Brushes.MediumAquamarine;
    private Brush _iconMutedBrush = Brushes.Gray;

    public event Action<Rect, Rect>? FlyoutToggleRequested;
    public event Action<RadioProfile>? ProfileSelected;
    public event Action? OptimizerRequested;
    public event Action? CustomizeRequested;
    public event Action? SwitchToDesktopRequested;
    public event Action? SwitchToMiniRequested;
    public event Action<bool>? PauseToggled;
    public event Action? ExitRequested;

    public TaskbarPillWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = _vm;

        _miniBars = new MiniBarSparkline
        {
            Width = 46,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Center
        };

        SourceInitialized += (_, _) => TaskbarNativeHelper.ConfigureOwnedTaskbarOverlay(this);
        Deactivated += (_, _) =>
        {
            if (_activeContextMenu is { IsOpen: true })
                _activeContextMenu.IsOpen = false;
        };

        _dockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _dockTimer.Tick += (_, _) => SyncTaskbarPosition();

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.IsApplyingProfile) or "")
                UpdateFallbackSpinnerVisibility();
        };

        ApplyNativeTaskbarPalette("auto");
        BuildAllModules();
        ApplyLayout(_currentLayout);
    }

    public Rect LastTaskbarRect => _lastTaskbarRect;

    public void SetTaskbarActive(bool active)
    {
        _isActiveMode = active;
        if (active)
        {
            ApplyNativeTaskbarPalette(_themePreference);
            SyncTaskbarPosition(forceTopMost: true);
            _dockTimer.Start();
        }
        else
        {
            _dockTimer.Stop();
            if (IsVisible) Hide();
        }
    }

    public void AddSpeedSample(double downloadBps, double uploadBps)
    {
        _miniBars.AddSample(downloadBps, uploadBps);
    }

    public void ClearChart()
    {
        _miniBars.Clear();
    }

    private double _surfaceOpacity = 0.88;
    private bool _enableBlur = true;

    public void ApplyUnifiedAppearance(AppSettings settings)
    {
        _surfaceOpacity = Math.Clamp(settings.WindowOpacity, 0.35, 1.0);
        _enableBlur = settings.EnableBlur;
        ApplyNativeTaskbarPalette(settings.Theme);
    }

    public void ApplyNativeTaskbarPalette(string themePreference)
    {
        _themePreference = string.IsNullOrWhiteSpace(themePreference) ? "auto" : themePreference;
        bool isDark = App.ResolveTaskbarIsDark(_themePreference);
        _isDarkTaskbar = isDark;

        // Scale stadium pill translucency smoothly with user's Opacity & Blur preferences
        double effectiveOpacity = _enableBlur
            ? Math.Clamp(_surfaceOpacity * 0.92, 0.32, 0.98)
            : Math.Clamp(_surfaceOpacity, 0.40, 1.0);

        byte restA = (byte)Math.Round(effectiveOpacity * 255.0);
        byte hoverA = (byte)Math.Min(255, restA + 18);
        byte pressA = (byte)Math.Min(255, restA + 30);

        if (isDark)
        {
            // Material 3 Expressive Dark stadium pill
            _pillRestingBg = new SolidColorBrush(Color.FromArgb(restA, 0x1E, 0x1F, 0x26));
            _pillHoverBg = new SolidColorBrush(Color.FromArgb(hoverA, 0x2A, 0x2C, 0x36));
            _pillPressedBg = new SolidColorBrush(Color.FromArgb(pressA, 0x34, 0x37, 0x44));
            _pillBorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));

            _primaryTextBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF8));
            _secondaryTextBrush = new SolidColorBrush(Color.FromRgb(0xB4, 0xB8, 0xC9));
            _chipBgBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Min(255, restA + 12), 0x2E, 0x30, 0x3C));
            _chipBorderBrush = Brushes.Transparent;
            _dividerBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            _dlAccentBrush = new SolidColorBrush(Color.FromRgb(0xBD, 0xC6, 0xFF));
            _ulAccentBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0xE3, 0x97));
            _iconMutedBrush = new SolidColorBrush(Color.FromRgb(0xB4, 0xB8, 0xC9));
        }
        else
        {
            // Material 3 Expressive Light stadium pill
            _pillRestingBg = new SolidColorBrush(Color.FromArgb(restA, 0xF5, 0xF6, 0xFC));
            _pillHoverBg = new SolidColorBrush(Color.FromArgb(hoverA, 0xE9, 0xEB, 0xF4));
            _pillPressedBg = new SolidColorBrush(Color.FromArgb(pressA, 0xDC, 0xE0, 0xEE));
            _pillBorderBrush = new SolidColorBrush(Color.FromArgb(0x1C, 0x1A, 0x1C, 0x24));

            _primaryTextBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x24));
            _secondaryTextBrush = new SolidColorBrush(Color.FromRgb(0x52, 0x56, 0x6A));
            _chipBgBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Min(255, restA + 12), 0xE6, 0xE9, 0xF4));
            _chipBorderBrush = Brushes.Transparent;
            _dividerBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0x1A, 0x1C, 0x24));
            _dlAccentBrush = new SolidColorBrush(Color.FromRgb(0x4B, 0x5C, 0xC4));
            _ulAccentBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x8E, 0x3E));
            _iconMutedBrush = new SolidColorBrush(Color.FromRgb(0x52, 0x56, 0x6A));
        }

        // Expose local palette keys so every child module updates instantaneously via DynamicResource
        Resources["TbPrimaryText"] = _primaryTextBrush;
        Resources["TbSecondaryText"] = _secondaryTextBrush;
        Resources["TbChipBg"] = _chipBgBrush;
        Resources["TbChipBorder"] = _chipBorderBrush;
        Resources["TbDivider"] = _dividerBrush;
        Resources["TbDlAccent"] = _dlAccentBrush;
        Resources["TbUlAccent"] = _ulAccentBrush;
        Resources["TbIconMuted"] = _iconMutedBrush;

        PillBorder.BorderBrush = _pillBorderBrush;
        UpdatePillSurfaceBrush();
        _miniBars.SetNativePalette(isDark);
    }

    public void ApplyLayout(IReadOnlyList<TaskbarItemConfig> items)
    {
        _currentLayout = AppSettings.NormalizeTaskbarItems(items.ToList());
        ModulesPanel.Children.Clear();

        var visibleItems = _currentLayout.Where(x => x.IsVisible).ToList();
        if (visibleItems.Count == 0)
            visibleItems.Add(_currentLayout[0]);

        _signalModuleVisible = visibleItems.Any(x => x.Id.Equals("signal", StringComparison.OrdinalIgnoreCase));

        for (int i = 0; i < visibleItems.Count; i++)
        {
            string id = visibleItems[i].Id;
            if (!_moduleElements.TryGetValue(id, out var element))
                continue;

            // Add a delicate Win11 hairline vertical separator before chip-style modules (profile/band) if not first
            if (i > 0 && (id == "profile" || id == "chart"))
            {
                var divider = new Border
                {
                    Width = 1,
                    Height = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 9, 0)
                };
                divider.SetResourceReference(Border.BackgroundProperty, "TbDivider");
                ModulesPanel.Children.Add(divider);
            }

            bool isLast = i == visibleItems.Count - 1;
            element.Margin = isLast ? new Thickness(0) : new Thickness(0, 0, 9, 0);
            ModulesPanel.Children.Add(element);
        }

        UpdateFallbackSpinnerVisibility();
    }

    public Rect GetPillDipBounds()
    {
        double w = ActualWidth > 0 ? ActualWidth : 340;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        return new Rect(Left, Top, w, h);
    }

    private void UpdateFallbackSpinnerVisibility()
    {
        FallbackSpinner.Visibility = (!_signalModuleVisible && _vm.IsApplyingProfile)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void BuildAllModules()
    {
        _moduleElements.Clear();
        _moduleElements["chart"] = BuildChartModule();
        _moduleElements["signal"] = BuildSignalModule();
        _moduleElements["download"] = BuildSpeedModule(isDownload: true);
        _moduleElements["upload"] = BuildSpeedModule(isDownload: false);
        _moduleElements["ping"] = BuildPingModule();
        _moduleElements["temp"] = BuildTempModule();
        _moduleElements["devices"] = BuildDevicesModule();
        _moduleElements["monthly"] = BuildMonthlyModule();
        _moduleElements["sms"] = BuildSmsModule();
        _moduleElements["band"] = BuildBandModule();
        _moduleElements["profile"] = BuildProfileModule();
    }

    private FrameworkElement BuildChartModule()
    {
        var wrap = new Border { VerticalAlignment = VerticalAlignment.Center, Child = _miniBars };
        wrap.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.SecSpeed");
        return wrap;
    }

    private FrameworkElement BuildSignalModule()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // 11x11 Status Dot / Circular Spinner slot
        var statusSlot = new Grid { Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        var dot = new Ellipse { Width = 6.5, Height = 6.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        dot.SetBinding(Shape.FillProperty, new Binding(nameof(MainViewModel.HealthKey)) { Converter = (IValueConverter)Resources["HealthBrush"] });
        dot.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(MainViewModel.IsApplyingProfile)) { Converter = (IValueConverter)Resources["InvBoolToVis"] });

        var spinner = new SpinnerRing { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        spinner.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(MainViewModel.IsApplyingProfile)) { Converter = (IValueConverter)Resources["BoolToVis"] });

        statusSlot.Children.Add(dot);
        statusSlot.Children.Add(spinner);
        panel.Children.Add(statusSlot);

        // Compact Win11 5G / 4G+ badge
        var netBadge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(4.5, 1, 4.5, 1),
            MinWidth = 25,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        netBadge.SetBinding(Border.BackgroundProperty, new Binding(nameof(MainViewModel.Is5gActive)) { Converter = (IValueConverter)Resources["NetBadgeBrush"] });

        var netText = new TextBlock
        {
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        netText.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.NetworkType)));
        netBadge.Child = netText;
        panel.Children.Add(netBadge);

        // Native-style 5-bar cellular signal icon
        var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bars.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(MainViewModel.CompactRsrp)));
        double[] heights = { 3.5, 5.5, 8.0, 10.5, 13.0 };
        string[] propNames = { nameof(MainViewModel.Bar1Active), nameof(MainViewModel.Bar2Active), nameof(MainViewModel.Bar3Active), nameof(MainViewModel.Bar4Active), nameof(MainViewModel.Bar5Active) };
        for (int i = 0; i < 5; i++)
        {
            var bar = new Border
            {
                Width = 2,
                Height = heights[i],
                CornerRadius = new CornerRadius(0.8),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = i < 4 ? new Thickness(0, 0, 1.2, 0) : new Thickness(0)
            };
            bar.SetBinding(Border.BackgroundProperty, new Binding(propNames[i]) { Converter = (IValueConverter)Resources["BarBrush"] });
            bars.Children.Add(bar);
        }
        panel.Children.Add(bars);

        return panel;
    }

    private FrameworkElement BuildSpeedModule(bool isDownload)
    {
        // Fixed width guarantees zero jitter across varying speeds (0K .. 450M)
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Width = isDownload ? 54 : 52
        };
        panel.SetResourceReference(FrameworkElement.ToolTipProperty, isDownload ? "Str.Download" : "Str.Upload");

        var icon = new Path
        {
            Data = Geometry.Parse(isDownload ? "M 4,1.2 L 4,9.8 M 1.4,7.2 L 4,9.8 L 6.6,7.2" : "M 4,9.8 L 4,1.2 M 1.4,3.8 L 4,1.2 L 6.6,3.8"),
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 8,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3, 0)
        };
        icon.SetResourceReference(Shape.StrokeProperty, isDownload ? "TbDlAccent" : "TbUlAccent");

        var text = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbPrimaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(isDownload ? nameof(MainViewModel.MiniDownloadShort) : nameof(MainViewModel.MiniUploadShort)));

        panel.Children.Add(icon);
        panel.Children.Add(text);
        return panel;
    }

    private FrameworkElement BuildPingModule()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 48
        };
        panel.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Ping");

        // Crisp latency pulse vector glyph
        var icon = new Path
        {
            Data = Geometry.Parse("M 0.5,5.5 L 2.8,5.5 L 4.3,1.8 L 6.2,9.2 L 7.8,5.5 L 10.5,5.5"),
            StrokeThickness = 1.25,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 11,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3.5, 0)
        };
        icon.SetResourceReference(Shape.StrokeProperty, "TbDlAccent");

        var text = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbPrimaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.MiniPingShort)));

        panel.Children.Add(icon);
        panel.Children.Add(text);
        return panel;
    }

    private FrameworkElement BuildTempModule()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 38
        };
        panel.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Temperature");

        // Crisp minimal thermometer vector glyph (native Win11 1px stroke style)
        var icon = new Path
        {
            Data = Geometry.Parse("M 5,1.2 A 1.3,1.3 0 0 1 6.3,2.5 V 6.6 A 2.3,2.3 0 1 1 3.7,6.6 V 2.5 A 1.3,1.3 0 0 1 5,1.2 Z"),
            StrokeThickness = 1.2,
            Width = 10,
            Height = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2.5, 0)
        };
        icon.SetResourceReference(Shape.StrokeProperty, "TbIconMuted");

        var text = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.MiniTempShort)));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(MainViewModel.TempQuality)) { Converter = (IValueConverter)Resources["QualityBrush"] });

        panel.Children.Add(icon);
        panel.Children.Add(text);
        return panel;
    }

    private FrameworkElement BuildDevicesModule()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 30
        };
        panel.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Devices");

        // Crisp minimal Win11 laptop/device vector glyph
        var icon = new Path
        {
            Data = Geometry.Parse("M 2,2 H 10 V 7.5 H 2 Z M 0.5,9.5 H 11.5"),
            StrokeThickness = 1.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 12,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3, 0)
        };
        icon.SetResourceReference(Shape.StrokeProperty, "TbIconMuted");

        var text = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbPrimaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.DeviceCount)));

        panel.Children.Add(icon);
        panel.Children.Add(text);
        return panel;
    }

    private FrameworkElement BuildMonthlyModule()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.MonthlyTotal");

        // Crisp Win11 circular data-usage vector glyph
        var icon = new Path
        {
            Data = Geometry.Parse("M 5.5,1 A 4.5,4.5 0 1 0 10,5.5 H 5.5 Z M 7,1.4 A 4.3,4.3 0 0 1 9.6,4 H 7 Z"),
            StrokeThickness = 1.15,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 11,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3.5, 0)
        };
        icon.SetResourceReference(Shape.StrokeProperty, "TbIconMuted");

        var text = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbPrimaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.MonthlyFlowCompact)));

        panel.Children.Add(icon);
        panel.Children.Add(text);
        return panel;
    }

    private FrameworkElement BuildSmsModule()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Sms");

        // Crisp Win11 mail envelope vector glyph
        var icon = new Path
        {
            Data = Geometry.Parse("M 1,2.2 H 11 V 8.8 H 1 Z M 1,2.4 L 6,6 L 11,2.4"),
            StrokeThickness = 1.15,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 12,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3.5, 0)
        };
        icon.SetResourceReference(Shape.StrokeProperty, "TbIconMuted");

        var text = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbPrimaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.SmsUnreadCount)));

        var dot = new Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0)
        };
        dot.SetResourceReference(Shape.FillProperty, "PoorBrush");
        dot.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(MainViewModel.HasUnreadSms)) { Converter = (IValueConverter)Resources["BoolToVis"] });

        panel.Children.Add(icon);
        panel.Children.Add(text);
        panel.Children.Add(dot);
        return panel;
    }

    private FrameworkElement BuildBandModule()
    {
        var chip = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            MaxWidth = 84,
            VerticalAlignment = VerticalAlignment.Center
        };
        chip.SetResourceReference(Border.BackgroundProperty, "TbChipBg");
        chip.SetResourceReference(Border.BorderBrushProperty, "TbChipBorder");
        chip.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(MainViewModel.ActiveBandsSummary)));

        var text = new TextBlock
        {
            FontSize = 10,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbSecondaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.ActiveBandsSummary)));

        chip.Child = text;
        return chip;
    }

    private FrameworkElement BuildProfileModule()
    {
        var chip = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        chip.SetResourceReference(Border.BackgroundProperty, "TbChipBg");
        chip.SetResourceReference(Border.BorderBrushProperty, "TbChipBorder");
        chip.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(MainViewModel.ActiveProfileTitle)));

        var text = new TextBlock
        {
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TbPrimaryText");
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.ActiveProfileTitle)));

        chip.Child = text;
        return chip;
    }

    private void SyncTaskbarPosition(bool forceTopMost = false)
    {
        if (!_isActiveMode)
            return;

        // Auto-refresh native palette if user toggled Windows Day/Night theme in Auto mode
        if (string.Equals(_themePreference, "auto", StringComparison.OrdinalIgnoreCase))
        {
            bool nowDark = App.ResolveTaskbarIsDark("auto");
            if (nowDark != _isDarkTaskbar)
                ApplyNativeTaskbarPalette("auto");
        }

        if (TaskbarNativeHelper.IsFullscreenAppActive(this) || !TaskbarNativeHelper.TryGetTaskbarBounds(out Rect tbRect))
        {
            if (IsVisible && !_contextMenuOpen)
                Hide();
            return;
        }

        _lastTaskbarRect = tbRect;

        double targetLeft = tbRect.Left + 10.0;
        double targetTop = tbRect.Top + Math.Max(0.0, (tbRect.Height - Height) / 2.0);

        if (Math.Abs(Left - targetLeft) > 0.5) Left = targetLeft;
        if (Math.Abs(Top - targetTop) > 0.5) Top = targetTop;

        bool justShown = false;
        if (!IsVisible)
        {
            Show();
            justShown = true;
        }

        if (!_contextMenuOpen)
            TaskbarNativeHelper.EnsureOwnedAboveTaskbar(this, force: forceTopMost || justShown);
    }

    private void UpdatePillSurfaceBrush()
    {
        if (_isPressed) PillBorder.Background = _pillPressedBg;
        else if (_isHovering) PillBorder.Background = _pillHoverBg;
        else PillBorder.Background = _pillRestingBg;
    }

    private void PillBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovering = true;
        UpdatePillSurfaceBrush();
    }

    private void PillBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isHovering = false;
        _isPressed = false;
        UpdatePillSurfaceBrush();
    }

    private void PillBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isPressed = true;
        UpdatePillSurfaceBrush();
    }

    private void PillBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isPressed = false;
        UpdatePillSurfaceBrush();
        e.Handled = true;
        FlyoutToggleRequested?.Invoke(GetPillDipBounds(), _lastTaskbarRect);
    }

    private void PillBorder_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenQuickContextMenu();
    }

    private void OpenQuickContextMenu()
    {
        if (_activeContextMenu is { IsOpen: true })
            _activeContextMenu.IsOpen = false;

        bool isFa = _vm.AppFlowDirection == System.Windows.FlowDirection.RightToLeft;
        var itemStyle = TryFindResource("M3MenuItemStyle") as Style;
        var menuStyle = TryFindResource("M3ContextMenuStyle") as Style;

        MenuItem MakeItem(string header, bool isEnabled = true, bool isCheckable = false, bool isChecked = false, FontWeight? weight = null)
        {
            var mi = new MenuItem
            {
                Header = header,
                IsEnabled = isEnabled,
                IsCheckable = isCheckable,
                IsChecked = isChecked
            };
            if (itemStyle is not null) mi.Style = itemStyle;
            if (weight.HasValue) mi.FontWeight = weight.Value;
            return mi;
        }

        Separator MakeSep() => new()
        {
            Height = 1,
            Margin = new Thickness(10, 4, 10, 4),
            Background = _dividerBrush
        };

        var menu = new ContextMenu
        {
            PlacementTarget = PillBorder,
            Placement = PlacementMode.Top,
            StaysOpen = false,
            FlowDirection = _vm.AppFlowDirection
        };
        if (menuStyle is not null) menu.Style = menuStyle;

        menu.Items.Add(MakeItem(isFa ? "تغییر سریع پروفایل شبکه" : "Quick Radio Profile", isEnabled: false, weight: FontWeights.SemiBold));

        string? activeId = _vm.ActiveProfile?.Id;
        foreach (var profile in _vm.Profiles)
        {
            var captured = profile;
            var item = MakeItem(
                profile.DisplayTitle,
                isEnabled: _vm.CanApplyProfile,
                isCheckable: false,
                isChecked: string.Equals(profile.Id, activeId, StringComparison.OrdinalIgnoreCase));
            item.Click += (_, _) => ProfileSelected?.Invoke(captured);
            menu.Items.Add(item);
        }

        menu.Items.Add(MakeSep());

        var customizeItem = MakeItem(isFa ? "⚙ شخصی‌سازی گزینه‌ها و چیدمان تسک‌بار..." : "⚙ Customize Taskbar Pill...");
        customizeItem.Click += (_, _) => CustomizeRequested?.Invoke();
        menu.Items.Add(customizeItem);

        var optItem = MakeItem(isFa ? "✨ بهینه‌ساز هوشمند باند و PCI..." : "✨ Smart RF Optimizer...", isEnabled: _vm.CanApplyProfile);
        optItem.Click += (_, _) => OptimizerRequested?.Invoke();
        menu.Items.Add(optItem);

        menu.Items.Add(MakeSep());

        var desktopItem = MakeItem(isFa ? "🪟 خروج از تسک‌بار (ویجت دسکتاپ)" : "🪟 Switch to Desktop Widget");
        desktopItem.Click += (_, _) => SwitchToDesktopRequested?.Invoke();
        menu.Items.Add(desktopItem);

        menu.Items.Add(MakeSep());

        var pauseItem = MakeItem(isFa ? "توقف موقت دریافت اطلاعات" : "Pause Polling", isCheckable: true, isChecked: _vm.IsPaused);
        pauseItem.Click += (_, _) => PauseToggled?.Invoke(pauseItem.IsChecked);
        menu.Items.Add(pauseItem);

        var exitItem = MakeItem(isFa ? "خروج" : "Exit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(exitItem);

        _activeContextMenu = menu;
        menu.Opened += (_, _) => _contextMenuOpen = true;
        menu.Closed += (_, _) =>
        {
            _contextMenuOpen = false;
            if (ReferenceEquals(_activeContextMenu, menu))
                _activeContextMenu = null;
            TaskbarNativeHelper.RestoreAfterContextMenu(this);
        };

        TaskbarNativeHelper.PrepareForContextMenu(this);
        Activate();
        menu.IsOpen = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _dockTimer.Stop();
        TaskbarNativeHelper.DetachOwner(this);
        base.OnClosed(e);
    }
}
