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
/// The fan curve: the factory speeds as a grey block, the chosen ones as the
/// line above it. Every step is a slider over the drawing, so it can be dragged
/// anywhere in its column or moved with the arrow keys.
/// </summary>
internal sealed class CurveChart : Grid
{
    private const double AxisWidth = 40;
    private const double LabelHeight = 26;

    private readonly Drawing _drawing;
    private readonly List<Step> _steps = [];
    private bool _setting;

    public CurveChart()
    {
        MinHeight = 230;
        _drawing = new Drawing();
        Children.Add(_drawing);
        this.Named("Fan speeds");
    }

    /// <summary>A drag started (true) or ended (false).</summary>
    public event Action<bool>? Held;

    /// <summary>A step was asked to move: its number and the speed wanted.</summary>
    public event Action<int, int>? Moved;

    public void Show(FanCurveStatus curve, IReadOnlyList<int> speeds)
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
        _drawing.Show(curve, speeds);
    }

    private void Build(FanCurveStatus curve, int count)
    {
        _steps.ForEach(Children.Remove);
        _steps.Clear();
        var columns = new Grid { Margin = new Thickness(AxisWidth, 0, 0, LabelHeight) };
        for (var i = 0; i < count; i++)
        {
            var index = i;
            var step = new Step { Minimum = FanCurveDraft.Floor, Maximum = curve.MaxSpeed };
            step.Held += held => Held?.Invoke(held);
            step.ValueChanged += (_, e) =>
            {
                if (!_setting)
                {
                    Moved?.Invoke(index, (int)Math.Round(e.NewValue));
                }
            };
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
        private FanCurveStatus? _curve;
        private IReadOnlyList<int> _speeds = [];

        public void Show(FanCurveStatus curve, IReadOnlyList<int> speeds)
        {
            (_curve, _speeds) = (curve, speeds);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth - AxisWidth;
            var height = ActualHeight - LabelHeight;
            if (_curve is not { } curve || width < 60 || height < 40)
            {
                return;
            }

            double Y(double speed) => (1 - (speed - FanCurveDraft.Floor) / (curve.MaxSpeed - FanCurveDraft.Floor)) * height;
            var line = new Pen(Brush("Grid"), 1);
            foreach (var tick in new[] { 40, 60, 80, 100 }.Where(t => t <= curve.MaxSpeed))
            {
                var y = Math.Floor(Y(tick)) + 0.5;
                dc.DrawLine(line, new Point(AxisWidth, y), new Point(ActualWidth, y));
                var label = Text($"{tick}%", 11, "MutedText", FontWeights.Normal);
                dc.DrawText(label, new Point(AxisWidth - 8 - label.Width, Math.Clamp(y - label.Height / 2, 0, height)));
            }

            var step = width / _speeds.Count;
            dc.PushOpacity(0.2);
            dc.DrawGeometry(Brush("Brand"), null, Stairs(_speeds, step, height, Y, closed: true));
            dc.Pop();
            dc.DrawGeometry(Brush("Muted"), null, Stairs(curve.Factory, step, height, Y, closed: true));
            dc.DrawGeometry(null, new Pen(Brush("Brand"), 2.5) { LineJoin = PenLineJoin.Round }, Stairs(_speeds, step, height, Y, closed: false));

            for (var i = 0; i < _speeds.Count; i++)
            {
                var middle = AxisWidth + (i + 0.5) * step;
                var y = Y(_speeds[i]);
                dc.DrawEllipse(Brush("Card"), new Pen(Brush("Brand"), 2.5), new Point(middle, y), 6, 6);
                var speed = Text($"{_speeds[i]}%", 13, "Foreground", FontWeights.SemiBold);
                // Above the mark, or below it where there is no room.
                dc.DrawText(speed, new Point(middle - speed.Width / 2, y - 10 - speed.Height >= 0 ? y - 10 - speed.Height : y + 10));
                var from = Text(curve.Temperatures[i] == 0 ? "Cool" : $"{curve.Temperatures[i]} °C", 12, "MutedText", FontWeights.Normal);
                dc.DrawText(from, new Point(middle - from.Width / 2, height + 8));
            }
        }

        private static StreamGeometry Stairs(IReadOnlyList<int> speeds, double step, double height, Func<double, double> y, bool closed)
        {
            var shape = new StreamGeometry();
            using (var context = shape.Open())
            {
                context.BeginFigure(new Point(AxisWidth, closed ? height : y(speeds[0])), isFilled: closed, isClosed: closed);
                for (var i = 0; i < speeds.Count; i++)
                {
                    context.LineTo(new Point(AxisWidth + i * step, y(speeds[i])), true, true);
                    context.LineTo(new Point(AxisWidth + (i + 1) * step, y(speeds[i])), true, true);
                }

                if (closed)
                {
                    context.LineTo(new Point(AxisWidth + speeds.Count * step, height), true, true);
                }
            }

            shape.Freeze();
            return shape;
        }

        private FormattedText Text(string text, double size, string colour, FontWeight weight) => new(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, weight, FontStretches.Normal), size, Brush(colour),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
