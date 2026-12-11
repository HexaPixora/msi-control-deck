using ControlDeck.Core.Display;

namespace ControlDeck.Core.Tests;

public class ScreenColourTests
{
    [Fact]
    public void The_plain_ramp_runs_from_black_to_full()
    {
        var ramp = ScreenColour.Identity();

        Assert.Equal(ScreenColour.Length, ramp.Length);
        for (var channel = 0; channel < 3; channel++)
        {
            Assert.Equal(0, ramp[channel * 256]);
            Assert.Equal(128 * 257, ramp[channel * 256 + 128]);
            Assert.Equal(65535, ramp[channel * 256 + 255]);
        }
    }

    [Fact]
    public void Default_is_the_plain_ramp() =>
        Assert.Equal(ScreenColour.Identity(), ScreenColour.Build(ScreenColourMode.Default));

    [Fact]
    public void Warm_keeps_red_full_and_cuts_blue_most()
    {
        var ramp = ScreenColour.Build(ScreenColourMode.Warm);
        var red = ramp[255];
        var green = ramp[256 + 255];
        var blue = ramp[512 + 255];

        Assert.Equal(65535, red);
        Assert.True(green < red);
        Assert.True(blue < green);

        // MSI's Anti-Blue balance, 292 : 281 : 213, scaled so red stays at full.
        Assert.InRange(green / 65535.0, 0.96, 0.963);
        Assert.InRange(blue / 65535.0, 0.728, 0.731);
    }

    [Fact]
    public void Warm_never_clips()
    {
        var ramp = ScreenColour.Build(ScreenColourMode.Warm);
        for (var channel = 0; channel < 3; channel++)
        {
            for (var i = 1; i < 256; i++)
            {
                Assert.True(ramp[channel * 256 + i] > ramp[channel * 256 + i - 1], $"channel {channel} entry {i} does not rise");
            }
        }
    }

    [Theory]
    [InlineData("default", ScreenColourMode.Default)]
    [InlineData("warm", ScreenColourMode.Warm)]
    [InlineData(" Warm ", ScreenColourMode.Warm)]
    public void Names_are_read(string text, ScreenColourMode expected)
    {
        Assert.True(ScreenColour.TryParse(text, out var mode));
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("srgb")]
    [InlineData("0")]
    public void Other_names_are_refused(string? text) =>
        Assert.False(ScreenColour.TryParse(text, out _));

    [Fact]
    public void Names_round_trip()
    {
        foreach (var mode in Enum.GetValues<ScreenColourMode>())
        {
            Assert.True(ScreenColour.TryParse(ScreenColour.Name(mode), out var back));
            Assert.Equal(mode, back);
        }
    }

    [Fact]
    public void The_earlier_ramp_is_put_back()
    {
        // A slightly different ramp, like one a calibration profile loads.
        var before = ScreenColour.Identity();
        for (var i = 0; i < before.Length; i++)
        {
            before[i] = (ushort)(before[i] * 0.98);
        }

        var restore = ScreenColour.RestoreRamp(before);

        Assert.Equal(before, restore);
        Assert.NotSame(before, restore);
    }

    [Fact]
    public void A_warm_ramp_left_from_an_earlier_run_is_not_put_back()
    {
        var leftOver = ScreenColour.Build(ScreenColourMode.Warm);
        // The driver may round each entry a little.
        leftOver[300] += 3;

        Assert.Equal(ScreenColour.Identity(), ScreenColour.RestoreRamp(leftOver));
    }

    [Fact]
    public void A_missing_or_broken_ramp_gives_the_plain_one()
    {
        Assert.Equal(ScreenColour.Identity(), ScreenColour.RestoreRamp(null));
        Assert.Equal(ScreenColour.Identity(), ScreenColour.RestoreRamp(new ushort[10]));
        Assert.Equal(ScreenColour.Identity(), ScreenColour.RestoreRamp(new ushort[ScreenColour.Length]));

        var falling = ScreenColour.Identity();
        falling[10] = 0;
        Assert.Equal(ScreenColour.Identity(), ScreenColour.RestoreRamp(falling));
    }

    [Fact]
    public void Only_the_warm_ramp_counts_as_ours()
    {
        Assert.True(ScreenColour.IsOurs(ScreenColour.Build(ScreenColourMode.Warm)));
        Assert.False(ScreenColour.IsOurs(ScreenColour.Identity()));
    }
}
