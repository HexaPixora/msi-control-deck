namespace ControlDeck.Core.Firmware;

/// <summary>The keyboard light as read. Level 0 is off, 3 the brightest.</summary>
public sealed record KeyboardLightReport(bool Available, int? Level, string? Error);

/// <summary>
/// The keyboard light at 0xD3: bit 7 is always set, the low two bits are the
/// level. From MSI's own code (UserScenario.SetScenarioMode) and its log on
/// this laptop, which wrote 80, 82 and 83 here and read the same values back
/// through Get_AP. 81 is the step between, as in msi-ec (base 0x80, three levels).
/// </summary>
public static class KeyboardLight
{
    public const int MaxLevel = 3;

    public static int? LevelOf(byte raw) => (raw & ~MaxLevel) == FirmwareMap.KeyboardLightBase ? raw & MaxLevel : null;

    public static byte Raw(int level) => (byte)(FirmwareMap.KeyboardLightBase | level);

    public static string Name(int level) => level switch { 0 => "off", 1 => "low", 2 => "medium", _ => "high" };

    /// <summary>
    /// What "off on battery" does when the charger goes in or out. The level is
    /// put back only if the light is still off: a level set by hand stays.
    /// </summary>
    /// <param name="back">The level to put back, from the last unplug.</param>
    public static (int? Set, int? Back) OnPowerChange(bool offOnBattery, bool pluggedIn, int level, int? back) =>
        pluggedIn
            ? (level == 0 ? back : null, null)
            : offOnBattery && level > 0 ? (0, level) : (null, back);
}
