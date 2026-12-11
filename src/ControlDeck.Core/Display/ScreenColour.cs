namespace ControlDeck.Core.Display;

/// <summary>The colour choices for the built-in screen.</summary>
public enum ScreenColourMode
{
    /// <summary>The screen's own colours: whatever ramp was there before, or the plain one.</summary>
    Default,

    /// <summary>Less blue light, like MSI's Anti-Blue.</summary>
    Warm,
}

/// <summary>
/// Gamma ramps for the built-in screen. MSI True Color does not support this
/// laptop's panel (it is missing from MSI's own panel list). Warm follows the
/// Anti-Blue tint in MSI's helper program instead: a gamma ramp, no driver and
/// no profile.
/// A ramp is 256 red, then 256 green, then 256 blue entries, as
/// <c>SetDeviceGammaRamp</c> takes them.
/// </summary>
public static class ScreenColour
{
    public const int Entries = 256;
    public const int Length = Entries * 3;

    /// <summary>
    /// MSI's Anti-Blue (MSIGeneralControl, <c>SetGammaIni(164, 153, 85)</c>) sets entry i to i * (value + 128),
    /// so red, green and blue stand at 292 : 281 : 213. MSI's version also brightens red and green past the
    /// plain ramp (257) and clips the brightest shades. Here the same balance is scaled so red stays at full
    /// and nothing clips: blue ends at about 73 %.
    /// </summary>
    public static readonly (double Red, double Green, double Blue) WarmScale = (1.0, 281.0 / 292.0, 213.0 / 292.0);

    /// <summary>The name the panel and the settings file use.</summary>
    public static string Name(ScreenColourMode mode) => mode switch
    {
        ScreenColourMode.Warm => "warm",
        _ => "default",
    };

    /// <summary>Reads a name from the panel or the settings file. Anything else is refused.</summary>
    public static bool TryParse(string? text, out ScreenColourMode mode)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "default":
                mode = ScreenColourMode.Default;
                return true;
            case "warm":
                mode = ScreenColourMode.Warm;
                return true;
            default:
                mode = ScreenColourMode.Default;
                return false;
        }
    }

    /// <summary>The plain ramp: entry i is i * 257, so 255 maps to 65535.</summary>
    public static ushort[] Identity() => Scaled(1, 1, 1);

    /// <summary>The ramp for a mode. Default is the plain ramp; the screen's earlier ramp is chosen by <see cref="RestoreRamp"/>.</summary>
    public static ushort[] Build(ScreenColourMode mode) => mode switch
    {
        ScreenColourMode.Warm => Scaled(WarmScale.Red, WarmScale.Green, WarmScale.Blue),
        _ => Identity(),
    };

    /// <summary>
    /// The ramp to put back for Default, from the one the screen had before Warm was applied.
    /// A ramp that is one of ours (left over from an earlier run) or does not look like a
    /// gamma ramp is not kept; the plain ramp is used instead.
    /// </summary>
    public static ushort[] RestoreRamp(ushort[]? before)
    {
        if (before is null || before.Length != Length || !IsRising(before) || IsOurs(before))
        {
            return Identity();
        }

        return (ushort[])before.Clone();
    }

    /// <summary>Whether a ramp is the one a non-default mode sets, give or take rounding by the driver.</summary>
    public static bool IsOurs(ushort[] ramp) =>
        Enum.GetValues<ScreenColourMode>()
            .Where(mode => mode != ScreenColourMode.Default)
            .Any(mode => Matches(ramp, Build(mode)));

    /// <summary>Whether two ramps are the same within <paramref name="tolerance"/> per entry.</summary>
    public static bool Matches(ushort[] ramp, ushort[] expected, int tolerance = 256)
    {
        if (ramp.Length != expected.Length)
        {
            return false;
        }

        for (var i = 0; i < ramp.Length; i++)
        {
            if (Math.Abs(ramp[i] - expected[i]) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Each channel never goes down, and does not stay flat at zero.</summary>
    private static bool IsRising(ushort[] ramp)
    {
        for (var channel = 0; channel < 3; channel++)
        {
            var start = channel * Entries;
            for (var i = 1; i < Entries; i++)
            {
                if (ramp[start + i] < ramp[start + i - 1])
                {
                    return false;
                }
            }

            if (ramp[start + Entries - 1] == 0)
            {
                return false;
            }
        }

        return true;
    }

    private static ushort[] Scaled(double red, double green, double blue)
    {
        var ramp = new ushort[Length];
        ReadOnlySpan<double> scales = [red, green, blue];
        for (var channel = 0; channel < 3; channel++)
        {
            for (var i = 0; i < Entries; i++)
            {
                var value = Math.Round(i * 257 * scales[channel], MidpointRounding.AwayFromZero);
                ramp[channel * Entries + i] = (ushort)Math.Clamp(value, 0, ushort.MaxValue);
            }
        }

        return ramp;
    }
}
