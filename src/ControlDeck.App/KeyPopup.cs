using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ControlDeck.Core.FnKeys;

namespace ControlDeck.App;

/// <summary>
/// The on-screen popup for a key, laid out like MSI's own: a square tile with a
/// large icon, near the bottom in the middle of the screen, sized to the screen
/// as MSI sizes it (304×268 at 3840 pixels wide). It never takes focus and
/// clicks pass through it. A native window rather than a second web view, so it
/// shows instantly.
///
/// The tile is drawn here. A picture of the same name in
/// <c>%LOCALAPPDATA%\ControlDeck\key-icons\dark</c> (or <c>light</c>), for
/// example <c>mic-off.png</c>, is shown in its place: that is how a user can
/// keep the images of their own MSI install. None are shipped with Control Deck.
/// </summary>
internal sealed class KeyPopup : Window
{
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(1300);

    /// <summary>MSI's tile: 304×268 pixels on a 3840×2160 screen, its top 1.77 heights above the screen's bottom.</summary>
    private const double TileWidth = 304, TileHeight = 268, ReferenceWidth = 3840, ReferenceHeight = 2160, TopFactor = 1.77;

    public static string IconFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlDeck", "key-icons");

    private readonly Image _picture;
    private readonly Border _card;
    private readonly TextBlock _glyph;
    private readonly TextBlock _caption;
    private readonly DispatcherTimer _hide;
    private readonly Dictionary<string, BitmapImage?> _pictures = new(StringComparer.OrdinalIgnoreCase);

    public KeyPopup()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        Opacity = 0;

