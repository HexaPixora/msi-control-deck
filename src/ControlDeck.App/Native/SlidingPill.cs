using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ControlDeck.App.Native;

/// <summary>
/// The glass mark behind what is chosen. It flows to the next choice: the edge
/// in front hurries, the one behind follows.
/// </summary>
internal sealed class SlidingPill : FrameworkElement
{
    private static readonly DependencyProperty StartProperty = Edge("Start");
    private static readonly DependencyProperty EndProperty = Edge("End");

    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(SlidingPill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineProperty =
        DependencyProperty.Register(nameof(Line), typeof(Brush), typeof(SlidingPill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private FrameworkElement? _target;
    private bool _placed;
    private (double Start, double End) _goal;

    public SlidingPill()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        SetResourceReference(FillProperty, "ChosenFill");
        SetResourceReference(LineProperty, "ChosenEdge");
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? Line
    {
        get => (Brush?)GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public double Radius { get; set; } = 10;

    public Orientation Way { get; set; } = Orientation.Horizontal;

    /// <summary>The filled mark of the profiles, in the window's colour.</summary>
    public SlidingPill Coloured()
    {
        SetResourceReference(FillProperty, "BrandFill");
        SetResourceReference(LineProperty, "BrandEdge");
        return this;
    }

    /// <summary>Goes behind an element that is laid out in the same parent, or away with null.</summary>
    public void MoveTo(FrameworkElement? target)
    {
        var known = _placed && _target is not null;
        _target = target;
        Place(slides: known);
    }

    /// <summary>The sizes changed: at its place at once.</summary>
    public void Settle() => Place(slides: false);

    protected override void OnRender(DrawingContext dc)
    {
        var (start, end) = ((double)GetValue(StartProperty), (double)GetValue(EndProperty));
        if (_target is null || end - start < 2)
        {
            return;
        }

        var box = Way == Orientation.Horizontal ? new Rect(start, 0, end - start, ActualHeight) : new Rect(0, start, ActualWidth, end - start);
        box.Inflate(-0.5, -0.5);
        dc.DrawRoundedRectangle(Fill, Line is { } line ? new Pen(line, 1) : null, box, Radius, Radius);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Settle();
    }

    private static DependencyProperty Edge(string name) =>
        DependencyProperty.Register(name, typeof(double), typeof(SlidingPill), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private void Place(bool slides)
    {
        if (_target is not { IsVisible: true, ActualWidth: > 0 } target || !IsVisible || !IsAncestorShared(target))
        {
            _placed = false;
            InvalidateVisual();
            return;
        }

        var at = target.TranslatePoint(default, this);
        var (start, end) = Way == Orientation.Horizontal ? (at.X, at.X + target.ActualWidth) : (at.Y, at.Y + target.ActualHeight);
        if (_placed && _goal == (start, end))
        {
            // Every reading says again what is chosen.
            return;
        }

        _placed = true;
        _goal = (start, end);
        if (!slides || !Motion.On)
        {
            BeginAnimation(StartProperty, null);
            BeginAnimation(EndProperty, null);
            SetValue(StartProperty, start);
            SetValue(EndProperty, end);
            return;
        }

        var forward = start > (double)GetValue(StartProperty);
        Motion.To(this, StartProperty, start, forward ? 520 : 260, spring: forward);
        Motion.To(this, EndProperty, end, forward ? 260 : 520, spring: !forward);
    }

    private bool IsAncestorShared(Visual target) => VisualTreeHelper.GetParent(this) is Visual parent && parent.IsAncestorOf(target);
}
