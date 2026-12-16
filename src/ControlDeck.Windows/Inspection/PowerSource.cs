using System.Runtime.InteropServices;

namespace ControlDeck.Windows.Inspection;

/// <summary>Whether the charger is connected, as Windows tells it.</summary>
public static class PowerSource
{
    public static bool? IsPluggedIn() =>
        GetSystemPowerStatus(out var status) && status.AcLine is 0 or 1 ? status.AcLine == 1 : null;

    /// <summary>SYSTEM_POWER_STATUS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryPercent, SystemStatus;
        public int BatterySeconds, FullSeconds;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
