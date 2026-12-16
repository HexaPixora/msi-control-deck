using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// The fan curve: stairs in the colour of the heat, the factory speeds as a
/// dashed line under them, and a dot where the CPU is now. Every step is a
/// slider over the drawing, so it can be dragged anywhere in its column or
/// moved with the arrow keys.
/// </summary>
internal sealed class CurveChart : Grid
{
    private const double AxisWidth = 40;
    private const double LabelHeight = 28;

    /// <summary>Room above 100% for the figure of a step there.</summary>
    private const double Head = 26;

    private readonly Drawing _drawing;
    private readonly List<Step> _steps = [];
    private bool _setting;

    public CurveChart()
    {
        MinHeight = 250;
        _drawing = new Drawing();
        Children.Add(_drawing);
        this.Named("Fan speeds");
    }

    /// <summary>A drag started (true) or ended (false).</summary>
    public event Action<bool>? Held;

    /// <summary>A step was asked to move: its number and the speed wanted.</summary>
    public event Action<int, int>? Moved;

    /// <param name="applied">The speeds the fan follows until Apply, drawn as a thin line while they differ.</param>
    public void Show(FanCurveStatus curve, IReadOnlyList<int> speeds, IReadOnlyList<int> applied, int? cpu)
    {
        if (_steps.Count != speeds.Count)
        {
            Build(curve, speeds.Count);
        }

        _setting = true;
        for (var i = 0; i < speeds.Count; i++)
        {
            _steps[i].Value = speeds[i];
            var name = curve.Temperatures[i] == 0 ? "Fan speed when cool" : $"Fan speed from {curve.Temperatures[i]} °C";
            _steps[i].ToolTip = $"{name}: {speeds[i]}% (factory {curve.Factory[i]}%)";
            _steps[i].Named(name);
            AutomationProperties.SetHelpText(_steps[i], $"{speeds[i]} percent, factory {curve.Factory[i]} percent");
        }

        _setting = false;
        _drawing.Show(curve, speeds, applied, cpu, slides: !_steps.Any(s => s.IsMouseCaptured || s.IsKeyboardFocused));
    }

    private void Build(FanCurveStatus curve, int count)
    {
        _steps.Clear();
        var columns = new Grid { Margin = new Thickness(AxisWidth, Head, 0, LabelHeight) };
        for (var i = 0; i < count; i++)
        {
            var index = i;
            var step = new Step { Minimum = FanCurveDraft.Floor, Maximum = curve.MaxSpeed };
            step.Held += held =>
            {
                Held?.Invoke(held);
                Mark();
            };
            step.ValueChanged += (_, e) =>
            {
                if (!_setting)
                {
                    Moved?.Invoke(index, (int)Math.Round(e.NewValue));
                }
            };
            step.MouseEnter += (_, _) => Mark();
            step.MouseLeave += (_, _) => Mark();
            step.IsKeyboardFocusedChanged += (_, _) => Mark();
            _steps.Add(step);
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.Children.Add(step.InColumn(i));
        }

        while (Children.Count > 1)
        {
            Children.RemoveAt(1);
        }

        Children.Add(columns);
    }

    /// <summary>The handle held, under the mouse, or reached with the keyboard is drawn larger.</summary>
    private void Mark()
    {
        var held = _steps.FindIndex(s => s.IsMouseCaptured);
        var over = _steps.FindIndex(s => s.IsMouseOver);
        _drawing.Marked = held >= 0 ? held : over >= 0 ? over : _steps.FindIndex(s => s.IsKeyboardFocused);
    }

    /// <summary>One invisible upright slider. Windows gives it its keys and its screen reader support.</summary>
    private sealed class Step : Slider
    {
        private static readonly ControlTemplate Empty = (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"Slider\"><Border Background=\"Transparent\" /></ControlTemplate>");

        public Step()
        {
            Orientation = Orientation.Vertical;
            SmallChange = 1;
            LargeChange = 5;
            Template = Empty;
            Cursor = Cursors.SizeNS;
            SetResourceReference(FocusVisualStyleProperty, "FocusInside");
        }

