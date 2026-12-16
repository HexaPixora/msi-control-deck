using System.Windows;
using System.Windows.Media;
using ControlDeck.Core.Panel;
using Microsoft.Win32;
using Drawn = System.Drawing;

namespace ControlDeck.App.Native;

/// <summary>Puts the colours of <see cref="DeckColours"/> in the window, following what Windows is set to.</summary>
internal static class Palette
{
    /// <summary>The contrast theme Windows uses now, or null. Asked from Windows each time: a theme can change while the app runs.</summary>
    public static ContrastTheme? Contrast => System.Windows.Forms.SystemInformation.HighContrast
        ? new ContrastTheme(Of(Drawn.SystemColors.Window), Of(Drawn.SystemColors.WindowText), Of(Drawn.SystemColors.Highlight), Of(Drawn.SystemColors.HighlightText))
        : null;

    /// <summary>The accent colour chosen in Windows Settings > Personalisation, stored as 0xAABBGGRR.</summary>
    private static Rgb? Accent =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", null) is int value
            ? new Rgb((byte)value, (byte)(value >> 8), (byte)(value >> 16))
            : null;

    /// <param name="mode">The performance mode, whose colours the window may take.</param>
    public static IReadOnlyDictionary<string, Rgb> Now(PanelSettings settings, string? mode) =>
        DeckColours.For(TitleBar.IsDark(settings.Theme), settings.WindowsAccent ? Accent : null, Contrast, settings.Look.TintFor(mode), settings.Look.Glass);

    /// <summary>Everything in the window follows at once.</summary>
    public static void Apply(FrameworkElement root, IReadOnlyDictionary<string, Rgb> colours)
    {
        foreach (var (key, colour) in colours)
        {
            root.Resources[key] = Solid(colour);
        }

        // What light does to glass, made of the plain colours.
        var plain = Contrast is not null || colours["Card"].A == 255;
        var (edge, top) = (colours["Edge"], colours["EdgeTop"]);
        root.Resources["CardFill"] = Sheen(colours["Sheen"], colours["Card"]);
        root.Resources["PanelFill"] = Sheen(colours["Sheen"], colours["Solid"]);
        root.Resources["CardEdge"] = plain ? Solid(colours["Line"]) : Down(top, edge, 26);
        root.Resources["ChosenFill"] = Solid(colours["Chosen"]);
        root.Resources["ChosenEdge"] = plain ? Solid(colours["ChosenLine"]) : Down(top, colours["ChosenLine"], 14);
        root.Resources["ButtonFill"] = Down(colours["Chosen"], colours["Hover"], 32);
        root.Resources["BrandFill"] = Down(colours["BrandLift"], colours["Brand"], 34);
        root.Resources["BrandEdge"] = plain ? Solid(colours["Brand"]) : Down(new Rgb(255, 255, 255, 0x8C), new Rgb(255, 255, 255, 0), 9);
        foreach (var tone in new[] { "Ok", "Warn", "Bad" })
        {
            root.Resources[tone + "Line"] = Solid(colours[tone] with { A = plain ? (byte)255 : (byte)0x50 });
        }
    }

    public static Color ColourOf(Rgb colour) => Color.FromArgb(colour.A, colour.R, colour.G, colour.B);

    private static Brush Solid(Rgb colour) => Frozen(new SolidColorBrush(ColourOf(colour)));

    /// <summary>From one colour at the top to another, over a fixed height.</summary>
    private static Brush Down(Rgb from, Rgb to, double height) => Frozen(new LinearGradientBrush(ColourOf(from), ColourOf(to), new Point(0, 0), new Point(0, height)) { MappingMode = BrushMappingMode.Absolute });

    /// <summary>A colour with light falling on its upper left corner.</summary>
    private static Brush Sheen(Rgb light, Rgb colour)
    {
        // Both as one colour, so a card needs only one layer.
        var (a, b) = (light.A / 255d, colour.A / 255d);
        var both = a + (b * (1 - a));
        var lit = colour.Mix(light, both == 0 ? 0 : a / both) with { A = (byte)Math.Round(both * 255) };
        return Frozen(new LinearGradientBrush(ColourOf(lit), ColourOf(colour), new Point(0.2, 0), new Point(0.48, 0.5)));
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Rgb Of(Drawn.Color colour) => new(colour.R, colour.G, colour.B);
}
