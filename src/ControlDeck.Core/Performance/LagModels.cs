namespace ControlDeck.Core.Performance;

/// <summary>A process name and how much of the whole CPU it used over the last second.</summary>
public sealed record ProcessCpu(string Name, double CpuPercent);

/// <summary>
/// One second of a lag recording. Every reading is optional: a sensor that
/// could not be read leaves a gap rather than a made-up value.
/// </summary>
public sealed record LagSample(
    DateTimeOffset At,
    double? CpuTemperatureC,
    int? CpuSpeedMhz,
    double? CpuLimitPercent,
    double? CpuBusyPercent,
    double? GpuTemperatureC,
    double? GpuPowerW,
    int? GpuClockMhz,
    int? GpuUtilizationPercent,
    GpuClockReasons? GpuReasons,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    double? HardFaultsPerSecond,
    IReadOnlyList<ProcessCpu> TopProcesses,
    int? FanRpm = null);

public sealed record CpuSummary(
    // Share of the session (0 to 1) with the CPU hot or held back.
    double ThrottledShare,
    double HotShare,
    double LimitedShare,
    double? AverageTemperatureC,
    double? MaxTemperatureC,
    int? AverageSpeedMhz,
    double? LowestLimitPercent,
    bool Available);

public sealed record GpuSummary(
    double CappedShare,
    double PowerCapShare,
    double ThermalShare,
    double? AverageTemperatureC,
    double? MaxTemperatureC,
    double? AveragePowerW,
    int? AverageClockMhz,
    int? AverageUtilizationPercent,
    bool Available);

public sealed record MemorySummary(
    // Share of the session (0 to 1) with memory nearly full.
    double PressureShare,
    double AverageUsedShare,
    double PeakUsedShare,
    double? AverageHardFaultsPerSecond,
    double? PeakHardFaultsPerSecond,
    long TotalBytes,
    // Share with heavy reading from the drive while memory was not full. Zero in reports from before 1.1.2.
    double HeavyReadShare = 0);

public sealed record FanSummary(
    int? MaxRpm,
    // Of the seconds with the CPU or graphics card too hot, the share with the fan already at full speed.
    double? FullShareWhileHot);

/// <summary>One minute of the session, counted from the start (minute 0 is the first).</summary>
public sealed record WorstMinute(
    int Minute,
    DateTimeOffset StartsAt,
    double ProblemShare,
    string MainCause,
    double? CpuTemperatureC,
    double? GpuTemperatureC);

public sealed record ProcessUse(string Name, double AverageCpuPercent);

/// <summary>A cause of slowdown with a plain-language fix.</summary>
public sealed record LagFinding(string Cause, string Severity, double Share, string Message, string Tip);

public sealed record LagReport(
    string? Game,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double TotalSeconds,
    int SampleCount,
    // The session ran past the sample cap; the shares cover only the most recent part.
    bool Trimmed,
    CpuSummary Cpu,
    GpuSummary Gpu,
    MemorySummary Memory,
    IReadOnlyList<WorstMinute> WorstMinutes,
    IReadOnlyList<ProcessUse> TopBackground,
    IReadOnlyList<LagFinding> Findings,
    // Null in reports from before 1.1.2.
    FanSummary? Fan = null);

/// <summary>What the agent's recorder is doing, for the panel.</summary>
public sealed record LagStatus(
    bool Recording,
    // "manual" or "auto" while recording, otherwise null.
    string? Mode,
    string? Game,
    DateTimeOffset? StartedAt,
    int SampleCount,
    IReadOnlyList<string> Games,
    // The report so far while recording.
    LagReport? Current,
    LagReport? LastReport,
    string? GpuError,
    // Each time a listed game is played goes into the history.
    bool SavesSessions = true);