        public event Action<bool>? Held;

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            Held?.Invoke(true);
            CaptureMouse();
            Follow(e);
            e.Handled = true;
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured)
            {
                Follow(e);
            }
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            Held?.Invoke(false);
        }

        private void Follow(MouseEventArgs e)
        {
            var share = 1 - e.GetPosition(this).Y / Math.Max(1, ActualHeight);
            Value = Math.Round(Minimum + Math.Clamp(share, 0, 1) * (Maximum - Minimum));
        }
    }

    private sealed class Drawing : FrameworkElement
    {
        /// <summary>How far the stairs have come on their way to new speeds.</summary>
        private static readonly DependencyProperty WayProperty =
            DependencyProperty.Register("Way", typeof(double), typeof(Drawing), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

        private FanCurveStatus? _curve;
        private double[] _from = [];
        private double[] _to = [];
        private double[] _applied = [];
        private int? _cpu;
        private int _marked = -1;

        public int Marked
        {
            set
            {
                if (_marked != value)
                {
                    _marked = value;
                    InvalidateVisual();
                }
            }
        }

        public void Show(FanCurveStatus curve, IReadOnlyList<int> speeds, IReadOnlyList<int> applied, int? cpu, bool slides)
        {
            var to = speeds.Select(s => (double)s).ToArray();
            if (!to.SequenceEqual(_to))
            {
                _from = slides && _to.Length == to.Length ? Speeds() : to;
                _to = to;
                BeginAnimation(WayProperty, null);
                SetValue(WayProperty, 0d);
                Motion.To(this, WayProperty, 1, 650, spring: true);
            }

            (_curve, _applied, _cpu) = (curve, [.. applied.Select(s => (double)s)], cpu);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth - AxisWidth;
            var height = ActualHeight - LabelHeight;
            if (_curve is not { } curve || width < 60 || height < 60)
            {
                return;
            }

            double Y(double speed) => Head + (1 - (speed - FanCurveDraft.Floor) / (curve.MaxSpeed - FanCurveDraft.Floor)) * (height - Head);
            var speeds = Speeds();
            var step = width / speeds.Length;
            var line = new Pen(Brush("Grid"), 1);
            foreach (var tick in new[] { 40, 60, 80, 100 }.Where(t => t <= curve.MaxSpeed))
            {
                var y = Math.Floor(Y(tick)) + 0.5;
                dc.DrawLine(line, new Point(AxisWidth, y), new Point(ActualWidth, y));
                var label = Text($"{tick}%", 11, "MutedText", FontWeights.Normal);
                dc.DrawText(label, new Point(AxisWidth - 8 - label.Width, y - label.Height / 2));
            }

            // The column the CPU is in now.
            var now = _cpu is { } degrees ? FanCurveDraft.StepAt(curve.Temperatures, degrees) : -1;
            if (now >= 0)
            {
                dc.DrawRoundedRectangle(Brush("Hover"), null, new Rect(AxisWidth + now * step, 6, step, height - 6), 10, 10);
            }

            // From cool to hot, over the whole width.
            var heat = new LinearGradientBrush(
                [new GradientStop(Colour("Chart"), 0), new GradientStop(Colour("Chart"), 0.5), new GradientStop(Colour("Warn"), 0.76), new GradientStop(Colour("Bad"), 1)],
                new Point(AxisWidth, 0),
                new Point(ActualWidth, 0))
            { MappingMode = BrushMappingMode.Absolute };
            heat.Freeze();
            dc.PushOpacityMask(new LinearGradientBrush(Color.FromArgb(158, 0, 0, 0), Color.FromArgb(13, 0, 0, 0), 90));
            dc.DrawGeometry(heat, null, Stairs(speeds, step, height, Y, closed: true));
            dc.Pop();

            var factory = curve.Factory.Select(s => (double)s).ToArray();
            dc.DrawGeometry(Brush("Factory"), null, Stairs(factory, step, height, Y, closed: true));
            dc.PushOpacity(0.75);
            dc.DrawGeometry(null, new Pen(Brush("MutedText"), 1.2) { DashStyle = new DashStyle([3, 3.5], 0) }, Stairs(factory, step, height, Y, closed: false));
            dc.Pop();
            if (!_applied.SequenceEqual(_to) && !_applied.SequenceEqual(factory))
            {
                dc.PushOpacity(0.45);
                dc.DrawGeometry(null, new Pen(Brush("Foreground"), 1.3), Stairs(_applied, step, height, Y, closed: false));
                dc.Pop();
            }

            var stairs = Stairs(speeds, step, height, Y, closed: false);
            dc.PushOpacity(0.16);
            dc.DrawGeometry(null, new Pen(heat, 9) { LineJoin = PenLineJoin.Round }, stairs);
            dc.Pop();
            dc.DrawGeometry(null, new Pen(heat, 3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, stairs);

            if (now >= 0)
            {
                var low = now == 0 ? 40 : curve.Temperatures[now];
                var high = now + 1 < curve.Temperatures.Count ? curve.Temperatures[now + 1] : 95;
                var at = new Point(AxisWidth + (now + Math.Clamp((_cpu!.Value - low) / (double)(high - low), 0.06, 0.94)) * step, Y(speeds[now]));
                var mark = Brush("Foreground");
                dc.PushOpacity(0.7);
                dc.DrawLine(new Pen(mark, 1) { DashStyle = new DashStyle([2, 3], 0) }, new Point(at.X, at.Y + 7), new Point(at.X, height));
                dc.Pop();
                dc.PushOpacity(0.2);
                dc.DrawEllipse(mark, null, at, 10, 10);
                dc.Pop();
                dc.DrawEllipse(mark, null, at, 4.5, 4.5);
            }

            for (var i = 0; i < speeds.Length; i++)
            {
                var middle = AxisWidth + (i + 0.5) * step;
                var y = Y(speeds[i]);
                var big = i == _marked;
                var (w, h) = big ? (38, 16) : (30, 12);
                dc.DrawRoundedRectangle(Brush("Grip"), new Pen(heat, 2), new Rect(middle - w / 2d, y - h / 2d, w, h), h / 2d, h / 2d);
                dc.DrawLine(new Pen(Brush("Foreground"), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(middle - 4, y), new Point(middle + 4, y));
                var speed = Text($"{Math.Round(speeds[i])}%", big ? 14 : 12.5, "Foreground", FontWeights.SemiBold);
                dc.DrawText(speed, new Point(middle - speed.Width / 2, y - 9 - speed.Height));
                var from = Text(curve.Temperatures[i] == 0 ? "Cool" : $"from {curve.Temperatures[i]} °C", 11, i == now ? "Foreground" : "MutedText", i == now ? FontWeights.SemiBold : FontWeights.Normal);
                dc.DrawText(from, new Point(middle - from.Width / 2, height + 8));
            }
        }

        /// <summary>The speeds as drawn now. The little way past the end never leaves the scale.</summary>
        private double[] Speeds()
        {
            var way = (double)GetValue(WayProperty);
            return [.. _to.Select((to, i) => Math.Clamp(_from[i] + (to - _from[i]) * way, FanCurveDraft.Floor, _curve?.MaxSpeed ?? 100))];
        }

        private static StreamGeometry Stairs(double[] speeds, double step, double height, Func<double, double> y, bool closed)
        {
            var shape = new StreamGeometry();
            using (var context = shape.Open())
            {
                context.BeginFigure(new Point(AxisWidth, closed ? height : y(speeds[0])), isFilled: closed, isClosed: closed);
                if (closed)
                {
                    context.LineTo(new Point(AxisWidth, y(speeds[0])), true, true);
                }

                for (var i = 1; i < speeds.Length; i++)
                {
                    var (x, from, to) = (AxisWidth + i * step, y(speeds[i - 1]), y(speeds[i]));
                    var round = Math.Min(9, Math.Abs(from - to) / 2) * Math.Sign(from - to);
                    context.LineTo(new Point(x - Math.Abs(round), from), true, true);
                    context.QuadraticBezierTo(new Point(x, from), new Point(x, from - round), true, true);
                    context.LineTo(new Point(x, to + round), true, true);
                    context.QuadraticBezierTo(new Point(x, to), new Point(x + Math.Abs(round), to), true, true);
                }

                context.LineTo(new Point(AxisWidth + speeds.Length * step, y(speeds[^1])), true, true);
                if (closed)
                {
                    context.LineTo(new Point(AxisWidth + speeds.Length * step, height), true, true);
                }
            }

            shape.Freeze();
            return shape;
        }

        private FormattedText Text(string text, double size, string colour, FontWeight weight) => new(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, weight, FontStretches.Normal), size, Brush(colour),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private Color Colour(string key) => (Brush(key) as SolidColorBrush)?.Color ?? Colors.Gray;

        private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
