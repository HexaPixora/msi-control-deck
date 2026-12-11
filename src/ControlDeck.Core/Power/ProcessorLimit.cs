using System.Globalization;

namespace ControlDeck.Core.Power;

/// <summary>
/// The CPU speed cap Control Deck offers: the Windows "Maximum processor state"
/// of the active power plan, set to the same value on mains and battery. This
/// is an ordinary Windows setting, not a firmware call. 99% is the usual way to
/// switch Turbo Boost off: Windows then keeps the CPU at or below its base clock.
/// </summary>
public static class ProcessorLimit
{
    public const int Turbo = 100;
    public const int NoTurbo = 99;

    public static readonly IReadOnlyList<int> Percents = [Turbo, NoTurbo, 80, 60];

    /// <summary>Accepts only one of <see cref="Percents"/>, written as plain digits.</summary>
    public static int? Parse(string? arg) =>
        int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) && Percents.Contains(percent)
            ? percent
            : null;
}

/// <summary>
/// The CPU cap as set in Windows, and how fast the CPU is running right now.
/// <see cref="LimitPercent"/> below 100 means Windows or the firmware is
/// holding the CPU back (heat, power or the cap itself).
/// </summary>
public sealed record CpuStatus(
    int? MaxStateAcPercent,
    int? MaxStateDcPercent,
    int? SpeedMhz,
    int? BaseMhz,
    double? LimitPercent,
    string? Error);
