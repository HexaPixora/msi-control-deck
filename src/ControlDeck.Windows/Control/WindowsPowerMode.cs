using System.Runtime.InteropServices;
using ControlDeck.Core.Firmware;

namespace ControlDeck.Windows.Control;

/// <summary>
/// Sets the Windows power mode (Settings &gt; Power: Best performance, Balanced,
/// Best power efficiency) for both mains and battery. MSI Center pairs each of
/// its scenarios with one of these, using the same two Windows functions.
/// This is an ordinary Windows setting, not a firmware call.
/// </summary>
public static class WindowsPowerMode
{
    private static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");
    private static readonly Guid Balanced = Guid.Empty;
    private static readonly Guid BestEfficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");

    /// <summary>Returns null on success, otherwise a short reason.</summary>
    public static string? Apply(PerformanceMode mode)
    {
        Guid guid;
        switch (mode)
        {
            case PerformanceMode.Highest: guid = BestPerformance; break;
            case PerformanceMode.Middle: guid = Balanced; break;
            case PerformanceMode.LowPower: guid = BestEfficiency; break;
            default: return "no Windows power mode is paired with that mode";
        }

        try
        {
            var ac = PowerSetUserConfiguredACPowerMode(ref guid);
            var dc = PowerSetUserConfiguredDCPowerMode(ref guid);
            return ac == 0 && dc == 0 ? null : $"Windows returned error {(ac != 0 ? ac : dc)}";
        }
        catch (EntryPointNotFoundException)
        {
            return "this Windows version does not expose the power mode setting";
        }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetUserConfiguredACPowerMode(ref Guid mode);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid mode);
}
