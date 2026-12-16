using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>A card of its own on the screen, in the look of the main window: its colours behind glass, standing still.</summary>
internal sealed class GlassPane : Grid
{
    private readonly Liquid _liquid = new();
    private readonly Border _shadow = new() { Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = 0.42 } };
    private readonly Border _card = new() { BorderThickness = new Thickness(1) };

    public GlassPane(UIElement? content = null)
    {
        _card.Child = content;

        // The shadow has a border of its own: an effect on the card would blur its words.
        _shadow.SetResourceReference(Border.BackgroundProperty, "Background");
        _card.SetResourceReference(Border.BackgroundProperty, "CardFill");
        _card.SetResourceReference(Border.BorderBrushProperty, "CardEdge");
        Children.Add(_shadow);
        Children.Add(_liquid);
        Children.Add(_card);
        Radius = 18;
        SizeChanged += (_, _) => Cut();
    }

    public double Radius
    {
        get => _card.CornerRadius.TopLeft;
        set
        {
            _shadow.CornerRadius = _card.CornerRadius = new CornerRadius(value);
            Cut();
        }
    }

    /// <summary>Puts the colours the main window has now in a small window and on its card.</summary>
    /// <param name="mode">The performance mode, which the colours may follow; null while unknown.</param>
    public void Dress(FrameworkElement root, PanelSettings settings, string? mode)
    {
        var look = settings.Look;
        var colours = Palette.Now(settings, mode);
        Palette.Apply(root, colours);
        _liquid.Show(look.TintFor(mode), colours, look.StrengthFactor, plain: Palette.Contrast is not null);
    }

    private void Cut() => _liquid.Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), Radius, Radius);
}

/// <summary>
/// A small window with one glass card, for the tray and the notifications.
/// The CPU draws it: it stands still, and the graphics driver need not be loaded for it.
/// </summary>
internal abstract class GlassWindow : Window
{
    /// <summary>Room around the card for its shadow.</summary>
    protected const double Room = 18;

    private readonly bool _quiet;

    /// <param name="quiet">Never takes the focus away from what the user is doing.</param>
    protected GlassWindow(bool quiet)
    {
        _quiet = quiet;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = !quiet;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ControlDeck.App;component/Native/Styles.xaml", UriKind.Relative) });
        SetResourceReference(ForegroundProperty, "Foreground");
        Pane = new GlassPane { Margin = new Thickness(Room) };
        Content = Pane;
    }

    protected GlassPane Pane { get; }

    /// <summary>Whether Windows and the user want things to move.</summary>
    protected bool Moves { get; private set; }

    protected void Dress(PanelSettings settings, string? mode)
    {
        Moves = settings.Look.Motion && SystemParameters.ClientAreaAnimation;
        Pane.Dress(this, settings, mode);
    }

    /// <summary>Comes into sight from a little beside its place.</summary>
    protected void Enter(double x, double y)
    {
        var move = new TranslateTransform();
        Pane.RenderTransform = move;
        if (!Moves)
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            return;
        }

        var soft = new QuinticEase { EasingMode = EasingMode.EaseOut };
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = soft });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = soft });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this);
        source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
        var style = GetWindowLongPtr(source.Handle, GwlExStyle) | WsExToolWindow;
        SetWindowLongPtr(source.Handle, GwlExStyle, _quiet ? style | WsExNoActivate : style);
    }

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;
    private const long WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern long GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern long SetWindowLongPtr(IntPtr hwnd, int index, long value);
}
