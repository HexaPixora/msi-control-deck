using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace ControlDeck.App.Native;

/// <summary>
/// Lies over a button in its template and lets it answer: a ring spreads from
/// where it was pressed, a light runs over the main ones, and the button gives
/// way a little. Without <see cref="Motion.On"/> it draws nothing.
/// </summary>
internal sealed class ButtonLife : FrameworkElement
{
    private static readonly DependencyProperty RippleProperty = Part("Ripple");
    private static readonly DependencyProperty ShineProperty = Part("Shine");

    private static readonly Brush Light = Frozen(new LinearGradientBrush(
        new GradientStopCollection { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(0x80, 255, 255, 255), 0.5), new(Color.FromArgb(0, 255, 255, 255), 1) }, 0));

    private readonly ScaleTransform _press = new();
    private readonly TranslateTransform _lift = new();
    private Button? _button;
    private Point _at;

    public ButtonLife()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => Join();
    }

    public double Radius { get; set; } = 11;

    /// <summary>A light runs over it when the mouse comes.</summary>
    public bool Shines { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        var (ripple, shine) = ((double)GetValue(RippleProperty), (double)GetValue(ShineProperty));
        var spreads = ripple is > 0 and < 1;
        var runs = shine is > 0 and < 1;
        if (!spreads && !runs)
        {
            return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), Radius, Radius));
        if (runs)
        {
            var x = -70 + ((ActualWidth + 140) * shine);
            dc.PushTransform(new SkewTransform(-18, 0, x, ActualHeight / 2));
            dc.DrawRectangle(Light, null, new Rect(x, 0, 46, ActualHeight));
            dc.Pop();
        }

        if (spreads)
        {
            var far = 6 + (Math.Max(ActualWidth, 120) * ripple);
            dc.PushOpacity(0.28 * (1 - ripple));
            dc.DrawEllipse((Brush)GetValue(TextElement.ForegroundProperty), null, _at, far, far);
            dc.Pop();
        }

        dc.Pop();
    }

    private void Join()
    {
        if (_button is not null || TemplatedParent is not Button button)
        {
            return;
        }

        _button = button;
        button.RenderTransformOrigin = new Point(0.5, 0.5);
        button.RenderTransform = new TransformGroup { Children = { _press, _lift } };
        button.MouseEnter += (_, _) =>
        {
            Lift(-1);
            if (Shines && Motion.On && button.IsEnabled)
            {
                SetValue(ShineProperty, 0d);
                Run(ShineProperty, 700);
            }
        };
        button.MouseLeave += (_, _) =>
        {
            Lift(0);
            Press(1);
        };
        button.PreviewMouseLeftButtonDown += OnPressed;
        button.PreviewMouseLeftButtonUp += (_, _) => Press(1);
    }

    private void OnPressed(object sender, MouseButtonEventArgs e)
    {
        Press(0.95);
        if (Motion.On)
        {
            _at = e.GetPosition(this);
            Run(RippleProperty, 650);
        }
    }

    private void Run(DependencyProperty part, int milliseconds)
    {
        BeginAnimation(part, null);
        SetValue(part, 0.001);
        Motion.To(this, part, 1, milliseconds);
    }

    private void Press(double size)
    {
        if (Motion.On || _press.ScaleX != 1)
        {
            Motion.To(_press, ScaleTransform.ScaleXProperty, Motion.On ? size : 1, 240, spring: size == 1);
            Motion.To(_press, ScaleTransform.ScaleYProperty, Motion.On ? size : 1, 240, spring: size == 1);
        }
    }

    private void Lift(double by)
    {
        if (Motion.On || _lift.Y != 0)
        {
            Motion.To(_lift, TranslateTransform.YProperty, Motion.On ? by : 0, 240);
        }
    }

    private static DependencyProperty Part(string name) =>
        DependencyProperty.Register(name, typeof(double), typeof(ButtonLife), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
