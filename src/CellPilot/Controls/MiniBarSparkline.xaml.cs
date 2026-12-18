using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CellPilot.Controls;

/// <summary>
/// Compact Windows 11 vertical-bar live throughput equalizer for the Taskbar Pill
/// (10 live Download bars in Win11 Blue + 5 live Upload bars in Fluent Teal over hairline tracks).
/// </summary>
public partial class MiniBarSparkline : System.Windows.Controls.UserControl
{
    private const int DlBars = 10;
    private const int UlBars = 5;

    private readonly double[] _dlHistory = new double[DlBars];
    private readonly double[] _ulHistory = new double[UlBars];
    private bool _isDarkTaskbar = true;

    public MiniBarSparkline()
    {
        InitializeComponent();
        Loaded += (_, _) => Redraw();
        SizeChanged += (_, _) => Redraw();
    }

    public void SetNativePalette(bool isDarkTaskbar)
    {
        _isDarkTaskbar = isDarkTaskbar;
        Redraw();
    }

    public void AddSample(double downloadBps, double uploadBps)
    {
        Array.Copy(_dlHistory, 1, _dlHistory, 0, DlBars - 1);
        _dlHistory[DlBars - 1] = Math.Max(0, downloadBps);

        Array.Copy(_ulHistory, 1, _ulHistory, 0, UlBars - 1);
        _ulHistory[UlBars - 1] = Math.Max(0, uploadBps);

        Redraw();
    }

    public void Clear()
    {
        Array.Clear(_dlHistory);
        Array.Clear(_ulHistory);
        Redraw();
    }

    public void Redraw()
    {
        BarCanvas.Children.Clear();

        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (w <= 4 || h <= 4) return;

        double maxDl = Math.Max(_dlHistory.Max(), 128 * 1024.0);
        double maxUl = Math.Max(_ulHistory.Max(), 64 * 1024.0);

        // Material 3 Expressive Indigo & Botanical Green equalizer palette
        Color dlColor = _isDarkTaskbar ? Color.FromRgb(189, 198, 255) : Color.FromRgb(75, 92, 196);
        Color ulColor = _isDarkTaskbar ? Color.FromRgb(142, 227, 151) : Color.FromRgb(30, 142, 62);
        Color trackColor = _isDarkTaskbar ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(26, 26, 28, 36);

        var dlBrush = new SolidColorBrush(dlColor);
        var ulBrush = new SolidColorBrush(ulColor);
        var trackBrush = new SolidColorBrush(trackColor);

        double barW = 2.0;
        double gap = 1.0;
        double x = 0;

        for (int i = 0; i < DlBars; i++)
        {
            DrawBar(x, h, barW, _dlHistory[i] / maxDl, trackBrush, dlBrush);
            x += barW + gap;
        }

        x += 1.0;

        for (int i = 0; i < UlBars; i++)
        {
            DrawBar(x, h, barW, _ulHistory[i] / maxUl, trackBrush, ulBrush);
            x += barW + gap;
        }
    }

    private void DrawBar(double x, double totalH, double barW, double ratio, Brush trackBrush, Brush fillBrush)
    {
        var track = new Rectangle
        {
            Width = barW,
            Height = totalH - 1,
            RadiusX = 0.8,
            RadiusY = 0.8,
            Fill = trackBrush
        };
        Canvas.SetLeft(track, x);
        Canvas.SetTop(track, 0.5);
        BarCanvas.Children.Add(track);

        double clamped = Math.Clamp(ratio, 0, 1);
        double fillH = Math.Max(2.0, clamped * (totalH - 1.5));

        var bar = new Rectangle
        {
            Width = barW,
            Height = fillH,
            RadiusX = 0.8,
            RadiusY = 0.8,
            Fill = fillBrush
        };
        Canvas.SetLeft(bar, x);
        Canvas.SetTop(bar, totalH - 0.5 - fillH);
        BarCanvas.Children.Add(bar);
    }
}
