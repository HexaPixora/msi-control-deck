namespace ControlDeck.Core.Models;

/// <summary>
/// Groups processes into apps and marks the ones that must never be stopped.
/// Pure logic so it can be tested without a live system.
/// </summary>
public static class AppGrouper
{
    /// <summary>Core Windows processes, protected even if their path cannot be read.</summary>
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Secure System", "Memory Compression",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "svchost", "fontdrvhost", "dwm", "explorer", "sihost", "ctfmon",
        "audiodg", "spoolsv", "MsMpEng", "NisSrv", "SecurityHealthService",
        "MpDefenderCoreService", "vmmem", "vmmemWSL",
    };

    public static IReadOnlyList<AppInfo> Group(
        IEnumerable<ProcessSample> processes,
        IEnumerable<ServiceInfo> services,
        string windowsDirectory,
        IEnumerable<string>? alsoProtectedPaths = null)
    {
        var servicesByPid = services
            .Where(s => s.ProcessId > 0)
            .GroupBy(s => s.ProcessId)
            .ToDictionary(g => g.Key, g => g.Select(s => s.Name).ToArray());

        var extraProtected = new HashSet<string>(alsoProtectedPaths ?? [], StringComparer.OrdinalIgnoreCase);
        var windowsPrefix = windowsDirectory.TrimEnd('\\') + "\\";

        return processes
            .GroupBy(p => p.ExePath ?? p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                var path = first.ExePath;
                // A process whose path cannot even be read is a system or
                // protected process; treat it as untouchable by default.
                var isProtected =
                    path is null ||
                    ProtectedNames.Contains(first.Name) ||
                    (path is not null && path.StartsWith(windowsPrefix, StringComparison.OrdinalIgnoreCase)) ||
                    (path is not null && extraProtected.Contains(path));

                return new AppInfo(
                    Key: group.Key,
                    Name: string.IsNullOrWhiteSpace(first.Description) ? first.Name : first.Description!,
                    Publisher: first.Company,
                    ExePath: path,
                    ProcessCount: group.Count(),
                    PrivateBytes: group.Sum(p => p.PrivateBytes),
                    WorkingSetBytes: group.Sum(p => p.WorkingSetBytes),
                    IsProtected: isProtected,
                    Pids: group.Select(p => p.Pid).Order().ToArray(),
                    Services: group
                        .SelectMany(p => servicesByPid.GetValueOrDefault(p.Pid, []))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToArray());
            })
            .OrderByDescending(a => a.PrivateBytes)
            .ToArray();
    }
}
