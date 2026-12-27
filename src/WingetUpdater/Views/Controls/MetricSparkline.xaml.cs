using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WingetUpdater.Views.Controls;

public partial class MetricSparkline : UserControl
{
    public const int DefaultSlotCount = 60;

    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(
        nameof(Samples),
        typeof(IReadOnlyList<double>),
        typeof(MetricSparkline),
        new PropertyMetadata(null, OnSamplesChanged));

    public MetricSparkline()
    {
        InitializeComponent();
    }

    public IReadOnlyList<double>? Samples
    {
        get => (IReadOnlyList<double>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    private static void OnSamplesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MetricSparkline sparkline)
        {
            sparkline.UpdatePoints();
        }
    }

    private void PlotCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdatePoints();
    }

    private void UpdatePoints()
    {
        double w = PlotCanvas.ActualWidth;
        double h = PlotCanvas.ActualHeight;
        if (w <= 0 || h <= 0 || Samples is null || Samples.Count == 0)
        {
            SparkPolyline.Points = new PointCollection();
            return;
        }

        SparkPolyline.Points = ComputeFixedScalePoints(Samples, w, h, DefaultSlotCount);
    }

    /// <summary>
    /// Maps 0..100 % samples into a fixed-slot right-aligned horizontal scale.
    /// Top (y = 0) is exact 100 %, middle (y = height / 2) is 50 %, bottom (y = height) is 0 %.
    /// When fewer than <paramref name="maxSamples"/> exist, the left side stays empty.
    /// </summary>
    public static PointCollection ComputeFixedScalePoints(
        IReadOnlyList<double> samples,
        double width,
        double height,
        int maxSamples = DefaultSlotCount)
    {
        var points = new PointCollection();
        if (samples.Count == 0 || width <= 0 || height <= 0 || maxSamples < 2)
        {
            return points;
        }

        int count = Math.Min(samples.Count, maxSamples);
        int startIndex = samples.Count - count;
        double stepX = width / (maxSamples - 1);

        if (count == 1)
        {
            double y = MapPercentToY(samples[startIndex], height);
            points.Add(new Point(Math.Max(0, width - stepX), y));
            points.Add(new Point(width, y));
            return points;
        }

        for (int i = 0; i < count; i++)
        {
            int slot = (maxSamples - count) + i;
            double x = slot * stepX;
            double y = MapPercentToY(samples[startIndex + i], height);
            points.Add(new Point(x, y));
        }

        return points;
    }

    public static double MapPercentToY(double percent, double height)
    {
        double clamped = Math.Clamp(percent, 0.0, 100.0);
        return height * (1.0 - clamped / 100.0);
    }
}
