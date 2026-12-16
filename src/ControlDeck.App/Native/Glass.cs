using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ControlDeck.App.Native;

/// <summary>Marks the window's glass cards, so they can rise and catch light.</summary>
internal static class Glass
{
    public static readonly DependencyProperty IsCardProperty = DependencyProperty.RegisterAttached("IsCard", typeof(bool), typeof(Glass), new PropertyMetadata(false));

    public static bool GetIsCard(DependencyObject element) => (bool)element.GetValue(IsCardProperty);

    public static void SetIsCard(DependencyObject element, bool value) => element.SetValue(IsCardProperty, value);
}

/// <summary>
/// The light on the card under the mouse. It lies over the whole window as one
/// layer of its own, so the cards under it need not be drawn again for it.
/// </summary>
internal sealed class CardLight : FrameworkElement
{
    private const double Radius = 260;

    private static readonly DependencyProperty GlowProperty =
        DependencyProperty.Register("Glow", typeof(double), typeof(CardLight), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly RadialGradientBrush _light = new(Color.FromArgb(0x21, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { GradientOrigin = new(0.5, 0.5) };
    private Rect _card;
    private CornerRadius _corners;
    private Point _at;
    private Border? _under;

    public CardLight()
    {
        IsHitTestVisible = false;
        _light.Freeze();
    }

    /// <summary>Follows the mouse over an element; its cards are lit, and only inside <paramref name="view"/> when they scroll.</summary>
    public void Follow(UIElement over, Func<bool> wanted)
    {
        over.PreviewMouseMove += (_, e) => Move(e, wanted());
        over.MouseLeave += (_, _) => Leave();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if ((double)GetValue(GlowProperty) is not (> 0.01 and var glow))
        {
            return;
        }

        dc.PushClip(new RectangleGeometry(_card, _corners.TopLeft, _corners.TopLeft));
        dc.PushOpacity(glow);
        dc.DrawEllipse(_light, null, _at, Radius, Radius);
        dc.Pop();
        dc.Pop();
    }

    private void Move(MouseEventArgs e, bool wanted)
    {
        var card = wanted ? CardOf(e.OriginalSource as DependencyObject) : null;
        if (card is null)
        {
            Leave();
            return;
        }

        if (card != _under)
        {
            _under = card;
            SetValue(GlowProperty, 0d);
            Motion.To(this, GlowProperty, 1, 350);
        }

        _at = e.GetPosition(this);
        _corners = card.CornerRadius;
        _card = new Rect(card.TranslatePoint(default, this), card.RenderSize);

        // A card that is partly scrolled away is lit only where it is seen.
        if (ScrollerOf(card) is { } view)
        {
            _card = Rect.Intersect(_card, new Rect(view.TranslatePoint(default, this), view.RenderSize));
            if (_card.IsEmpty)
            {
                Leave();
                return;
            }
        }

        InvalidateVisual();
    }

    private void Leave()
    {
        if (_under is not null)
        {
            _under = null;
            Motion.To(this, GlowProperty, 0, 350);
        }
    }

    private static Border? CardOf(DependencyObject? element)
    {
        for (; element is not null; element = Above(element))
        {
            if (element is Border border && Glass.GetIsCard(border))
            {
                return border;
            }
        }

        return null;
    }

    private static ScrollViewer? ScrollerOf(DependencyObject? element)
    {
        for (; element is not null; element = Above(element))
        {
            if (element is ScrollViewer view)
            {
                return view;
            }
        }

        return null;
    }

    // The text under the mouse can be a part of a text block, which is no visual.
    private static DependencyObject? Above(DependencyObject element) =>
        element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