        _picture = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);

        _glyph = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
        _caption = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(_glyph);
        stack.Children.Add(_caption);

        // The drawn tile, in MSI's proportions: its card sits inside the 304×268 picture with room for a shadow.
        _card = new Border
        {
            Child = stack,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.4 },
        };

        var root = new Grid();
        root.Children.Add(_card);
        root.Children.Add(_picture);
        Content = root;

        _hide = new DispatcherTimer { Interval = Hold };
        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
            fade.Completed += (_, _) =>
            {
                if (!_hide.IsEnabled)
                {
                    Hide();
                }
            };
            BeginAnimation(OpacityProperty, fade);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle);
        SetWindowLongPtr(handle, GwlExStyle, style | WsExNoActivate | WsExToolWindow | WsExTransparent);
    }

    /// <summary>Shows a popup, or replaces the one on screen and starts its time again.</summary>
    public void Present(FnPopup popup, bool dark)
    {
        Place();
        Apply(popup, dark);
        _hide.Stop();
        if (!IsVisible)
        {
            Show();
        }

        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(100)));
        _hide.Start();
    }

    /// <summary>Forgets loaded pictures, so pictures added to the folder since are used.</summary>
    public void ReloadPictures() => _pictures.Clear();

    private void Place()
    {
        // As MSI does: a share of the primary screen, then its top 1.77 tile heights above the screen's bottom.
        var wide = SystemParameters.PrimaryScreenWidth;
        var high = SystemParameters.PrimaryScreenHeight;
        var dpi = VisualTreeHelper.GetDpi(this);
        Width = TileWidth * (wide * dpi.DpiScaleX / ReferenceWidth) / dpi.DpiScaleX;
        Height = TileHeight * (high * dpi.DpiScaleY / ReferenceHeight) / dpi.DpiScaleY;
        Left = (wide - Width) / 2;
        Top = high - Height * TopFactor;
    }

    private void Apply(FnPopup popup, bool dark)
    {
        // MSI's pictures have fixed colours, which a contrast theme does not allow.
        var contrast = Native.Palette.Contrast;
        var picture = contrast is null ? Picture(popup.Icon, dark) : null;
        _picture.Source = picture;
        _picture.Visibility = picture is null ? Visibility.Collapsed : Visibility.Visible;
        _card.Visibility = picture is null ? Visibility.Visible : Visibility.Collapsed;
        if (picture is not null)
        {
            return;
        }

        // MSI's two looks: "on" is a dark tile with a white icon, "off" a lighter tile with a grey icon.
        var (glyph, symbolFont, on) = Glyph(popup.Icon);
        var width = Width;
        _card.Margin = new Thickness(width * 0.055, width * 0.055, width * 0.055, width * 0.075);
        _card.CornerRadius = new CornerRadius(width * 0.03);
        _card.Background = new SolidColorBrush(dark
            ? (on ? Color.FromArgb(0xF2, 0x16, 0x20, 0x2C) : Color.FromArgb(0xF2, 0x42, 0x4D, 0x59))
            : (on ? Color.FromArgb(0xF2, 0xF4, 0xF6, 0xF8) : Color.FromArgb(0xF2, 0xBC, 0xC8, 0xD6)));
        var foreground = dark
            ? (on ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromRgb(0xA4, 0xAA, 0xB0))
            : (on ? Color.FromRgb(0x18, 0x20, 0x2A) : Color.FromRgb(0x4A, 0x52, 0x5C));
        if (popup.Icon == FnPopupIcon.Problem)
        {
            foreground = dark ? Color.FromRgb(0xF0, 0xB4, 0x4C) : Color.FromRgb(0xA8, 0x6A, 0x0C);
        }

        _card.BorderThickness = new Thickness(contrast is null ? 0 : 2);
        if (contrast is not null)
        {
            foreground = Color.FromRgb(contrast.Text.R, contrast.Text.G, contrast.Text.B);
            _card.Background = new SolidColorBrush(Color.FromRgb(contrast.Window.R, contrast.Window.G, contrast.Window.B));
            _card.BorderBrush = new SolidColorBrush(foreground);
        }

        _glyph.Text = glyph;
        _glyph.FontFamily = symbolFont ? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") : new FontFamily("Segoe UI Light, Segoe UI");
        _glyph.FontSize = width * (symbolFont ? 0.28 : 0.26);
        _glyph.Foreground = new SolidColorBrush(foreground);

        // MSI's tiles carry no words; the drawn ones name the state, since some icons alone are ambiguous.
        _caption.Text = popup.Title;
        _caption.FontSize = Math.Max(10, width * 0.085);
        _caption.Margin = new Thickness(6, width * 0.04, 6, 0);
        _caption.Foreground = new SolidColorBrush(Color.FromArgb(contrast is null ? (byte)0xD0 : (byte)0xFF, foreground.R, foreground.G, foreground.B));
    }

    private BitmapImage? Picture(FnPopupIcon icon, bool dark)
    {
        var name = FnPopups.FileName(icon);
        foreach (var theme in dark ? new[] { "dark", "light" } : new[] { "light", "dark" })
        {
            var path = Path.Combine(IconFolder, theme, name);
            if (!_pictures.TryGetValue(path, out var picture))
            {
                picture = Load(path);
                _pictures[path] = picture;
            }

            if (picture is not null)
            {
                return picture;
            }
        }

        return null;
    }

    private static BitmapImage? Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad; // do not keep the file open
            picture.UriSource = new Uri(path);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Glyph, whether it is from the symbol font, and whether the tile shows the "on" look.</summary>
    private static (string Glyph, bool SymbolFont, bool On) Glyph(FnPopupIcon icon) => icon switch
    {
        FnPopupIcon.MicOn => ("", true, true),
        FnPopupIcon.MicOff => ("", true, false),
        FnPopupIcon.CameraOn => ("", true, true),
        FnPopupIcon.CameraOff => ("", true, false),
        FnPopupIcon.ModeExtreme => ("", true, true),
        FnPopupIcon.ModeBalanced => ("", true, true),
        FnPopupIcon.ModeSuperBattery => ("", true, true),
        FnPopupIcon.KeyboardLight => ("", true, true),
        FnPopupIcon.FnLockOn => ("", true, true),
        FnPopupIcon.FnLockOff => ("", true, false),
        FnPopupIcon.TouchpadOn => ("", true, true),
        FnPopupIcon.TouchpadOff => ("", true, false),
        FnPopupIcon.CapsLockOn => ("AA", false, true),
        FnPopupIcon.CapsLockOff => ("aa", false, false),
        FnPopupIcon.NumLockOn => ("123", false, true),
        FnPopupIcon.NumLockOff => ("123", false, false),
        FnPopupIcon.Profile => ("\uE77B", true, true),
        FnPopupIcon.Memory => ("\uEEA0", true, true),
        FnPopupIcon.OverlayOn => ("\uE7F4", true, true),
        FnPopupIcon.OverlayOff => ("\uE7F4", true, false),
        FnPopupIcon.CoolingNormal => ("\uE9CA", true, false),
        FnPopupIcon.CoolingAuto or FnPopupIcon.CoolingMax => ("\uE9CA", true, true),
        _ => ("", true, true),
    };

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20;
    private const long WsExToolWindow = 0x80;
    private const long WsExNoActivate = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern long GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern long SetWindowLongPtr(IntPtr hwnd, int index, long value);
}
