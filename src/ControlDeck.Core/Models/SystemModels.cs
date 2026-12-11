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
    string? Description);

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
    bool Elevated);
