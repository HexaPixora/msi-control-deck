using System.Globalization;

namespace ControlDeck.Core.Performance;

/// <summary>
/// Turns a recording into a short report: how much of the session each cause
/// of slowdown was present, the worst minutes, and what to do about it.
/// Every share is counted over the samples where that reading was available.
/// </summary>
public static class LagAnalyzer
{
    /// <summary>At or above this the CPU is at its thermal limit on this laptop.</summary>
    public const double CpuHotC = 95;

    /// <summary>Windows' "% Performance Limit" below this means heat, power or a cap holds the CPU back.</summary>
    public const double CpuLimitedBelowPercent = 99.5;

    /// <summary>Memory in use at or above this share of the total counts as pressure.</summary>
    public const double MemoryFullShare = 0.90;

    /// <summary>Pages read back from disk per second at or above this counts as pressure.</summary>
    public const double HardFaultsPressure = 1000;

    /// <summary>A cause is reported once it covers at least this share of the session.</summary>
    public const double ReportShare = 0.05;

    /// <summary>A background process is reported from this average CPU use, in percent of the whole CPU.</summary>
    public const double BackgroundCpuPercent = 5;

    public const int WorstMinuteCount = 3;
    public const int TopBackgroundCount = 5;

    private static readonly HashSet<string> NotBackground = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System Idle Process", "_Total",
    };

    public static bool IsCpuHot(LagSample s) => s.CpuTemperatureC >= CpuHotC;

    public static bool IsCpuLimited(LagSample s) => s.CpuLimitPercent < CpuLimitedBelowPercent;

    public static bool IsCpuThrottled(LagSample s) => IsCpuHot(s) || IsCpuLimited(s);

    /// <summary>
    /// GPU use from which a cap counts. This GPU reports its power and thermal
    /// bits even when nearly idle (seen: 0x24 at 2% use and 12 W), which slows
    /// nothing down, so capping is counted only while the GPU is working.
    /// </summary>
    public const int GpuBusyPercent = 30;

    public static bool IsGpuBusy(LagSample s) => s.GpuUtilizationPercent is null or >= GpuBusyPercent;

    public static bool IsGpuPowerCapped(LagSample s) => s.GpuReasons is { } r && r.IsPowerCapped() && IsGpuBusy(s);

    public static bool IsGpuThermalCapped(LagSample s) => s.GpuReasons is { } r && r.IsThermalCapped() && IsGpuBusy(s);

    public static bool IsGpuCapped(LagSample s) => IsGpuPowerCapped(s) || IsGpuThermalCapped(s);

    public static bool IsMemoryPressure(LagSample s) =>
        (s.MemoryTotalBytes > 0 && (double)s.MemoryUsedBytes / s.MemoryTotalBytes >= MemoryFullShare) ||
        s.HardFaultsPerSecond >= HardFaultsPressure;

    public static LagReport Build(
        IReadOnlyList<LagSample> samples,
        string? game,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        bool trimmed = false,
        IReadOnlyCollection<string>? gameProcesses = null)
    {
        var cpu = SummarizeCpu(samples);
        var gpu = SummarizeGpu(samples);
        var memory = SummarizeMemory(samples);
        var background = TopBackground(samples, gameProcesses ?? (game is null ? [] : [game]));

        return new LagReport(
            game,
            startedAt,
            endedAt,
            Math.Max(0, (endedAt - startedAt).TotalSeconds),
            samples.Count,
            trimmed,
            cpu,
            gpu,
            memory,
            WorstMinutes(samples),
            background,
            Findings(cpu, gpu, memory, background));
    }

    /// <summary>Share (0 to 1) of the samples with a known value that also meet the condition.</summary>
    public static double Share(IReadOnlyList<LagSample> samples, Func<LagSample, bool> known, Func<LagSample, bool> condition)
    {
        var total = 0;
        var hits = 0;
        foreach (var sample in samples)
        {
            if (!known(sample))
            {
                continue;
            }

            total++;
            if (condition(sample))
            {
                hits++;
            }
        }

        return total == 0 ? 0 : (double)hits / total;
    }

    private static CpuSummary SummarizeCpu(IReadOnlyList<LagSample> samples)
    {
        static bool Known(LagSample s) => s.CpuTemperatureC is not null || s.CpuLimitPercent is not null;
        var temperatures = samples.Where(s => s.CpuTemperatureC is not null).Select(s => s.CpuTemperatureC!.Value).ToArray();
        var speeds = samples.Where(s => s.CpuSpeedMhz is not null).Select(s => s.CpuSpeedMhz!.Value).ToArray();
        var limits = samples.Where(s => s.CpuLimitPercent is not null).Select(s => s.CpuLimitPercent!.Value).ToArray();

        return new CpuSummary(
            Share(samples, Known, IsCpuThrottled),
            Share(samples, s => s.CpuTemperatureC is not null, IsCpuHot),
            Share(samples, s => s.CpuLimitPercent is not null, IsCpuLimited),
            Average(temperatures),
            temperatures.Length == 0 ? null : temperatures.Max(),
            speeds.Length == 0 ? null : (int)Math.Round(speeds.Average()),
            limits.Length == 0 ? null : limits.Min(),
            samples.Any(Known));
    }

    private static GpuSummary SummarizeGpu(IReadOnlyList<LagSample> samples)
    {
        static bool Known(LagSample s) => s.GpuReasons is not null;
        var temperatures = samples.Where(s => s.GpuTemperatureC is not null).Select(s => s.GpuTemperatureC!.Value).ToArray();
        var power = samples.Where(s => s.GpuPowerW is not null).Select(s => s.GpuPowerW!.Value).ToArray();
        var clocks = samples.Where(s => s.GpuClockMhz is not null).Select(s => (double)s.GpuClockMhz!.Value).ToArray();
        var use = samples.Where(s => s.GpuUtilizationPercent is not null).Select(s => (double)s.GpuUtilizationPercent!.Value).ToArray();

        return new GpuSummary(
            Share(samples, Known, IsGpuCapped),
            Share(samples, Known, IsGpuPowerCapped),
            Share(samples, Known, IsGpuThermalCapped),
            Average(temperatures),
            temperatures.Length == 0 ? null : temperatures.Max(),
            Average(power),
            clocks.Length == 0 ? null : (int)Math.Round(clocks.Average()),
            use.Length == 0 ? null : (int)Math.Round(use.Average()),
            samples.Any(s => Known(s) || s.GpuTemperatureC is not null));
    }

    private static MemorySummary SummarizeMemory(IReadOnlyList<LagSample> samples)
    {
        var withTotal = samples.Where(s => s.MemoryTotalBytes > 0).ToArray();
        var used = withTotal.Select(s => (double)s.MemoryUsedBytes / s.MemoryTotalBytes).ToArray();
        var faults = samples.Where(s => s.HardFaultsPerSecond is not null).Select(s => s.HardFaultsPerSecond!.Value).ToArray();

        return new MemorySummary(
            Share(samples, s => s.MemoryTotalBytes > 0 || s.HardFaultsPerSecond is not null, IsMemoryPressure),
            used.Length == 0 ? 0 : used.Average(),
            used.Length == 0 ? 0 : used.Max(),
            Average(faults),
            faults.Length == 0 ? null : faults.Max(),
            withTotal.Length == 0 ? 0 : withTotal[^1].MemoryTotalBytes);
    }

    /// <summary>
    /// Splits the session into whole minutes from the first sample and ranks
    /// them by the share of seconds with any slowdown cause present.
    /// </summary>
    public static IReadOnlyList<WorstMinute> WorstMinutes(IReadOnlyList<LagSample> samples, int count = WorstMinuteCount)
    {
        if (samples.Count == 0)
        {
            return [];
        }

        var start = samples[0].At;
        return samples
            .GroupBy(s => (int)Math.Floor((s.At - start).TotalMinutes))
            .Select(minute =>
            {
                var seconds = minute.ToArray();
                var cpu = seconds.Count(IsCpuThrottled);
                var gpu = seconds.Count(IsGpuCapped);
                var memory = seconds.Count(IsMemoryPressure);
                var any = seconds.Count(s => IsCpuThrottled(s) || IsGpuCapped(s) || IsMemoryPressure(s));
                var cause = new (string Name, int Count)[] { ("cpu", cpu), ("gpu", gpu), ("memory", memory) }
                    .OrderByDescending(c => c.Count)
                    .First();
                return new WorstMinute(
                    minute.Key,
                    start + TimeSpan.FromMinutes(minute.Key),
                    (double)any / seconds.Length,
                    cause.Count == 0 ? "none" : cause.Name,
                    Average(seconds.Where(s => s.CpuTemperatureC is not null).Select(s => s.CpuTemperatureC!.Value).ToArray()),
                    Average(seconds.Where(s => s.GpuTemperatureC is not null).Select(s => s.GpuTemperatureC!.Value).ToArray()));
            })
            .Where(m => m.ProblemShare > 0)
            .OrderByDescending(m => m.ProblemShare)
            .ThenByDescending(m => m.CpuTemperatureC ?? 0)
            .ThenBy(m => m.Minute)
            .Take(count)
            .ToArray();
    }

    /// <summary>
    /// Average CPU use per process name over the whole session (a second the
    /// process was not among the busiest counts as zero), leaving out the game.
    /// </summary>
    public static IReadOnlyList<ProcessUse> TopBackground(
        IReadOnlyList<LagSample> samples, IReadOnlyCollection<string> gameProcesses, int count = TopBackgroundCount)
    {
        if (samples.Count == 0)
        {
            return [];
        }

        var games = new HashSet<string>(gameProcesses.Select(GameList.Normalize), StringComparer.OrdinalIgnoreCase);
        var totals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in samples.SelectMany(s => s.TopProcesses))
        {
            if (NotBackground.Contains(process.Name) || games.Contains(GameList.Normalize(process.Name)))
            {
                continue;
            }

            totals[process.Name] = totals.GetValueOrDefault(process.Name) + process.CpuPercent;
        }

        return totals
            .Select(t => new ProcessUse(t.Key, Math.Round(t.Value / samples.Count, 1)))
            .Where(p => p.AverageCpuPercent >= 0.1)
            .OrderByDescending(p => p.AverageCpuPercent)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToArray();
    }

    public static IReadOnlyList<LagFinding> Findings(
        CpuSummary cpu, GpuSummary gpu, MemorySummary memory, IReadOnlyList<ProcessUse> background)
    {
        var findings = new List<LagFinding>();

        if (cpu.HotShare >= ReportShare)
        {
            findings.Add(new LagFinding(
                "cpu-heat",
                Severity(cpu.HotShare),
                cpu.HotShare,
                $"CPU was at {CpuHotC:0} °C or more for {Percent(cpu.HotShare)} of the session.",
                "Clean the fans and vents or use a cooling stand. If that does not help, the thermal paste likely needs replacing."));
        }

        if (cpu.LimitedShare >= ReportShare)
        {
            findings.Add(new LagFinding(
                "cpu-limit",
                Severity(cpu.LimitedShare),
                cpu.LimitedShare,
                $"Windows held the CPU below full speed for {Percent(cpu.LimitedShare)} of the session.",
                "Plug in the charger, choose the Highest performance mode while playing, and keep the CPU limit at 100%."));
        }

        if (gpu.ThermalShare >= ReportShare)
        {
            findings.Add(new LagFinding(
                "gpu-heat",
                Severity(gpu.ThermalShare),
                gpu.ThermalShare,
                $"The graphics card slowed itself down because of heat while busy for {Percent(gpu.ThermalShare)} of the session.",
                "Clean the fans or use a cooling stand, and turn on Cooler Boost while playing."));
        }

        if (gpu.PowerCapShare >= ReportShare)
        {
            var power = gpu.AveragePowerW is { } w ? $" (about {w.ToString("0", CultureInfo.InvariantCulture)} W on average)" : "";
            findings.Add(new LagFinding(
                "gpu-power",
                Severity(gpu.PowerCapShare),
                gpu.PowerCapShare,
                $"The graphics card hit its power limit while busy for {Percent(gpu.PowerCapShare)} of the session{power}.",
                "The power limit is fixed on this laptop. Keep the charger plugged in, lower graphics settings or cap the frame rate."));
        }

        if (memory.PressureShare >= ReportShare)
        {
            findings.Add(new LagFinding(
                "memory",
                Severity(memory.PressureShare),
                memory.PressureShare,
                $"Memory was nearly full or being read back from disk for {Percent(memory.PressureShare)} of the session.",
                "Close browsers, WSL or Docker and other heavy apps before playing, or use Free RAM."));
        }

        foreach (var process in background.Where(p => p.AverageCpuPercent >= BackgroundCpuPercent))
        {
            findings.Add(new LagFinding(
                "background",
                process.AverageCpuPercent >= 15 ? "high" : "medium",
                process.AverageCpuPercent / 100,
                $"{process.Name} used {process.AverageCpuPercent.ToString("0", CultureInfo.InvariantCulture)}% of the CPU in the background.",
                $"Close {process.Name} while playing, or stop it from the Apps list."));
        }

        return findings.OrderByDescending(f => SeverityRank(f.Severity)).ThenByDescending(f => f.Share).ToArray();
    }

    public static string Severity(double share) => share switch
    {
        >= 0.30 => "high",
        >= 0.10 => "medium",
        _ => "low",
    };

    private static int SeverityRank(string severity) => severity switch
    {
        "high" => 2,
        "medium" => 1,
        _ => 0,
    };

    public static string Percent(double share) =>
        (share * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static double? Average(double[] values) => values.Length == 0 ? null : Math.Round(values.Average(), 1);
}
