using System.Runtime.InteropServices;
using ControlDeck.Core.Models;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Windows.Control;

/// <summary>
/// Frees memory the way RAMMap's "Empty" menu does: trims every process's
/// working set, then drops the standby list. Nothing is closed and no data is
/// lost; trimmed pages are read back from disk when a program next needs them,
/// so apps may feel slower for a moment afterwards. Needs Administrator rights.
/// </summary>
public sealed class MemoryCleaner(SystemInspector inspector)
{
    private const int SystemMemoryListInformation = 80;
    private const int MemoryEmptyWorkingSets = 2;
    private const int MemoryPurgeStandbyList = 4;
    private const uint StatusPrivilegeNotHeld = 0xC0000061;

    private readonly Lock _gate = new();

    public FreeMemoryResult Free()
    {
        lock (_gate)
        {
            var before = inspector.SampleMemory();
            var failures = new List<string>();

            if (!TryEnablePrivilege("SeProfileSingleProcessPrivilege"))
            {
                failures.Add("The agent needs Administrator rights to free memory.");
            }
            else
            {
                Run(MemoryEmptyWorkingSets, "Trimming process memory", failures);
                Run(MemoryPurgeStandbyList, "Clearing the standby list", failures);
            }

            var after = inspector.SampleMemory();
            var freed = Math.Max(0, after.AvailableBytes - before.AvailableBytes);
            var ok = failures.Count == 0;
            var message = ok
                ? $"Freed {freed / (1024.0 * 1024 * 1024):0.0} GB."
                : failures[0];
            return new FreeMemoryResult(ok, message, freed, before, after, failures);
        }
    }

    private static void Run(int command, string step, List<string> failures)
    {
        var status = NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int));
        if (status == StatusPrivilegeNotHeld)
        {
            failures.Add($"{step} failed: the agent needs Administrator rights.");
        }
        else if (status != 0)
        {
            failures.Add($"{step} failed (status 0x{status:X8}).");
        }
    }

    private static bool TryEnablePrivilege(string name)
    {
        const uint TokenAdjustPrivileges = 0x20, TokenQuery = 0x8, SePrivilegeEnabled = 0x2;
        const int ErrorNotAllAssigned = 1300;

        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid))
            {
                return false;
            }

            var privileges = new TokenPrivileges { Count = 1, Luid = luid, Attributes = SePrivilegeEnabled };
            return AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero)
                   && Marshal.GetLastWin32Error() != ErrorNotAllAssigned;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivileges
    {
        public uint Count;
        public long Luid;
        public uint Attributes;
    }

    [DllImport("ntdll.dll")]
    private static extern uint NtSetSystemInformation(int infoClass, ref int info, int length);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr token, bool disableAll, ref TokenPrivileges state, int length, IntPtr previous, IntPtr returnLength);
}
