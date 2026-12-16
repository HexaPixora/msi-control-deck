using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Power;

namespace ControlDeck.App.Native;

/// <summary>The battery's capacity over the months, with the day under the pointer written above.</summary>
internal sealed class CapacityChart : DockPanel
{
    private readonly TextBlock _value = new() { FontSize = 15, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _when = Small(HorizontalAlignment.Right, VerticalAlignment.Bottom);
    private readonly TextBlock _high = Small(HorizontalAlignment.Right, VerticalAlignment.Top);
    private readonly TextBlock _half = Small(HorizontalAlignment.Right, VerticalAlignment.Center);
    private readonly TextBlock _low = Small(HorizontalAlignment.Right, VerticalAlignment.Bottom);
    private readonly TextBlock _oldest = Small(HorizontalAlignment.Left, VerticalAlignment.Top);
    private readonly TextBlock _newest = Small(HorizontalAlignment.Right, VerticalAlignment.Top);
    private readonly Plot _plot = new() { Height = 186 };
    private BatteryHistory? _history;

    public CapacityChart()
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(_when.Docked(Dock.Right));
        head.Children.Add(_value);
        Children.Add(head.Docked(Dock.Top));
        Children.Add(new Grid { Margin = new Thickness(38, 8, 0, 0), Children = { _oldest, _newest } }.Docked(Dock.Bottom));
        Children.Add(new Grid { Width = 30, Margin = new Thickness(0, -7, 8, -7), Children = { _high, _half, _low } }.Docked(Dock.Left));
        Children.Add(_plot);
        _plot.MouseMove += (_, e) => Point(_plot.ActualWidth < 1 ? null : _history?.Nearest(e.GetPosition(_plot).X / _plot.ActualWidth));
        _plot.MouseLeave += (_, _) => Point(null);
    }

    public void Show(BatteryHistory history)
    {
        _history = history;
        _plot.Show(history, null);
        _high.Text = PanelText.Number(history.High, 0);
        _half.Text = PanelText.Number((history.High + history.Low) / 2, 0);
        _low.Text = PanelText.Number(history.Low, 0);
        _oldest.Text = BatteryHistory.DayText(history.Readings[0].From);
        _newest.Text = BatteryHistory.DayText(history.Readings[^1].To);
        AutomationProperties.SetName(this, $"Battery capacity in Wh. {history.Summary()}");
        Point(null);
    }

    private void Point(CapacityReading? pointed)
    {
        if (_history is not { } history)
        {
            return;
        }

        var reading = pointed ?? history.Readings[^1];
        _value.Text = $"{PanelText.Number(reading.FullWh, 1)} Wh · {PanelText.Number(reading.PercentOfNew, 0)}% of new";
        _when.Text = pointed is null ? "latest" : BatteryHistory.DayText(reading.To);
        _plot.Show(history, pointed);
    }

    private static TextBlock Small(HorizontalAlignment across, VerticalAlignment down) =>
        new TextBlock { FontSize = 11, HorizontalAlignment = across, VerticalAlignment = down }.Styled("Small");

    private sealed class Plot : FrameworkElement
    {
        private BatteryHistory? _history;
        private CapacityReading? _pointed;

        public void Show(BatteryHistory history, CapacityReading? pointed)
        {
            if (!ReferenceEquals(_history, history) || _pointed != pointed)
            {
                (_history, _pointed) = (history, pointed);
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            var (width, height) = (ActualWidth, ActualHeight);

            // Nothing drawn would also mean no pointer events.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
            if (_history is not { Readings.Count: > 0 } history || width < 8 || height < 8)
            {
                return;
            }

            foreach (var y in new[] { 0, 0.5, 1 })
            {
                // On a half pixel, so a one pixel line stays sharp.
                var at = Math.Floor(y * height) + 0.5;
                dc.DrawLine(PenOf("Grid", 1), new Point(0, at), new Point(width, at));
            }

            var points = history.Readings.Select(Place).ToArray();
            var line = new StreamGeometry();
            using (var context = line.Open())
            {
                context.BeginFigure(points[0], isFilled: false, isClosed: false);
                context.PolyLineTo(points, isStroked: true, isSmoothJoin: true);
            }

            line.Freeze();
            if (points.Length > 1)
            {
                var under = new StreamGeometry();
                using (var context = under.Open())
                {
                    context.BeginFigure(new Point(points[0].X, height), isFilled: true, isClosed: true);
                    context.PolyLineTo(points, isStroked: false, isSmoothJoin: false);
                    context.LineTo(new Point(points[^1].X, height), isStroked: false, isSmoothJoin: false);
                }

                under.Freeze();
                dc.DrawGeometry(PlotArea.Fade(BrushOf("Chart"), 0.4), null, under);
            }

            dc.DrawGeometry(null, PenOf("Chart", 2), line);
            if (_pointed is { } pointed)
            {
                var place = Place(pointed);
                var x = Math.Round(place.X) + 0.5;
                dc.DrawLine(PenOf("MutedText", 1), new Point(x, 0), new Point(x, height));
                dc.DrawEllipse(BrushOf("Chart"), null, place, 3.5, 3.5);
            }
            else if (points.Length == 1)
            {
                dc.DrawEllipse(BrushOf("Chart"), null, points[0], 3.5, 3.5);
            }

            Point Place(CapacityReading reading) => new(history.X(reading) * width, history.Y(reading.FullWh) * height);
        }

        private Pen PenOf(string key, double thickness)
        {
            var pen = new Pen(BrushOf(key), thickness) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }

        private Brush BrushOf(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
