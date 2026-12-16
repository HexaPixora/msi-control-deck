using System.Text.Json;
using ControlDeck.Core.Panel;

namespace ControlDeck.Core.Tests;

/// <summary>Whatever the user chose in Windows, the window has to stay readable.</summary>
public class DeckColoursTests
{
    private static readonly Rgb White = new(255, 255, 255);

    /// <summary>The four contrast themes of Windows 11, and an older one whose highlight is dark on dark.</summary>
    public static TheoryData<string, string, string, string> ContrastThemes => new()
    {
        { "#202020", "#FFFFFF", "#8EE3F0", "#263B50" },
        { "#FFFAEF", "#3D3D3D", "#903909", "#FFF5E3" },
        { "#2D3236", "#FFFFFF", "#A1BFDE", "#212D3B" },
        { "#000000", "#FFFFFF", "#D6B4FD", "#2B2B2B" },
        { "#000000", "#FFFFFF", "#000080", "#FFFFFF" },
    };

    [Fact]
    public void Colours_are_read_with_and_without_transparency()
    {
        Assert.Equal(new Rgb(0x2F, 0xD4, 0xEC), Rgb.Parse("#2FD4EC"));
        Assert.Equal(new Rgb(0x2F, 0xD4, 0xEC, 0x1F), Rgb.Parse("#1F2FD4EC"));
        Assert.Equal(21, White.ContrastWith(new Rgb(0, 0, 0)), 3);
    }

    [Fact]
    public void The_apps_own_colours_stay_without_an_accent()
    {
        Assert.Equal(Rgb.Parse("#39C9EA"), DeckColours.For(dark: true)["Brand"]);
        Assert.Equal(Rgb.Parse("#00698A"), DeckColours.For(dark: false)["Brand"]);
        Assert.Equal(Rgb.Parse("#B4A3FF"), DeckColours.For(dark: true, tint: LiquidTint.Of("violet"))["Brand"]);
    }

    [Theory]
    [InlineData("#0078D4")]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#FFB900")]
    [InlineData("#D20355")]
    [InlineData("#4C4A48")]
    public void Any_accent_is_readable_in_both_themes(string hex)
    {
        foreach (var dark in new[] { true, false })
        {
            var colours = DeckColours.For(dark, Rgb.Parse(hex));
            Assert.True(colours["Brand"].ContrastWith(colours["Solid"]) >= 4.5);
            Assert.True(colours["BrandText"].ContrastWith(colours["BrandLift"]) >= 4.5);
            Assert.True(colours["BrandText"].ContrastWith(colours["Brand"]) >= 4.5);

            // The graphs keep two colours that cannot be mistaken for each other.
            Assert.Equal(DeckColours.For(dark)["Chart"], colours["Chart"]);
        }
    }

    [Fact]
    public void An_accent_that_reads_well_is_used_as_it_is() =>
        Assert.Equal(Rgb.Parse("#FFB900"), DeckColours.For(dark: true, Rgb.Parse("#FFB900"))["Brand"]);

    [Theory]
    [MemberData(nameof(ContrastThemes))]
    public void A_contrast_theme_replaces_every_colour(string window, string text, string highlight, string highlightText)
    {
        var theme = new ContrastTheme(Rgb.Parse(window), Rgb.Parse(text), Rgb.Parse(highlight), Rgb.Parse(highlightText));
        var colours = DeckColours.For(dark: true, Rgb.Parse("#D20355"), theme);
        Assert.Equal(DeckColours.For(dark: true).Keys.Order(), colours.Keys.Order());

        foreach (var behind in new[] { "Background", "Card", "Solid", "Muted", "Hover", "Chosen", "BrandSoft", "Field" })
        {
            foreach (var written in new[] { "Foreground", "MutedText", "Ok", "Warn", "Bad" })
            {
                Assert.True(colours[written].ContrastWith(colours[behind]) >= 4.5, $"{written} on {behind}");
            }
        }

        Assert.True(colours["Brand"].ContrastWith(colours["Card"]) >= 4.5);
        Assert.True(colours["BrandText"].ContrastWith(colours["Brand"]) >= 4.5);

        Assert.True(colours["Off"].ContrastWith(colours["Card"]) >= 3);
        Assert.True(colours["ChosenLine"].ContrastWith(colours["Background"]) >= 3);
    }

    [Fact]
    public void The_windows_accent_is_off_until_asked_for()
    {
        Assert.False(PanelSettings.Parse(JsonDocument.Parse("{}").RootElement).WindowsAccent);
        Assert.True(PanelSettings.Parse(JsonDocument.Parse("""{"windowsAccent":true}""").RootElement).WindowsAccent);
    }
}
