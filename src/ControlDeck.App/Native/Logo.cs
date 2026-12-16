using System.Windows;
using System.Windows.Media;

namespace ControlDeck.App.Native;

/// <summary>The HexaPixora mark, drawn in the text colour around it.</summary>
internal sealed class HexaPixoraMark : FrameworkElement
{
    private static readonly Geometry Shape = Geometry.Parse(
        "M891 0C1385.07 0 1778 408.754 1778 903.5C1778 925.513 1777.22 947.356 1775.69 969H1024V1796.96C980.665 1803.57 936.257 1807 891 1807C870.825 1807 850.818 1806.32 831 1804.98V1613.39C831.666 1613.44 832.333 1613.5 833 1613.55V1.88965C852.164 0.636437 871.503 0 891 0ZM781 1800.15C714.693 1791.84 650.767 1776.09 590 1753.79V1010.92H470V1699.12C191.359 1545.76 4 1245.13 4 903.5C4 561.867 191.359 261.239 470 107.883V794.078H590V54H587.836C649.248 31.2798 713.906 15.2621 781 6.8457V1800.15ZM1759.21 1089C1692.63 1413.06 1455.14 1675.87 1144 1769.83V1567.46C1348.23 1485.85 1505.56 1308.34 1563.17 1089H1759.21ZM279 563.889C225.43 664.843 195 780.534 195 903.5C195 1026.47 225.43 1142.16 279 1243.11V563.889ZM1024 752H1571.23C1512.64 475.004 1296.7 258.017 1024 203.997V752Z");

    public static readonly DependencyProperty ColourProperty =
        DependencyProperty.Register(nameof(Colour), typeof(Brush), typeof(HexaPixoraMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public HexaPixoraMark()
    {
        IsHitTestVisible = false;
        SetResourceReference(ColourProperty, "Foreground");
    }

    public Brush? Colour
    {
        get => (Brush?)GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight) / 1815;
        dc.PushTransform(new ScaleTransform(size, size));
        dc.DrawGeometry(Colour, null, Shape);
        dc.Pop();
    }
}

/// <summary>The app's own mark: an open ring around a dot.</summary>
internal sealed class DeckMark : FrameworkElement
{
    private static readonly Geometry Ring = Geometry.Parse("M16.7 8.2A6.05 6.05 0 1 0 16.7 15.8");

    private static readonly DependencyProperty LineProperty = Colour("Line");
    private static readonly DependencyProperty DotProperty = Colour("Dot");
    private static readonly DependencyProperty DiscProperty = Colour("Disc");
    private static readonly DependencyProperty EdgeProperty = Colour("Edge");

    public DeckMark()
    {
        IsHitTestVisible = false;
        SetResourceReference(LineProperty, "Foreground");
        SetResourceReference(DotProperty, "Brand");
        SetResourceReference(DiscProperty, "Grip");
        SetResourceReference(EdgeProperty, "Edge");
    }

    /// <summary>With the round disc of the program's icon behind it.</summary>
    public bool HasDisc { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        // Without its disc the mark itself fills the place.
        var size = Math.Min(ActualWidth, ActualHeight);
        var scale = HasDisc ? size / 24 : size / 15.4;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, HasDisc ? 0 : -4.3 * scale, HasDisc ? 0 : -4.3 * scale));
        if (HasDisc)
        {
            dc.DrawEllipse((Brush?)GetValue(DiscProperty), new Pen((Brush?)GetValue(EdgeProperty), 0.4), new Point(12, 12), 11.4, 11.4);
        }

        dc.DrawGeometry(null, new Pen((Brush?)GetValue(LineProperty), 2.4), Ring);
        dc.DrawEllipse((Brush?)GetValue(DotProperty), null, new Point(12, 12), 1.7, 1.7);
        dc.Pop();
    }

    private static DependencyProperty Colour(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(DeckMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
