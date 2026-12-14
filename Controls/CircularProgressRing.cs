using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace FocusTimer.Controls;

public sealed class CircularProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(
            nameof(Progress),
            typeof(double),
            typeof(CircularProgressRing),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty =
        DependencyProperty.Register(
            nameof(StrokeThickness),
            typeof(double),
            typeof(CircularProgressRing),
            new FrameworkPropertyMetadata(5.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty =
        DependencyProperty.Register(
            nameof(TrackBrush),
            typeof(Brush),
            typeof(CircularProgressRing),
            new FrameworkPropertyMetadata(
                new SolidColorBrush(Color.FromRgb(0x47, 0x50, 0x5E)),
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProgressBrushProperty =
        DependencyProperty.Register(
            nameof(ProgressBrush),
            typeof(Brush),
            typeof(CircularProgressRing),
            new FrameworkPropertyMetadata(
                new SolidColorBrush(Color.FromRgb(0x78, 0xD4, 0xE2)),
                FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush ProgressBrush
    {
        get => (Brush)GetValue(ProgressBrushProperty);
        set => SetValue(ProgressBrushProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 2) return;

        double thickness = StrokeThickness;
        double radius = (size - thickness) / 2.0;
        if (radius <= 0) return;

        Point center = new(ActualWidth / 2.0, ActualHeight / 2.0);

        // Background track ring
        var trackPen = new Pen(TrackBrush, thickness);
        trackPen.Freeze();
        dc.DrawEllipse(Brushes.Transparent, trackPen, center, radius, radius);

        // Active progress arc (clockwise from 12 o'clock)
        double progress = Math.Clamp(Progress, 0.0, 1.0);
        if (progress <= 0.0005) return;

        var progressPen = new Pen(ProgressBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        progressPen.Freeze();

        if (progress >= 0.9995)
        {
            dc.DrawEllipse(Brushes.Transparent, progressPen, center, radius, radius);
            return;
        }

        double startAngleRad = -Math.PI / 2.0;
        double sweepAngleRad = progress * 2.0 * Math.PI;
        double endAngleRad = startAngleRad + sweepAngleRad;

        Point startPoint = new(
            center.X + radius * Math.Cos(startAngleRad),
            center.Y + radius * Math.Sin(startAngleRad));

        Point endPoint = new(
            center.X + radius * Math.Cos(endAngleRad),
            center.Y + radius * Math.Sin(endAngleRad));

        bool isLargeArc = sweepAngleRad > Math.PI;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(startPoint, isFilled: false, isClosed: false);
            ctx.ArcTo(
                endPoint,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: isLargeArc,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }
        geometry.Freeze();

        dc.DrawGeometry(null, progressPen, geometry);
    }
}
