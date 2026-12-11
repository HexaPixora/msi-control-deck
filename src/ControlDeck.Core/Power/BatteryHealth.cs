namespace ControlDeck.Core.Power;

/// <summary>
/// One battery as Windows reports it through IOCTL_BATTERY_QUERY_INFORMATION
/// and IOCTL_BATTERY_QUERY_STATUS, with the raw values and sentinels intact.
/// Capacities are mWh, voltage mV, rate mW (negative while discharging),
/// estimated time in seconds.
/// </summary>
public sealed record BatteryReading(
    uint Capabilities,
    string Chemistry,
    uint DesignedCapacity,
    uint FullChargedCapacity,
    uint CycleCount,
    uint PowerState,
    uint Capacity,
    uint Voltage,
    int Rate,
    uint EstimatedSeconds);

/// <summary>
/// Battery health and power, read-only from Windows. Null means Windows does
/// not report that figure. <see cref="RateWatts"/> is positive while charging
/// and negative while discharging. <see cref="MinutesToFull"/> counts to the
/// charge limit when one is set.
/// </summary>
public sealed record BatteryReport(
    bool Present,
    string? Chemistry,
    double? DesignCapacityWh,
    double? FullChargeCapacityWh,
    double? RemainingWh,
    double? WearPercent,
    int? CycleCount,
    bool PluggedIn,
    bool Charging,
    bool Discharging,
    double? RateWatts,
    int? MinutesToFull,
    int? MinutesToEmpty,
    string? Error)
{
    public static BatteryReport Missing(string? error) =>
        new(false, null, null, null, null, null, null, false, false, false, null, null, null, error);
}

/// <summary>Turns raw Windows battery readings into the figures the panel shows.</summary>
public static class BatteryHealth
{
    // Constants from Windows' batclass.h.
    public const uint CapacityRelative = 0x40000000;
    public const uint UnknownCapacity = 0xFFFFFFFF;
    public const int UnknownRate = unchecked((int)0x80000000);
    public const uint UnknownTime = 0xFFFFFFFF;
    public const uint PowerOnLine = 0x1;
    public const uint Discharging = 0x2;
    public const uint Charging = 0x4;

    /// <summary>
    /// Combines every battery Windows lists into one report, as Windows does
    /// for its own battery icon. <paramref name="chargeLimitPercent"/> is the
    /// firmware charge limit, if known, so time to full counts to that limit.
    /// </summary>
    public static BatteryReport FromReadings(IReadOnlyList<BatteryReading> readings, int? chargeLimitPercent = null)
    {
        if (readings.Count == 0)
        {
            return BatteryReport.Missing(null);
        }

        // Relative capacities are percentages, not energy: no watts or wear can be worked out.
        var absolute = readings.All(r => (r.Capabilities & CapacityRelative) == 0);
        var design = absolute ? Sum(readings, r => r.DesignedCapacity) : null;
        var full = absolute ? Sum(readings, r => r.FullChargedCapacity) : null;
        var remaining = absolute ? Sum(readings, r => r.Capacity) : null;
        var rate = absolute ? SumRate(readings) : null;

        var pluggedIn = readings.Any(r => (r.PowerState & PowerOnLine) != 0);
        var charging = readings.Any(r => (r.PowerState & Charging) != 0);
        var discharging = !charging && readings.Any(r => (r.PowerState & Discharging) != 0);

        // Some drivers report a discharge rate without its sign.
        if (rate is { } r0 && discharging && r0 > 0)
        {
            rate = -r0;
        }

        // A cycle count of zero means the battery does not keep one.
        var cycles = readings.Max(r => r.CycleCount);

        return new BatteryReport(
            true,
            string.Join("+", readings.Select(r => r.Chemistry.Trim('\0', ' ')).Where(c => c.Length > 0).Distinct()) is { Length: > 0 } c ? c : null,
            ToWh(design),
            ToWh(full),
            ToWh(remaining),
            WearPercent(design, full),
            cycles > 0 ? (int)Math.Min(cycles, int.MaxValue) : null,
            pluggedIn,
            charging,
            discharging,
            rate is { } mw ? Math.Round(mw / 1000.0, 1) : null,
            charging ? MinutesToFull(remaining, full, rate, chargeLimitPercent) : null,
            discharging ? MinutesToEmpty(readings, remaining, rate) : null,
            null);
    }

    /// <summary>How much of the design capacity the battery has lost, in percent (0 to 100), one decimal.</summary>
    public static double? WearPercent(long? designMwh, long? fullMwh)
    {
        if (designMwh is not { } design || fullMwh is not { } full || design <= 0 || full <= 0)
        {
            return null;
        }

        var wear = (1 - (double)full / design) * 100;
        return Math.Round(Math.Clamp(wear, 0, 100), 1);
    }

    /// <summary>Minutes until the battery reaches full, or the charge limit when one is below 100%.</summary>
    public static int? MinutesToFull(long? remainingMwh, long? fullMwh, long? rateMw, int? chargeLimitPercent)
    {
        if (remainingMwh is not { } remaining || fullMwh is not { } full || rateMw is not { } rate || rate <= 0 || full <= 0)
        {
            return null;
        }

        var target = chargeLimitPercent is { } limit and > 0 and < 100 ? full * limit / 100.0 : full;
        var left = Math.Max(0, target - remaining);
        return (int)Math.Ceiling(left / rate * 60);
    }

    private static int? MinutesToEmpty(IReadOnlyList<BatteryReading> readings, long? remainingMwh, long? rateMw)
    {
        // Windows' estimate is only remaining capacity over the momentary rate, so
        // it jumps with every load change; work it out from the (smoothed) rate
        // first and fall back to Windows' figure when there is no rate.
        if (MinutesToEmpty(remainingMwh, rateMw) is { } minutes)
        {
            return minutes;
        }

        return readings.Count == 1 && readings[0].EstimatedSeconds is var seconds and not UnknownTime and > 0
            ? (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero)
            : null;
    }

    /// <summary>Minutes until empty at the current discharge rate (rate is negative while discharging).</summary>
    public static int? MinutesToEmpty(long? remainingMwh, long? rateMw) =>
        remainingMwh is { } remaining && rateMw is { } rate && rate < 0
            ? (int)Math.Round(remaining / (double)-rate * 60, MidpointRounding.AwayFromZero)
            : null;

    private static long? Sum(IReadOnlyList<BatteryReading> readings, Func<BatteryReading, uint> pick)
    {
        long total = 0;
        foreach (var reading in readings)
        {
            var value = pick(reading);
            if (value == UnknownCapacity)
            {
                return null;
            }

            total += value;
        }

        return total;
    }

    private static long? SumRate(IReadOnlyList<BatteryReading> readings)
    {
        long total = 0;
        foreach (var reading in readings)
        {
            if (reading.Rate == UnknownRate)
            {
                return null;
            }

            total += reading.Rate;
        }

        return total;
    }

    private static double? ToWh(long? mwh) => mwh is { } v ? Math.Round(v / 1000.0, 1) : null;
}
