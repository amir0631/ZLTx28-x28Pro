using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CellPilot.Helpers;

public sealed class BoolToVisConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && (Invert ? v != Visibility.Visible : v == Visibility.Visible);
}

public sealed class NonEmptyStringToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && !string.IsNullOrWhiteSpace(s) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

public sealed class TabIndexToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int idx && parameter is string s && int.TryParse(s, out int expected))
            return idx == expected ? Visibility.Visible : Visibility.Collapsed;
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

public sealed class TabIndexToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int idx && parameter is string s && int.TryParse(s, out int expected))
            return idx == expected;
        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b && b && parameter is string s && int.TryParse(s, out int expected))
            return expected;
        return System.Windows.Data.Binding.DoNothing;
    }
}

public sealed class QualityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string key = (value as string)?.ToLowerInvariant() switch
        {
            "good" => "GoodBrush",
            "fair" => "FairBrush",
            "poor" => "PoorBrush",
            _ => "TextPrimaryBrush"
        };
        return System.Windows.Application.Current?.TryFindResource(key)
            ?? System.Windows.Media.Brushes.LightGray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

public sealed class HealthToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string key = (value as string) switch
        {
            "Online" => "GoodBrush",
            "SessionConflict" or "Paused" or "Degraded" => "FairBrush",
            "Offline" => "PoorBrush",
            _ => "AccentBrush"
        };
        return System.Windows.Application.Current?.TryFindResource(key)
            ?? System.Windows.Media.Brushes.DeepSkyBlue;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

public sealed class BarActiveToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool active = value is bool b && b;
        if (string.Equals(parameter as string, "OnSecondary", StringComparison.OrdinalIgnoreCase))
        {
            var fg = System.Windows.Application.Current?.TryFindResource("OnSecondaryContainerBrush")
                     as System.Windows.Media.SolidColorBrush;
            if (fg is not null)
            {
                if (active) return fg;
                var c = fg.Color;
                return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(72, c.R, c.G, c.B));
            }
        }

        string key = active ? "AccentBrush" : "BorderSubtleBrush";
        return System.Windows.Application.Current?.TryFindResource(key)
            ?? System.Windows.Media.Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

public sealed class NetTypeToBadgeBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool is5g = value is bool b && b;
        string key = is5g ? "Badge5gBrush" : "Badge4gBrush";
        return System.Windows.Application.Current?.TryFindResource(key)
            ?? System.Windows.Media.Brushes.DodgerBlue;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}
