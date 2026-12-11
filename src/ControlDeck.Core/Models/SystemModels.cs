using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Models;

/// <summary>One running process as sampled from the operating system.</summary>
public sealed record ProcessSample(
    int Pid,
    string Name,
    string? ExePath,
    string? Description,
    string? Company,
    long PrivateBytes,
    long WorkingSetBytes);

public sealed record ServiceInfo(
    string Name,
    string DisplayName,
    string StartMode,
    int ProcessId,
    string? ExePath,
    string? Description,
    bool IsProtected = false);

/// <summary>Outcome of a simple on/off action.</summary>
public sealed record ActionResult(bool Applied, string Message);

/// <summary>Outcome of a Free RAM request, with memory sampled before and after.</summary>
public sealed record FreeMemoryResult(
    bool Freed,
    string Message,
    long FreedBytes,
    MemoryOverview Before,
    MemoryOverview After,
    IReadOnlyList<string> Failures);

/// <summary>What happened when an app or service was asked to stop.</summary>
public sealed record StopResult(
    bool Stopped,
    string Message,
    int ProcessesEnded,
    IReadOnlyList<string> ServicesStopped,
    IReadOnlyList<string> Failures)
{
    public static StopResult Refused(string reason) => new(false, reason, 0, [], [reason]);
}

/// <summary>Processes that share an executable, shown as one row.</summary>
public sealed record AppInfo(
    string Key,
    string Name,
    string? Publisher,
    string? ExePath,
    int ProcessCount,
    long PrivateBytes,
    long WorkingSetBytes,
    bool IsProtected,
    IReadOnlyList<int> Pids,
    IReadOnlyList<string> Services);

public sealed record MemoryOverview(
    long TotalBytes,
    long AvailableBytes,
    long CommitUsedBytes,
    long CommitLimitBytes,
    long SystemCacheBytes)
{
    public long UsedBytes => TotalBytes - AvailableBytes;
}

public sealed record FirmwareStatus(
    bool Available,
    string? Error,
    FirmwareState? State,
    DateTimeOffset? ReadAt);

public sealed record StatusReport(
    FirmwareStatus Firmware,
    MemoryOverview Memory,
    int ProcessCount,
    string AgentVersion,
    bool Elevated,
    ControlDeck.Core.Firmware.AutoBoostStatus? AutoBoost = null,
    ControlDeck.Core.Power.CpuStatus? Cpu = null,
    ControlDeck.Core.Power.BatteryReport? Battery = null);
