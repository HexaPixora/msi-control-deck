using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ControlDeck.App.Native;

/// <summary>A ring filled as far as a reading has got.</summary>
internal sealed class Ring : FrameworkElement
{
    private static readonly DependencyProperty ShareProperty =
        DependencyProperty.Register("Share", typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty ColourProperty =
        DependencyProperty.Register("Colour", typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty TrackProperty =
        DependencyProperty.Register("Track", typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _share;

    public Ring()
    {
        Width = Height = 46;
        IsHitTestVisible = false;
        SetResourceReference(TrackProperty, "Track");
    }

    /// <summary>The name of its colour in the window's resources.</summary>
    public string Key
    {
        set => SetResourceReference(ColourProperty, value);
    }

    public void Show(double share)
    {
        share = Math.Clamp(share, 0, 1);

        // A reading that only trembles is no reason to draw for half a second.
        if (Math.Abs(share - _share) >= 0.03 || (share == 0 && _share != 0))
        {
            _share = share;
            Motion.To(this, ShareProperty, share, 600);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = (Math.Min(ActualWidth, ActualHeight) / 2) - 4;
        dc.DrawEllipse(null, new Pen((Brush?)GetValue(TrackProperty), 5), middle, radius, radius);
        var share = (double)GetValue(ShareProperty);
        if (share < 0.005 || radius <= 0)
        {
            return;
        }

        var pen = new Pen((Brush?)GetValue(ColourProperty), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share > 0.995)
        {
            dc.DrawEllipse(null, pen, middle, radius, radius);
            return;
        }

        var angle = (share * 2 * Math.PI) - (Math.PI / 2);
        var arc = new StreamGeometry();
        using (var to = arc.Open())
        {
            to.BeginFigure(new Point(middle.X, middle.Y - radius), isFilled: false, isClosed: false);
            to.ArcTo(new Point(middle.X + (radius * Math.Cos(angle)), middle.Y + (radius * Math.Sin(angle))), new Size(radius, radius), 0, share > 0.5, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);
    }
}

/// <summary>A small fan that turns as fast as the laptop's own seems to: faster when it is louder, and not at all when it stands.</summary>
internal sealed class FanDial : FrameworkElement
{
    private static readonly Geometry Blade = Geometry.Parse("M23 23C20 15 22 8 29 6C33 11 30 18 23 23Z");

    private static readonly DependencyProperty BladesProperty =
        DependencyProperty.Register("Blades", typeof(Brush), typeof(FanDial), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty TrackProperty =
        DependencyProperty.Register("Track", typeof(Brush), typeof(FanDial), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty HubProperty =
        DependencyProperty.Register("Hub", typeof(Brush), typeof(FanDial), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly RotateTransform _turn = new(0, 23, 23);
    private readonly Flow _flow;
    private double _rpm;

    public FanDial()
    {
        Width = Height = 46;
        IsHitTestVisible = false;
        SetResourceReference(BladesProperty, "Brand");
        SetResourceReference(TrackProperty, "Track");
        SetResourceReference(HubProperty, "Foreground");
        _flow = new Flow(this, () => _turn.Angle = (_turn.Angle + (360 * Motion.BeatSeconds / Math.Clamp(9000 / _rpm, 2.4, 6))) % 360);
    }

    public void Show(double? rpm)
    {
        _rpm = rpm ?? 0;
        _flow.Wanted = _rpm > 0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var middle = new Point(23, 23);
        dc.DrawEllipse(null, new Pen((Brush?)GetValue(TrackProperty), 2), middle, 20.5, 20.5);
        dc.PushTransform(_turn);
        dc.PushOpacity(0.85);
        for (var blade = 0; blade < 5; blade++)
        {
            dc.PushTransform(new RotateTransform(blade * 72, 23, 23));
            dc.DrawGeometry((Brush?)GetValue(BladesProperty), null, Blade);
            dc.Pop();
        }

        dc.Pop();
        dc.Pop();
        dc.DrawEllipse((Brush?)GetValue(HubProperty), null, middle, 3.4, 3.4);
    }
}

/// <summary>Moves a part with each beat while it can be seen, and while things that never end may move.</summary>
internal sealed class Flow
{
    private readonly UIElement _part;
    private readonly Action _step;
    private bool _runs;

    public Flow(UIElement part, Action step)
    {
        (_part, _step) = (part, step);
        part.IsVisibleChanged += (_, _) =>
        {
            Motion.FlowChanged -= Update;
            if (part.IsVisible)
            {
                Motion.FlowChanged += Update;
            }

            Update();
        };
    }

    /// <summary>The part has something to move.</summary>
    public bool Wanted
    {
        get;
        set
        {
            field = value;
            Update();
        }
    }

    private void Update()
    {
        var runs = Wanted && Motion.Flows && _part.IsVisible;
        if (runs == _runs)
        {
            return;
        }

        _runs = runs;
        if (runs)
        {
            Motion.Beat += _step;
        }
        else
        {
            Motion.Beat -= _step;
        }
    }
}

/// <summary>A card filled like a glass: as high as the battery is full, with two slow waves on top.</summary>
internal sealed class Waves : FrameworkElement
{
    private const double Length = 200;

    private static readonly DependencyProperty ColourProperty =
        DependencyProperty.Register("Colour", typeof(Brush), typeof(Waves), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register("Level", typeof(double), typeof(Waves), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly TranslateTransform _front = new();
    private int? _limit;
    private double _level;
    private readonly TranslateTransform _back = new();

    public Waves()
    {
        IsHitTestVisible = false;
        Key = "Ok";
        _ = new Flow(this, Roll) { Wanted = true };
    }

    public string Key
    {
        set => SetResourceReference(ColourProperty, value);
    }

    /// <summary>The corners of the card it fills.</summary>
    public double Radius { get; set; } = 17;

    public void Show(double percent)
    {
        var level = Math.Clamp(percent, 0, 100) / 100;
        if (level != _level)
        {
            _level = level;
            Motion.To(this, LevelProperty, level, 900);
        }
    }

    /// <summary>Where the battery stops charging, as a dashed line; null for none.</summary>
    public int? Limit
    {
        get => _limit;
        set
        {
            if (_limit != value)
            {
                _limit = value;
                InvalidateVisual();
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var level = (double)GetValue(LevelProperty);
        if (level <= 0 || ActualWidth < 8 || ActualHeight < 8 || GetValue(ColourProperty) is not Brush colour)
        {
            return;
        }

        var top = ActualHeight * (1 - level);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), Radius, Radius));
        Wave(dc, colour, _back, top, 5, 0.16);
        Wave(dc, colour, _front, top, -6, 0.27);
        if (_limit is { } limit)
        {
            var y = Math.Round(ActualHeight * (1 - (limit / 100d))) + 0.5;
            dc.DrawLine(new Pen(colour, 1) { DashStyle = new DashStyle([4, 4], 0) }, new Point(0, y), new Point(ActualWidth, y));
        }

        dc.Pop();
    }

    private void Wave(DrawingContext dc, Brush colour, TranslateTransform move, double top, double high, double opacity)
    {
        // A full card has no waves above it, an almost empty one none below.
        high *= Math.Clamp(top / 8, 0, 1);
        var shape = new StreamGeometry();
        using (var to = shape.Open())
        {
            to.BeginFigure(new Point(-Length, top), isFilled: true, isClosed: true);
            for (var x = -Length; x < ActualWidth + Length; x += Length / 4)
            {
                high = -high;
                to.QuadraticBezierTo(new Point(x + (Length / 8), top + high), new Point(x + (Length / 4), top), isStroked: false, isSmoothJoin: true);
            }

            to.LineTo(new Point(ActualWidth + Length, ActualHeight), isStroked: false, isSmoothJoin: false);
            to.LineTo(new Point(-Length, ActualHeight), isStroked: false, isSmoothJoin: false);
        }

        shape.Freeze();
        dc.PushTransform(move);
        dc.PushOpacity(opacity);
        dc.DrawGeometry(colour, null, shape);
        dc.Pop();
        dc.Pop();
    }

    private void Roll()
    {
        _front.X = (_front.X - (Length * Motion.BeatSeconds / 6)) % Length;
        _back.X = (_back.X + (Length * Motion.BeatSeconds / 9)) % Length;
    }
}

/// <summary>An open ring that turns while a button works.</summary>
internal sealed class Spinner : FrameworkElement
{
    public Spinner()
    {
        Width = Height = 13;
        VerticalAlignment = VerticalAlignment.Center;
        var turn = new RotateTransform(0, 6.5, 6.5);
        RenderTransform = turn;
        if (Motion.On)
        {
            var round = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.8)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(round, 30);
            Loaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty, round);
            Unloaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var pen = new Pen((Brush)GetValue(System.Windows.Documents.TextElement.ForegroundProperty), 2);
        dc.DrawGeometry(null, pen, Geometry.Parse("M6.5 1A5.5 5.5 0 1 0 12 6.5"));
    }
}
