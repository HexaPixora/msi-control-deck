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

            if (!Privileges.TryEnable("SeProfileSingleProcessPrivilege"))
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

    [DllImport("ntdll.dll")]
    private static extern uint NtSetSystemInformation(int infoClass, ref int info, int length);
}
