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

    /// <summary>What is seen where this colour lies on another one that nothing shows through.</summary>
    public Rgb On(Rgb behind) => behind.Mix(this, A / 255d);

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
/// The window's colours by name, in plain RGB: dark and light, with the buttons in the colour of
/// the liquid behind them or in the user's Windows accent colour; or only those of a Windows
/// contrast theme. The cards are glass: their colour lets some of the liquid through.
/// </summary>
public static class DeckColours
{
    private const double Readable = 4.5;

    private static readonly (string Key, string Dark, string Light)[] Own =
    [
        ("Background", "#070A13", "#DFE6F3"),
        ("Foreground", "#F6F8FC", "#10141F"),
        ("Card", "#80131726", "#80FFFFFF"),
        ("Sheen", "#16FFFFFF", "#66FFFFFF"), // The light on a card's upper left corner.
        ("Edge", "#21FFFFFF", "#BFFFFFFF"), // Around a card, with its brighter top.
        ("EdgeTop", "#57FFFFFF", "#FFFFFF"),
        ("Solid", "#161B2C", "#F5F7FD"), // Where nothing may show through: lists, tooltips, panels over a page.
        ("Muted", "#3D000000", "#171E2D55"), // Sunk into the glass.
        ("MutedText", "#B6BDCC", "#485063"),
        ("Hover", "#0FFFFFFF", "#66FFFFFF"),
        ("Line", "#1AFFFFFF", "#1A141E3C"),
        ("Grid", "#1AFFFFFF", "#1A141E3C"), // The lines behind a graph; fainter than Line in a contrast theme.
        ("Track", "#21FFFFFF", "#241E2D55"),
        ("Chosen", "#2BFFFFFF", "#EBFFFFFF"),
        ("ChosenLine", "#21FFFFFF", "#BFFFFFFF"),
        ("Brand", "#39C9EA", "#00698A"),
        ("BrandLift", "#39C9EA", "#00698A"), // The upper end of a filled button.
        ("BrandText", "#0B0F18", "#FFFFFF"),
        ("BrandSoft", "#2E39C9EA", "#2E00698A"),
        ("Chart", "#3FD6EE", "#007590"), // Stays when Brand changes, which may be close to Graphics.
        ("Graphics", "#EE96E6", "#A12F9B"),
        ("First", "#5B8DF5", "#2F63D6"), // Two sessions side by side; told apart without seeing red or green too.
        ("Second", "#D9822B", "#C25A00"),
        ("OnPair", "#0B0F18", "#FFFFFF"), // Their letters.
        ("Factory", "#29AAB9D7", "#293C4B6E"), // The factory's part of the fan curve.
        ("Ok", "#4FD78D", "#0B7A43"),
        ("OkSoft", "#244FD78D", "#240B7A43"),
        ("Warn", "#F7B84A", "#8F5600"),
        ("WarnSoft", "#24F7B84A", "#248F5600"),
        ("Bad", "#FF7A7C", "#C81E25"),
        ("BadSoft", "#24FF7A7C", "#24C81E25"),
        ("Field", "#3D000000", "#171E2D55"),
        ("Off", "#33FFFFFF", "#421E2D55"),
        ("Knob", "#FFFFFF", "#FFFFFF"),
        ("Grip", "#161C2C", "#FFFFFF"), // A handle on the fan curve.
        ("Thumb", "#33FFFFFF", "#33000000"),
        ("Veil", "#99000000", "#66142040"),
    ];

    /// <param name="accent">The Windows accent colour, or null for the liquid's.</param>
    /// <param name="contrast">The contrast theme in use, which replaces everything else.</param>
    /// <param name="tint">The liquid behind the cards; null is the usual blue.</param>
    /// <param name="glass">One of <see cref="LookSettings.Glasses"/>.</param>
    public static IReadOnlyDictionary<string, Rgb> For(bool dark, Rgb? accent = null, ContrastTheme? contrast = null, LiquidTint? tint = null, string glass = "normal")
    {
        var colours = Own.ToDictionary(c => c.Key, c => Rgb.Parse(dark ? c.Dark : c.Light));
        if (contrast is not null)
        {
            return colours.Keys.ToDictionary(key => key, key => InContrast(key, contrast));
        }

        if (glass != "normal")
        {
            var clear = glass == "clear";
            colours["Card"] = Rgb.Parse(dark ? (clear ? "#59131726" : "#E6151A2A") : clear ? "#57FFFFFF" : "#EBFAFBFF");
            colours["Sheen"] = colours["Sheen"] with { A = dark ? (byte)(clear ? 0x1A : 0x08) : (byte)0x66 };
        }

        tint ??= LiquidTint.Of("blue");
        var brand = Fit(accent ?? (dark ? tint.Dark : tint.Light), colours["Solid"]);
        var (black, white) = (colours["BrandText"] with { R = 0x0B, G = 0x0F, B = 0x18 }, new Rgb(255, 255, 255));
        colours["Brand"] = brand;
        colours["BrandSoft"] = brand with { A = 0x2E };
        colours["BrandText"] = brand.ContrastWith(black) >= brand.ContrastWith(white) ? black : white;

        // Never so light that the text on the button suffers.
        colours["BrandLift"] = brand.Mix(white, colours["BrandText"] == black ? 0.28 : 0.04);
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
            "Background" or "Card" or "Sheen" or "Solid" or "Muted" or "Field" or "Knob" or "Grip" or "OnPair" or "OkSoft" or "WarnSoft" or "BadSoft" => theme.Window,
            "Hover" or "Chosen" or "BrandSoft" => theme.Window.Mix(theme.Text, 0.15),
            "Track" or "Grid" or "Factory" => theme.Window.Mix(theme.Text, 0.25),
            "Off" => theme.Window.Mix(theme.Text, 0.6),
            "Brand" or "BrandLift" or "Chart" or "First" or "ChosenLine" => mark,
            "BrandText" => onMark,
            "Veil" => theme.Window with { A = 0xCC },
            _ => theme.Text,
        };
    }
}
