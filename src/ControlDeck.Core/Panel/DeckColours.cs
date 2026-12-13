using System.Globalization;

namespace ControlDeck.Core.Panel;

/// <summary>A colour as red, green, blue and how solid it is.</summary>
public readonly record struct Rgb(byte R, byte G, byte B, byte A = 255)
{
    public static Rgb Parse(string hex)
    {
        var value = uint.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value, hex.Length > 7 ? (byte)(value >> 24) : (byte)255);
    }

    /// <summary>This colour with <paramref name="share"/> (0 to 1) of another in it.</summary>
    public Rgb Mix(Rgb other, double share)
    {
        return new Rgb(Part(R, other.R), Part(G, other.G), Part(B, other.B));

        byte Part(byte from, byte to) => (byte)Math.Round(from + ((to - from) * share));
    }

    /// <summary>How well text in one colour reads on the other, 1 to 21 (WCAG). Small text needs 4.5.</summary>
    public double ContrastWith(Rgb other)
    {
        var (a, b) = (Light, other.Light);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private double Light => (0.2126 * Linear(R)) + (0.7152 * Linear(G)) + (0.0722 * Linear(B));

    private static double Linear(byte part) => part / 255d is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
}

/// <summary>The four colours a Windows contrast theme gives an app to draw with.</summary>
public sealed record ContrastTheme(Rgb Window, Rgb Text, Rgb Highlight, Rgb HighlightText);

/// <summary>
/// The native window's colours by name: dark and light the same as in
/// ui/src/index.css, worked out to plain RGB; with the user's Windows accent
/// colour when they want it; or only those of a Windows contrast theme.
/// </summary>
public static class DeckColours
{
    private const double Readable = 4.5;

    private static readonly (string Key, string Dark, string Light)[] Own =
    [
        ("Background", "#09090B", "#FFFFFF"),
        ("Foreground", "#FAFAFA", "#09090B"),
        ("Card", "#18181B", "#FFFFFF"),
        ("Primary", "#E4E4E7", "#18181B"),
        ("Muted", "#27272A", "#F4F4F5"),
        ("MutedText", "#9F9FA9", "#71717B"),
        ("Hover", "#9927272A", "#99F4F4F5"),
        ("Line", "#1AFFFFFF", "#E4E4E7"),
        ("Grid", "#1AFFFFFF", "#E4E4E7"), // The lines behind a graph; fainter than Line in a contrast theme.
        ("Track", "#27272A", "#F4F4F5"),
        ("Chosen", "#17FFFFFF", "#FFFFFF"),
        ("ChosenLine", "#00000000", "#00000000"), // Around what is chosen; only a contrast theme needs it.
        ("Brand", "#2FD4EC", "#007590"),
        ("BrandText", "#18181B", "#FAFAFA"),
        ("BrandSoft", "#1F2FD4EC", "#1F007590"),
        ("Chart", "#2FD4EC", "#007590"), // Stays when Brand is the user's accent, which may be close to Graphics.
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

    /// <param name="accent">The Windows accent colour, or null for the app's own.</param>
    /// <param name="contrast">The contrast theme in use, which replaces everything else.</param>
    public static IReadOnlyDictionary<string, Rgb> For(bool dark, Rgb? accent = null, ContrastTheme? contrast = null)
    {
        var colours = Own.ToDictionary(c => c.Key, c => Rgb.Parse(dark ? c.Dark : c.Light));
        if (contrast is not null)
        {
            return colours.Keys.ToDictionary(key => key, key => InContrast(key, contrast));
        }

        if (accent is { } wanted)
        {
            var brand = Fit(wanted, colours["Card"]);
            var (black, white) = (Rgb.Parse("#18181B"), new Rgb(255, 255, 255));
            colours["Brand"] = brand;
            colours["BrandSoft"] = brand with { A = 0x1F };
            colours["BrandText"] = brand.ContrastWith(black) >= brand.ContrastWith(white) ? black : white;
        }

        return colours;
    }

    /// <summary>The colour itself when text in it reads well on the background, else made lighter or darker until it does.</summary>
    public static Rgb Fit(Rgb colour, Rgb background)
    {
        var white = new Rgb(255, 255, 255);
        var black = new Rgb(0, 0, 0);
        var towards = background.ContrastWith(white) > background.ContrastWith(black) ? white : black;
        for (var share = 0d; share < 1; share += 0.05)
        {
            if (colour.Mix(towards, share) is var tried && tried.ContrastWith(background) >= Readable)
            {
                return tried;
            }
        }

        return towards;
    }

    /// <summary>Text only ever stands on the theme's own background, or on the highlight in the highlight's text colour.</summary>
    private static Rgb InContrast(string key, ContrastTheme theme)
    {
        // An older theme's highlight may be made only to stand behind text.
        var (mark, onMark) = theme.Highlight.ContrastWith(theme.Window) >= Readable && theme.HighlightText.ContrastWith(theme.Highlight) >= Readable
            ? (theme.Highlight, theme.HighlightText)
            : (theme.Text, theme.Window);
        return key switch
        {
            "Background" or "Card" or "Muted" or "Field" or "Knob" or "OkSoft" or "WarnSoft" or "BadSoft" => theme.Window,
            "Hover" or "Chosen" or "BrandSoft" => theme.Window.Mix(theme.Text, 0.15),
            "Track" or "Grid" => theme.Window.Mix(theme.Text, 0.25),
            "Off" => theme.Window.Mix(theme.Text, 0.6),
            "Brand" or "Chart" or "ChosenLine" => mark,
            "BrandText" => onMark,
            "Veil" => theme.Window with { A = 0xCC },
            _ => theme.Text,
        };
    }
}
