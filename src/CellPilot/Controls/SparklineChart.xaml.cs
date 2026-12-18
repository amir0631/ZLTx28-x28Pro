using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CellPilot.Controls;

public partial class SparklineChart : System.Windows.Controls.UserControl
{
    private const int MaxPoints = 45;
    private readonly List<double> _dlPoints = new(MaxPoints);
    private readonly List<double> _ulPoints = new(MaxPoints);

    public SparklineChart()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
    }

    public void AddSample(double downloadBps, double uploadBps)
    {
        _dlPoints.Add(Math.Max(0, downloadBps));
        _ulPoints.Add(Math.Max(0, uploadBps));

        while (_dlPoints.Count > MaxPoints) _dlPoints.RemoveAt(0);
        while (_ulPoints.Count > MaxPoints) _ulPoints.RemoveAt(0);

        Redraw();
    }

    public void Clear()
    {
        _dlPoints.Clear();
        _ulPoints.Clear();
        PlotCanvas.Children.Clear();
    }

    public void Redraw()
    {
        PlotCanvas.Children.Clear();

        double w = PlotCanvas.ActualWidth;
        double h = PlotCanvas.ActualHeight;
        if (w <= 4 || h <= 4 || _dlPoints.Count < 2)
            return;

        double maxVal = Math.Max(
            Math.Max(_dlPoints.Max(), _ulPoints.Max()),
            128 * 1024.0);

        Color dlColor = TryFindResource("DownloadColor") is Color c1 ? c1 : Color.FromRgb(45, 212, 191);
        Color ulColor = TryFindResource("UploadColor") is Color c2 ? c2 : Color.FromRgb(167, 139, 250);

        PlotCanvas.Children.Add(new Line
        {
            X1 = 0,
            X2 = w,
            Y1 = h - 1,
            Y2 = h - 1,
            Stroke = new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)),
            StrokeThickness = 1
        });

        DrawSeries(_ulPoints, w, h, maxVal, ulColor, fillOpacity: 0.14, strokeThickness: 1.3);
        DrawSeries(_dlPoints, w, h, maxVal, dlColor, fillOpacity: 0.24, strokeThickness: 1.8);
    }

    private void DrawSeries(List<double> values, double w, double h, double maxVal, Color color, double fillOpacity, double strokeThickness)
    {
        int count = values.Count;
        double step = w / (MaxPoints - 1);
        double xOffset = w - (count - 1) * step;

        var linePoints = new PointCollection(count);
        var areaPoints = new PointCollection(count + 2);

        areaPoints.Add(new System.Windows.Point(xOffset, h));
        for (int i = 0; i < count; i++)
        {
            double x = xOffset + i * step;
            double ratio = Math.Clamp(values[i] / maxVal, 0, 1);
            double y = (h - 2) - ratio * (h - 5);
            var pt = new System.Windows.Point(x, y);
            linePoints.Add(pt);
            areaPoints.Add(pt);
        }
        areaPoints.Add(new System.Windows.Point(xOffset + (count - 1) * step, h));

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        fillBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(fillOpacity * 255), color.R, color.G, color.B), 0));
        fillBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));

        PlotCanvas.Children.Add(new Polygon { Points = areaPoints, Fill = fillBrush, IsHitTestVisible = false });
        PlotCanvas.Children.Add(new Polyline
        {
            Points = linePoints,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = strokeThickness,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        });
    }
}
