using System.Globalization;

namespace ControlDeck.Core.Power;

/// <summary>
/// The CPU speed choices Control Deck offers. Each one is a whole
/// <see cref="ProcessorPlan"/>: ordinary Windows power-plan settings, set the
/// same on mains and battery, never a firmware call.
/// <list type="bullet">
/// <item>A percentage sets "Maximum processor state". 100 lets the CPU boost;
/// 99 is the usual way to switch Turbo Boost off: Windows then keeps the CPU at
/// or below its base clock.</item>
/// <item>A steady clock sets "Maximum processor frequency" in MHz and leaves the
/// state at 100, so the CPU may boost up to that clock and no further. It gives
/// games a steady clock in place of turbo spikes followed by heat throttling.</item>
/// </list>
/// </summary>
public static class ProcessorLimit
{
    public const int Turbo = 100;
    public const int NoTurbo = 99;

    /// <summary>"Maximum processor frequency" 0 means no cap.</summary>
    public const int NoClockCap = 0;

    public static readonly IReadOnlyList<int> Percents = [Turbo, NoTurbo, 80, 60];

    /// <summary>Steady clocks in MHz, with <see cref="NoClockCap"/> for none.</summary>
    public static readonly IReadOnlyList<int> ClocksMhz = [NoClockCap, 4200, 3800, 3400];

    /// <summary>Accepts only one of <see cref="Percents"/>, written as plain digits.</summary>
    public static int? Parse(string? arg) => ParseOffered(arg, Percents);

    /// <summary>Accepts only one of <see cref="ClocksMhz"/>, written as plain digits.</summary>
    public static int? ParseClock(string? arg) => ParseOffered(arg, ClocksMhz);

    private static int? ParseOffered(string? arg, IReadOnlyList<int> offered) =>
        int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && offered.Contains(value)
            ? value
            : null;
}

/// <summary>One power-plan setting, for mains (AC) and battery (DC).</summary>
public readonly record struct PlanValue(int Ac, int Dc)
{
    public static PlanValue Both(int value) => new(value, value);
}

/// <summary>
/// The processor settings Control Deck manages in the active power plan. On a
/// hybrid CPU Windows keeps each one twice: the plain setting for efficiency
/// class 0 and the "1" setting for class 1. Measured on an i7-13700H: class 0
/// is the E-cores and class 1 the P-cores, so PROCFREQMAX caps the E-cores and
/// PROCFREQMAX1 the P-cores, and PROCTHROTTLEMAX 99 alone leaves the P-cores
/// free to boost. Control Deck therefore always writes both classes alike.
/// </summary>
public sealed record ProcessorPlan(
    PlanValue MaxState,
    PlanValue MaxState1,
    PlanValue MaxFrequency,
    PlanValue MaxFrequency1)
{
    /// <summary>A percentage cap on every core, with any clock cap removed.</summary>
    public static ProcessorPlan ForPercent(int percent) =>
        new(PlanValue.Both(percent), PlanValue.Both(percent), PlanValue.Both(ProcessorLimit.NoClockCap), PlanValue.Both(ProcessorLimit.NoClockCap));

    /// <summary>
    /// A clock cap on every core. The state goes to 100: below it Windows holds
    /// the CPU under its base clock and a higher MHz cap would do nothing.
    /// </summary>
    public static ProcessorPlan ForClock(int mhz) =>
        new(PlanValue.Both(ProcessorLimit.Turbo), PlanValue.Both(ProcessorLimit.Turbo), PlanValue.Both(mhz), PlanValue.Both(mhz));

    /// <summary>
    /// Which offered choice the plan matches: a percentage ("100", "99", "80",
    /// "60") or a steady clock in MHz ("4200", "3800", "3400"). Null when the
    /// plan matches none, for example when the two core classes differ.
    /// </summary>
    public string? Choice
    {
        get
        {
            foreach (var percent in ProcessorLimit.Percents)
            {
                if (this == ForPercent(percent))
                {
                    return percent.ToString(CultureInfo.InvariantCulture);
                }
            }

            foreach (var mhz in ProcessorLimit.ClocksMhz)
            {
                if (mhz != ProcessorLimit.NoClockCap && this == ForClock(mhz))
                {
                    return mhz.ToString(CultureInfo.InvariantCulture);
                }
            }

            return null;
        }
    }
}

/// <summary>
/// The CPU cap as set in Windows, and how fast the CPU is running right now.
/// The state and clock figures are the P-core class (class 1), the one that
/// decides whether the CPU boosts. <see cref="Choice"/> is the offered choice
/// the whole plan matches, or null. <see cref="LimitPercent"/> below 100 means
/// Windows or the firmware is holding the CPU back (heat, power or the cap itself).
/// </summary>
public sealed record CpuStatus(
    int? MaxStateAcPercent,
    int? MaxStateDcPercent,
    int? SpeedMhz,
    int? BaseMhz,
    double? LimitPercent,
    string? Error,
    string? Choice = null,
    int? ClockCapAcMhz = null,
    int? ClockCapDcMhz = null);
