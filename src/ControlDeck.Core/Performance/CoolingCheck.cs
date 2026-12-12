using System.Globalization;

namespace ControlDeck.Core.Performance;

/// <summary>One reading taken for the cooling check.</summary>
public sealed record CoolingReading(
    double? CpuTemperatureC,
    double? CpuBusyPercent,
    double? GpuTemperatureC,
    int? GpuUtilizationPercent,
    int? FanRpm = null);

public enum CoolingVerdict
{
    /// <summary>Temperatures at light load are normal.</summary>
    Healthy,

    /// <summary>Hot at light load: dust or dried thermal paste is likely.</summary>
    NeedsService,

    /// <summary>The laptop is too busy to judge the cooling.</summary>
    Busy,

    /// <summary>Not hot, but the fan runs so fast that this proves nothing.</summary>
    FanFast,

    /// <summary>The temperatures could not be read.</summary>
    Unknown,
}

public sealed record CoolingCheckResult(
    CoolingVerdict Verdict,
    string Message,
    string? Tip,
    double? CpuTemperatureC,
    double? GpuTemperatureC,
    double? CpuBusyPercent,
    int? GpuUtilizationPercent,
    bool CpuTooHot,
    bool GpuTooHot,
    int? FanRpm = null);

/// <summary>
/// The idle cooling health check. A healthy laptop at light load sits well
/// below its limits; if it is hot while doing little, the heat is not getting
/// out, which usually means dust in the fans or worn thermal paste. A fast fan
/// hides that, so its speed counts too: it never helps a laptop pass.
/// </summary>
public static class CoolingCheck
{
    /// <summary>Light load: the CPU at most this busy (percent of the whole CPU).</summary>
    public const double LightCpuBusyPercent = 25;

    /// <summary>Light load: the graphics card at most this busy.</summary>
    public const int LightGpuPercent = 30;

    public const double CpuLimitC = 85;
    public const double GpuLimitC = 70;

    /// <summary>
    /// From this speed a cool laptop says nothing about its cooling. At light
    /// load the factory curve stayed under 4,700 RPM here, even when very hot.
    /// </summary>
    public const int FanFastRpm = 5000;

    /// <summary>
    /// How much lower the limits are with the fan at full speed. Measured here
    /// at light load: 3,600 to 7,058 RPM took 6 to 7 °C off both chips.
    /// </summary>
    public const double FanFullDropC = 5;

    /// <summary>Judges on the median of the readings, so one spike does not decide it.</summary>
    public static CoolingCheckResult Evaluate(IReadOnlyList<CoolingReading> readings)
    {
        var cpu = Median(readings.Select(r => r.CpuTemperatureC));
        var gpu = Median(readings.Select(r => r.GpuTemperatureC));
        var busy = Median(readings.Select(r => r.CpuBusyPercent));
        var gpuUse = Median(readings.Select(r => (double?)r.GpuUtilizationPercent));
        int? gpuUsePercent = gpuUse is { } g ? (int)Math.Round(g) : null;
        int? fan = Median(readings.Select(r => (double?)r.FanRpm)) is { } f ? (int)Math.Round(f) : null;

        if (cpu is null && gpu is null)
        {
            return new CoolingCheckResult(
                CoolingVerdict.Unknown,
                "The temperatures could not be read.",
                "Make sure the Control Deck agent is running with Administrator rights.",
                null, null, busy, gpuUsePercent, false, false, fan);
        }

        if (busy > LightCpuBusyPercent || gpuUsePercent > LightGpuPercent)
        {
            var load = string.Join(", ", new[]
            {
                busy is { } b ? $"CPU {Whole(b)}% busy" : null,
                gpuUsePercent is { } u ? $"graphics card {u}% busy" : null,
            }.Where(x => x is not null));
            return new CoolingCheckResult(
                CoolingVerdict.Busy,
                $"The laptop is too busy to judge the cooling ({load}).",
                "Close games and heavy apps, wait a few minutes, then check again.",
                cpu, gpu, busy, gpuUsePercent, false, false, fan);
        }

        var fanFull = fan >= LagAnalyzer.FanFullRpm;
        var cpuLimit = CpuLimitC - (fanFull ? FanFullDropC : 0);
        var gpuLimit = GpuLimitC - (fanFull ? FanFullDropC : 0);
        var cpuHot = cpu > cpuLimit;
        var gpuHot = gpu > gpuLimit;
        if (cpuHot || gpuHot)
        {
            var parts = new[]
            {
                cpuHot ? $"the CPU is at {Whole(cpu!.Value)} °C (over {Whole(cpuLimit)} °C)" : null,
                gpuHot ? $"the graphics card is at {Whole(gpu!.Value)} °C (over {Whole(gpuLimit)} °C)" : null,
            }.Where(x => x is not null);
            return new CoolingCheckResult(
                CoolingVerdict.NeedsService,
                $"At light load{(fanFull ? ", even with the fan at full speed," : "")} {string.Join(" and ", parts)}. The cooling likely needs service.",
                "Have the fans cleaned of dust and the thermal paste replaced. If that was done recently, have the heatsink's fit checked. Until then, use a cooling stand and keep the vents clear.",
                cpu, gpu, busy, gpuUsePercent, cpuHot, gpuHot, fan);
        }

        if (fan >= FanFastRpm)
        {
            return new CoolingCheckResult(
                CoolingVerdict.FanFast,
                $"The fan is running fast ({fan.Value.ToString("N0", CultureInfo.InvariantCulture)} RPM), which hides how well the laptop cools by itself.",
                "Turn Cooler Boost off, wait about five minutes, then check again.",
                cpu, gpu, busy, gpuUsePercent, false, false, fan);
        }

        return new CoolingCheckResult(
            CoolingVerdict.Healthy,
            "Temperatures at light load are normal.",
            null,
            cpu, gpu, busy, gpuUsePercent, false, false, fan);
    }

    public static double? Median(IEnumerable<double?> values)
    {
        var known = values.Where(v => v is not null).Select(v => v!.Value).Order().ToArray();
        if (known.Length == 0)
        {
            return null;
        }

        var middle = known.Length / 2;
        return known.Length % 2 == 1 ? known[middle] : (known[middle - 1] + known[middle]) / 2;
    }

    private static string Whole(double value) => value.ToString("0", CultureInfo.InvariantCulture);
}
