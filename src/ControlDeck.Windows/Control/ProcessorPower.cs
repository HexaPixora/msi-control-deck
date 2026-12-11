using System.Runtime.InteropServices;
using ControlDeck.Core.Power;

namespace ControlDeck.Windows.Control;

/// <summary>
/// Reads and sets "Maximum processor state" (PROCTHROTTLEMAX) in the active
/// Windows power plan, for mains and battery. It is the same setting as
/// powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX.
/// No firmware is involved.
/// </summary>
public static class ProcessorPower
{
    private static readonly Guid ProcessorSubgroup = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid MaxProcessorState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");

    public static (int? Ac, int? Dc, string? Error) Read()
    {
        var scheme = ActiveScheme(out var error);
        if (scheme is not { } guid)
        {
            return (null, null, error);
        }

        var subgroup = ProcessorSubgroup;
        var setting = MaxProcessorState;
        var ac = PowerReadACValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref setting, out var acValue);
        var dc = PowerReadDCValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref setting, out var dcValue);
        return (ac == 0 ? (int)acValue : null,
                dc == 0 ? (int)dcValue : null,
                ac == 0 && dc == 0 ? null : $"Windows returned error {(ac != 0 ? ac : dc)}");
    }

    /// <summary>Returns null on success, otherwise a short reason.</summary>
    public static string? SetMaxState(int percent)
    {
        if (!ProcessorLimit.Percents.Contains(percent))
        {
            return $"{percent}% is not offered";
        }

        var scheme = ActiveScheme(out var error);
        if (scheme is not { } guid)
        {
            return error;
        }

        var subgroup = ProcessorSubgroup;
        var setting = MaxProcessorState;
        var ac = PowerWriteACValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref setting, (uint)percent);
        var dc = PowerWriteDCValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref setting, (uint)percent);
        if (ac != 0 || dc != 0)
        {
            return $"Windows returned error {(ac != 0 ? ac : dc)}";
        }

        // Writing the plan does not change the running system until the plan is applied again.
        var apply = PowerSetActiveScheme(IntPtr.Zero, ref guid);
        return apply == 0 ? null : $"the setting was saved but Windows returned error {apply} when applying it";
    }

    private static Guid? ActiveScheme(out string? error)
    {
        var result = PowerGetActiveScheme(IntPtr.Zero, out var pointer);
        if (result != 0 || pointer == IntPtr.Zero)
        {
            error = $"the active power plan could not be read (error {result})";
            return null;
        }

        try
        {
            error = null;
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, out uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, out uint dcValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint dcValueIndex);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
