using System.Windows;
using System.Windows.Media;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// Draws a history graph's lines straight onto the window. It redraws only when
/// it gets new readings, another size, another theme, or the pointer moves.
/// </summary>
internal sealed class PlotArea : FrameworkElement
{
    private HistoryPlot? _plot;
    private double? _pointer;

    public HistoryPlot? Plot
    {
        get => _plot;
        set
        {
            _plot = value;
            InvalidateVisual();
        }
    }

    /// <summary>Where the pointer's line goes, 0 to 1, or null.</summary>
    public double? Pointer
    {
        get => _pointer;
        set
        {
            if (_pointer != value)
            {
                _pointer = value;
                InvalidateVisual();
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (width, height) = (ActualWidth, ActualHeight);

        // Nothing drawn would also mean no pointer events.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
        if (_plot is not { } plot || width < 8 || height < 8)
        {
            return;
        }

        var grid = PenOf("Grid", 1);
        foreach (var y in new[] { 0, 0.5, 1 })
        {
            Across(dc, grid, y * height, width);
        }

        if (plot.Graph.MarkAt is { } mark && mark > plot.Low && mark < plot.High)
        {
            var pen = new Pen(Brush("Bad"), 1) { DashStyle = new DashStyle([3, 3], 0) };
            pen.Freeze();
            dc.PushOpacity(0.6);
            Across(dc, pen, plot.Y(mark) * height, width);
            dc.Pop();
        }

        foreach (var line in plot.Lines)
        {
            var brush = Brush(line.Line.Graphics ? "Graphics" : "Chart");
            var pen = new Pen(brush, 2) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(Fade(brush, line.Line.Graphics ? 0.30 : 0.36), null, Shape(line, width, height, closed: true));
            dc.DrawGeometry(null, pen, Shape(line, width, height, closed: false));
        }

        if (_pointer is { } x)
        {
            var at = Math.Round(x * width) + 0.5;
            dc.DrawLine(PenOf("MutedText", 1), new Point(at, 0), new Point(at, height));
        }
    }

    private static StreamGeometry Shape(PlotLine line, double width, double height, bool closed)
    {
        var shape = new StreamGeometry();
        using (var context = shape.Open())
        {
            foreach (var run in line.Runs)
            {
                var points = run.Select(p => new Point(p.X * width, p.Y * height)).ToArray();
                if (closed)
                {
                    context.BeginFigure(new Point(points[0].X, height), isFilled: true, isClosed: true);
                    context.PolyLineTo(points, isStroked: false, isSmoothJoin: false);
                    context.LineTo(new Point(points[^1].X, height), isStroked: false, isSmoothJoin: false);
                }
                else
                {
                    context.BeginFigure(points[0], isFilled: false, isClosed: false);
                    context.PolyLineTo(points, isStroked: true, isSmoothJoin: true);
                }
            }
        }

        shape.Freeze();
        return shape;
    }

    private static void Across(DrawingContext dc, Pen pen, double y, double width)
    {
        // On a half pixel, so a one pixel line stays sharp.
        var at = Math.Floor(y) + 0.5;
        dc.DrawLine(pen, new Point(0, at), new Point(width, at));
    }

    /// <summary>The colour under a line, gone at the bottom.</summary>
    internal static Brush Fade(Brush brush, double opacity)
    {
        var colour = (brush as SolidColorBrush)?.Color ?? Colors.Gray;
        var fade = new LinearGradientBrush(Color.FromArgb((byte)(opacity * 255), colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B), 90);
        fade.Freeze();
        return fade;
    }

    private Pen PenOf(string key, double thickness)
    {
        var pen = new Pen(Brush(key), thickness);
        pen.Freeze();
        return pen;
    }

    private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
}
