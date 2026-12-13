using System.Windows;
using System.Windows.Media;

namespace ControlDeck.App.Native;

/// <summary>The window's colours, dark and light: the same as in ui/src/index.css, worked out to plain RGB.</summary>
internal static class Palette
{
    private static readonly (string Key, string Dark, string Light)[] Colours =
    [
        ("Background", "#09090B", "#FFFFFF"),
        ("Foreground", "#FAFAFA", "#09090B"),
        ("Card", "#18181B", "#FFFFFF"),
        ("Primary", "#E4E4E7", "#18181B"),
        ("Muted", "#27272A", "#F4F4F5"),
        ("MutedText", "#9F9FA9", "#71717B"),
        ("Hover", "#9927272A", "#99F4F4F5"),
        ("Line", "#1AFFFFFF", "#E4E4E7"),
        ("Track", "#27272A", "#F4F4F5"),
        ("Chosen", "#17FFFFFF", "#FFFFFF"),
        ("Brand", "#2FD4EC", "#007590"),
        ("BrandText", "#18181B", "#FAFAFA"),
        ("BrandSoft", "#1F2FD4EC", "#1F007590"),
        ("Graphics", "#E989E1", "#B139AB"),
        ("Ok", "#42CB80", "#17A35F"),
        ("OkSoft", "#1A42CB80", "#1A17A35F"),
        ("Warn", "#F5AE39", "#E38F00"),
        ("WarnSoft", "#1AF5AE39", "#1AE38F00"),
        ("Bad", "#FF6467", "#E7000B"),
        ("BadSoft", "#1AFF6467", "#1AE7000B"),
        ("Field", "#0BFFFFFF", "#FFFFFF"),
        ("Off", "#3F3F46", "#D4D4D8"),
        ("Knob", "#FAFAFA", "#FFFFFF"),
        ("Thumb", "#33FFFFFF", "#33000000"),
        ("Veil", "#B3000000", "#66000000"),
    ];

    /// <summary>Puts the colours in the window; everything in it follows at once.</summary>
    public static void Apply(FrameworkElement root, bool dark)
    {
        foreach (var (key, darkColour, lightColour) in Colours)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColour : lightColour));
            brush.Freeze();
            root.Resources[key] = brush;
        }
    }
}
