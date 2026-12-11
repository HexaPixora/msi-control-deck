using System.Globalization;

namespace ControlDeck.Core.Performance;

/// <summary>One reading taken for the cooling check.</summary>
public sealed record CoolingReading(
    double? CpuTemperatureC,
    double? CpuBusyPercent,
    double? GpuTemperatureC,
    int? GpuUtilizationPercent);

public enum CoolingVerdict
{
    /// <summary>Temperatures at light load are normal.</summary>
    Healthy,

    /// <summary>Hot at light load: dust or dried thermal paste is likely.</summary>
    NeedsService,

    /// <summary>The laptop is too busy to judge the cooling.</summary>
    Busy,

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
    bool GpuTooHot);

/// <summary>
/// The idle cooling health check. A healthy laptop at light load sits well
/// below its limits; if it is hot while doing little, the heat is not getting
/// out, which usually means dust in the fans or worn thermal paste.
/// </summary>
public static class CoolingCheck
{
    /// <summary>Light load: the CPU at most this busy (percent of the whole CPU).</summary>
    public const double LightCpuBusyPercent = 25;

    /// <summary>Light load: the graphics card at most this busy.</summary>
    public const int LightGpuPercent = 30;

    public const double CpuLimitC = 85;
    public const double GpuLimitC = 70;

    /// <summary>Judges on the median of the readings, so one spike does not decide it.</summary>
    public static CoolingCheckResult Evaluate(IReadOnlyList<CoolingReading> readings)
    {
        var cpu = Median(readings.Select(r => r.CpuTemperatureC));
        var gpu = Median(readings.Select(r => r.GpuTemperatureC));
        var busy = Median(readings.Select(r => r.CpuBusyPercent));
        var gpuUse = Median(readings.Select(r => (double?)r.GpuUtilizationPercent));
        int? gpuUsePercent = gpuUse is { } g ? (int)Math.Round(g) : null;

        if (cpu is null && gpu is null)
        {
            return new CoolingCheckResult(
                CoolingVerdict.Unknown,
                "The temperatures could not be read.",
                "Make sure the Control Deck agent is running with Administrator rights.",
                null, null, busy, gpuUsePercent, false, false);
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
                cpu, gpu, busy, gpuUsePercent, false, false);
        }

        var cpuHot = cpu > CpuLimitC;
        var gpuHot = gpu > GpuLimitC;
        if (cpuHot || gpuHot)
        {
            var parts = new[]
            {
                cpuHot ? $"the CPU is at {Whole(cpu!.Value)} °C (over {Whole(CpuLimitC)} °C)" : null,
                gpuHot ? $"the graphics card is at {Whole(gpu!.Value)} °C (over {Whole(GpuLimitC)} °C)" : null,
            }.Where(x => x is not null);
            return new CoolingCheckResult(
                CoolingVerdict.NeedsService,
                $"At light load {string.Join(" and ", parts)}. The cooling likely needs service.",
                "Have the fans cleaned of dust and the thermal paste replaced. Until then, use a cooling stand and keep the vents clear.",
                cpu, gpu, busy, gpuUsePercent, cpuHot, gpuHot);
        }

        return new CoolingCheckResult(
            CoolingVerdict.Healthy,
            "Temperatures at light load are normal.",
            null,
            cpu, gpu, busy, gpuUsePercent, false, false);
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
