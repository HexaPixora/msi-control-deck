using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>A session minute by minute, or two over each other. The lines are named at their ends; the values of the minute under the pointer stand beside it.</summary>
internal sealed class SessionChart : Grid
{
    private readonly SessionPlot _plot;
    private readonly Drawing _drawing;
    private readonly TextBlock _minute = Ui.Note();
    private readonly StackPanel _values = Ui.Stack();
    private readonly Border _tip;

    public SessionChart(SessionPlot plot, string name)
    {
        _plot = plot;
        Height = 196;
        _drawing = new Drawing(plot);
        _tip = new Border
        {
            Child = Ui.Stack(_minute, _values),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 7),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Visibility = Visibility.Hidden,
        }.In("Solid");
        _tip.SetResourceReference(Border.BorderBrushProperty, "Line");
        Children.Add(_drawing);
        Children.Add(_tip);
        AutomationProperties.SetName(this, name);
        MouseMove += (_, e) => Point(_drawing.MinuteAt(e.GetPosition(_drawing).X));
        MouseLeave += (_, _) => Point(null);
    }

    internal void Point(int? minute)
    {
        if (_drawing.Pointed == minute)
        {
            return;
        }

        _drawing.Pointed = minute;
        _tip.Visibility = minute is null ? Visibility.Hidden : Visibility.Visible;
        if (minute is not { } at)
        {
            return;
        }

        _minute.Text = $"Minute {at + 1}";
        _values.Children.Clear();
        foreach (var line in _plot.Lines)
        {
            Add(line.Colour, line.Name, at < line.Values.Count ? line.Values[at] : null);
        }

        if (_plot.Band is { } band)
        {
            Add(null, "Worst moment", at < band.Count ? band[at] : null);
        }

        if (_values.Children.Count == 0)
        {
            _values.Children.Add(Ui.Note("No readings"));
        }

        // Beside the line, on the side with room.
        _tip.Margin = default;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var (x, width) = (_drawing.Across(at), _tip.DesiredSize.Width);
        _tip.Margin = new Thickness(x + 14 + width > ActualWidth ? Math.Max(0, x - 14 - width) : x + 14, 6, 0, 0);
    }

    private void Add(string? colour, string name, double? value)
    {
        if (value is null)
        {
            return;
        }

        var mark = new Rectangle { Width = 9, Height = 9, RadiusX = 3, RadiusY = 3, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        if (colour is not null)
        {
            mark.SetResourceReference(Shape.FillProperty, colour);
        }

        _values.Children.Add(Ui.Line(
            mark,
            new TextBlock { Text = name, FontSize = 12 }.Placed(right: 5),
            new TextBlock { Text = $"{SessionText.Figure(value)} {_plot.Unit}", FontSize = 12, FontWeight = FontWeights.SemiBold }).Placed(top: 2));
    }

    private sealed class Drawing(SessionPlot plot) : FrameworkElement
    {
        private const double Left = 36, Right = 50, Top = 8, Bottom = 26;

        private int? _pointed;

        public int? Pointed
        {
            get => _pointed;
            set
            {
                _pointed = value;
                InvalidateVisual();
            }
        }

        private double Wide => Math.Max(1, ActualWidth - Left - Right);

        private double High => Math.Max(1, ActualHeight - Top - Bottom);

        public int? MinuteAt(double x) => ActualWidth > Left + Right ? plot.Nearest((x - Left) / Wide) : null;

        public double Across(int minute) => Left + (plot.X(minute) * Wide);

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Nothing drawn would also mean no pointer events.
            if (ActualWidth < Left + Right + 20 || ActualHeight < Top + Bottom + 20)
            {
                return;
            }

            foreach (var value in new[] { plot.Low, (plot.Low + plot.High) / 2, plot.High })
            {
                var y = Math.Floor(Down(value)) + 0.5; // On a half pixel, so a one pixel line stays sharp.
                dc.DrawLine(PenOf("Grid", 1), new Point(Left, y), new Point(Left + Wide, y));
                var text = Text(SessionPlot.Scale(value), "MutedText");
                dc.DrawText(text, new Point(Left - 8 - text.Width, y - (text.Height / 2)));
            }

            foreach (var (minute, words) in plot.Marks())
            {
                var text = Text(words, "MutedText");
                dc.DrawText(text, new Point(minute == 0 ? Left : Across(minute) - (text.Width / 2), ActualHeight - text.Height));
            }

            if (plot.HotAt is { } hot)
            {
                var pen = new Pen(BrushOf("Bad"), 1) { DashStyle = new DashStyle([3, 4], 0) };
                var y = Math.Floor(Down(hot)) + 0.5;
                dc.PushOpacity(0.75);
                dc.DrawLine(pen, new Point(Left, y), new Point(Left + Wide, y));
                dc.Pop();
                dc.DrawText(Text("Too hot", "Bad"), new Point(Left + 6, y - 15));
            }

            if (plot.Band is { } band)
            {
                DrawBand(dc, plot.Lines[0], band);
            }

            foreach (var line in plot.Lines)
            {
                DrawLine(dc, line);
            }

            DrawEnds(dc);
            if (_pointed is { } pointed)
            {
                var x = Math.Round(Across(pointed)) + 0.5;
                dc.DrawLine(PenOf("MutedText", 1), new Point(x, Top), new Point(x, Top + High));
                foreach (var line in plot.Lines)
                {
                    if (pointed < line.Values.Count && line.Values[pointed] is { } value)
                    {
                        dc.DrawEllipse(BrushOf(line.Colour), PenOf("Solid", 2), new Point(x, Down(value)), 5, 5);
                    }
                }
            }
        }

        private void DrawLine(DrawingContext dc, SessionLine line)
        {
            foreach (var (from, count) in line.Runs())
            {
                if (count == 1)
                {
                    dc.DrawEllipse(BrushOf(line.Colour), null, Place(line.Values, from), 2, 2);
                    continue;
                }

                var shape = new StreamGeometry();
                using (var context = shape.Open())
                {
                    context.BeginFigure(Place(line.Values, from), isFilled: false, isClosed: false);
                    context.PolyLineTo([.. Enumerable.Range(from + 1, count - 1).Select(m => Place(line.Values, m))], isStroked: true, isSmoothJoin: true);
                }

                shape.Freeze();
                dc.DrawGeometry(null, PenOf(line.Colour, 2), shape);
            }
        }

        /// <summary>Between the average and the worst moment of each minute.</summary>
        private void DrawBand(DrawingContext dc, SessionLine line, IReadOnlyList<double?> band)
        {
            var known = line with { Values = [.. line.Values.Select((v, i) => band[i] is null ? null : v)] };
            dc.PushOpacity(0.2);
            foreach (var (from, count) in known.Runs().Where(r => r.Count > 1))
            {
                var shape = new StreamGeometry();
                using (var context = shape.Open())
                {
                    var minutes = Enumerable.Range(from, count).ToList();
                    var upper = minutes.Skip(1).Select(m => Place(line.Values, m)).ToArray();
                    minutes.Reverse();
                    context.BeginFigure(Place(line.Values, from), isFilled: true, isClosed: true);
                    context.PolyLineTo([.. upper, .. minutes.Select(m => Place(band, m))], isStroked: false, isSmoothJoin: false);
                }

                shape.Freeze();
                dc.DrawGeometry(BrushOf(line.Colour), null, shape);
            }

            dc.Pop();
        }

        /// <summary>Each line's name beside its last point, moved apart when two would touch.</summary>
        private void DrawEnds(DrawingContext dc)
        {
            const double Apart = 14;
            var ends = plot.Lines
                .Select(l => (Text: Text(l.End, "Foreground", bold: true), Last: l.Runs().Select(r => r.From + r.Count - 1).LastOrDefault(-1), Line: l))
                .Where(e => e.Last >= 0)
                .Select(e => (e.Text, X: Across(e.Last) + 7, Y: Down(e.Line.Values[e.Last]!.Value)))
                .OrderBy(e => e.Y)
                .ToArray();
            if (ends.Length == 2 && ends[1].Y - ends[0].Y < Apart && Math.Abs(ends[1].X - ends[0].X) < 30)
            {
                var middle = (ends[0].Y + ends[1].Y) / 2;
                (ends[0].Y, ends[1].Y) = (middle - (Apart / 2), middle + (Apart / 2));
            }

            foreach (var (text, x, y) in ends)
            {
                dc.DrawText(text, new Point(x, y - (text.Height / 2)));
            }
        }

        private Point Place(IReadOnlyList<double?> values, int minute) => new(Across(minute), Down(values[minute]!.Value));

        private double Down(double value) => Top + (plot.Y(value) * High);

        private FormattedText Text(string words, string colour, bool bold = false) => new(
            words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface((FontFamily)GetValue(TextBlock.FontFamilyProperty), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            11, BrushOf(colour), VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private Pen PenOf(string key, double thickness)
        {
            var pen = new Pen(BrushOf(key), thickness) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }

        private Brush BrushOf(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
