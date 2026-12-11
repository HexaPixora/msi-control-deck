using System.Runtime.InteropServices;
using ControlDeck.Core.Power;

namespace ControlDeck.Windows.Control;

/// <summary>
/// Reads and sets the processor settings of the active Windows power plan, for
/// mains and battery: "Maximum processor state" (PROCTHROTTLEMAX, PROCTHROTTLEMAX1)
/// and "Maximum processor frequency" (PROCFREQMAX, PROCFREQMAX1), the same
/// settings powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR changes. The
/// frequency settings are hidden in powercfg /q but read and write normally.
/// No firmware is involved.
/// </summary>
public static class ProcessorPower
{
    private static readonly Guid ProcessorSubgroup = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid MaxProcessorState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid MaxProcessorState1 = new("bc5038f7-23e0-4960-96da-33abaf5935ed");
    private static readonly Guid MaxProcessorFrequency = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    private static readonly Guid MaxProcessorFrequency1 = new("75b0ae3f-bce0-45a7-8c89-c9611c25e101");

    public static (ProcessorPlan? Plan, string? Error) Read()
    {
        var scheme = ActiveScheme(out var error);
        if (scheme is not { } guid)
        {
            return (null, error);
        }

        uint failure = 0;
        PlanValue ReadValue(Guid setting)
        {
            var subgroup = ProcessorSubgroup;
            var ac = PowerReadACValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref setting, out var acValue);
            var dc = PowerReadDCValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref setting, out var dcValue);
            if (failure == 0)
            {
                failure = ac != 0 ? ac : dc;
            }

            return new PlanValue((int)Math.Min(acValue, int.MaxValue), (int)Math.Min(dcValue, int.MaxValue));
        }

        var plan = new ProcessorPlan(
            ReadValue(MaxProcessorState),
            ReadValue(MaxProcessorState1),
            ReadValue(MaxProcessorFrequency),
            ReadValue(MaxProcessorFrequency1));
        return failure == 0 ? (plan, null) : (null, $"Windows returned error {failure}");
    }

    /// <summary>Sets one of <see cref="ProcessorLimit.Percents"/>. Returns null on success, otherwise a short reason.</summary>
    public static string? SetMaxState(int percent) =>
        ProcessorLimit.Percents.Contains(percent)
            ? Write(ProcessorPlan.ForPercent(percent))
            : $"{percent}% is not offered";

    /// <summary>Sets one of <see cref="ProcessorLimit.ClocksMhz"/>. Returns null on success, otherwise a short reason.</summary>
    public static string? SetClock(int mhz) =>
        ProcessorLimit.ClocksMhz.Contains(mhz)
            ? Write(ProcessorPlan.ForClock(mhz))
            : $"{mhz} MHz is not offered";

    private static string? Write(ProcessorPlan plan)
    {
        var scheme = ActiveScheme(out var error);
        if (scheme is not { } guid)
        {
            return error;
        }

        (Guid Setting, PlanValue Value)[] writes =
        [
            (MaxProcessorState, plan.MaxState),
            (MaxProcessorState1, plan.MaxState1),
            (MaxProcessorFrequency, plan.MaxFrequency),
            (MaxProcessorFrequency1, plan.MaxFrequency1),
        ];
        foreach (var (setting, value) in writes)
        {
            var subgroup = ProcessorSubgroup;
            var settingGuid = setting;
            var ac = PowerWriteACValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref settingGuid, (uint)value.Ac);
            var dc = PowerWriteDCValueIndex(IntPtr.Zero, ref guid, ref subgroup, ref settingGuid, (uint)value.Dc);
            if (ac != 0 || dc != 0)
            {
                return $"Windows returned error {(ac != 0 ? ac : dc)}";
            }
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
