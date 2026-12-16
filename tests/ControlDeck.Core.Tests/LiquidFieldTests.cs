using System.Text.Json;
using ControlDeck.Core.Panel;

namespace ControlDeck.Core.Tests;

public class LiquidFieldTests
{
    private const int Columns = 48;
    private const int Rows = 32;

    /// <summary>Text stands on glass over colours that never stop moving: it has to be readable wherever they are.</summary>
    [Theory]
    [InlineData(true, "normal")]
    [InlineData(true, "clear")]
    [InlineData(true, "solid")]
    [InlineData(false, "normal")]
    [InlineData(false, "clear")]
    [InlineData(false, "solid")]
    public void Text_on_a_card_stays_readable_over_every_colour(bool dark, string glass)
    {
        var worst = new Dictionary<string, (double Contrast, string Where)>();
        foreach (var tint in LiquidTint.Choices)
        {
            var colours = DeckColours.For(dark, tint: LiquidTint.Of(tint.Value), glass: glass);
            foreach (var strength in LookSettings.Strengths)
            {
                var look = LookSettings.Default with { Strength = strength.Value };
                for (var second = 0; second < 60; second += 4)
                {
                    foreach (var point in Picture(second, LiquidTint.Of(tint.Value), colours["Background"], look.StrengthFactor, LiquidField.Limit(colours)).Distinct())
                    {
                        var card = colours["Card"].On(Of(point));
                        foreach (var behind in new[] { "", "Muted", "Hover" })
                        {
                            var back = behind.Length == 0 ? card : colours[behind].On(card);
                            foreach (var written in new[] { "Foreground", "MutedText" })
                            {
                                var contrast = colours[written].ContrastWith(back);
                                if (contrast < worst.GetValueOrDefault(written, (99, "")).Item1)
                                {
                                    worst[written] = (contrast, $"{written} on a card {behind} over {tint.Label}, {strength.Label}: {contrast:0.00}");
                                }
                            }
                        }
                    }
                }
            }
        }

        Assert.All(worst.Values, found => Assert.True(found.Contrast >= 4.5, string.Join("; ", worst.Values.Select(w => w.Where))));
    }

    [Fact]
    public void The_colours_drift_without_a_jump()
    {
        var tint = LiquidTint.Of("orange");
        var before = Picture(0, tint, new Rgb(7, 10, 19), 1);
        Assert.Equal(before, Picture(0, tint, new Rgb(7, 10, 19), 1));
        for (var step = 1; step < 800; step++)
        {
            var now = Picture(step / 12d, tint, new Rgb(7, 10, 19), 1);
            for (var i = 0; i < now.Length; i++)
            {
                Assert.InRange(Math.Abs(Of(now[i]).R - Of(before[i]).R), 0, 4);
            }

            before = now;
        }
    }

    [Fact]
    public void Without_strength_only_the_background_is_left() =>
        Assert.All(Picture(12, LiquidTint.Of("rose"), new Rgb(1, 2, 3), 0), point => Assert.Equal(new Rgb(1, 2, 3), Of(point)));

    [Fact]
    public void One_tint_turns_into_another()
    {
        var (blue, rose) = (LiquidTint.Of("blue"), LiquidTint.Of("rose"));
        Assert.Equal(blue, blue.Towards(rose, 0));
        Assert.Equal(rose, blue.Towards(rose, 1));
    }

    [Fact]
    public void The_look_is_read_and_a_damaged_value_is_the_usual_one()
    {
        Assert.Equal(LookSettings.Default, Read("{}"));
        Assert.Equal(LookSettings.Default, Read("""{"look":7}"""));
        Assert.Equal(LookSettings.Default, Read("""{"look":{"strength":"loud","tint":3,"motion":"no","glass":null}}"""));
        Assert.Equal(
            new LookSettings("calm", false, "rose", "solid", false, false, false),
            Read("""{"look":{"strength":"calm","followMode":false,"tint":"rose","glass":"solid","background":false,"motion":false,"light":false}}"""));
    }

    [Fact]
    public void The_colours_follow_the_mode_until_one_is_chosen()
    {
        Assert.Equal(LiquidTint.Of("orange"), LookSettings.Default.TintFor("highest"));
        Assert.Equal(LiquidTint.Of("blue"), LookSettings.Default.TintFor("balanced"));
        Assert.Equal(LiquidTint.Of("violet"), LookSettings.Default.TintFor("low-power"));
        Assert.Equal(LiquidTint.Of("blue"), LookSettings.Default.TintFor(null));
        Assert.Equal(LiquidTint.Of("green"), (LookSettings.Default with { FollowMode = false, Tint = "green" }).TintFor("highest"));
    }

    private static LookSettings Read(string json) => PanelSettings.Parse(JsonDocument.Parse(json).RootElement).Look;

    private static int[] Picture(double seconds, LiquidTint tint, Rgb background, double strength, double limit = 1)
    {
        var points = new int[Columns * Rows];
        LiquidField.Paint(points, Columns, Rows, seconds, tint, background, strength, limit);
        return points;
    }

    private static Rgb Of(int point) => new((byte)(point >> 16), (byte)(point >> 8), (byte)point);
}
