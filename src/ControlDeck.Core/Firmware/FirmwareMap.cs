namespace ControlDeck.Core.Firmware;

/// <summary>
/// Register map for MSI board MS-15K1, controller firmware 15K1IMS1.113.
/// Values marked "observed" were read on the target laptop on 2026-12-11 while
/// MSI Center was switched by hand. Values marked "documented" come from the
/// Linux msi-ec driver (CONF_G2_1) and have not been seen on this unit.
/// </summary>
public static class FirmwareMap
{
    public const string VerifiedControllerVersion = "15K1IMS1.113";
    public const int PackageSize = 32;

    public const byte ShiftModeAddress = 0xD2;
    public const byte FanModeAddress = 0xD4;
    public const byte CoolerBoostAddress = 0x98;
    public const byte SuperBatteryAddress = 0xEB;
    public const byte ChargeLimitAddress = 0xD7;

    // GPU switch, from MSI's own code. Read-only in Control Deck so far.
    public const byte GpuSwitchRequestAddress = 0xD1; // MSI sets bit 0 here to request a switch
    public const byte GpuSwitchWakeAddress = 0xBE;    // MSI writes 2 here so the laptop powers back on
    public const byte GpuSwitchIdle = 0x00;           // read on this unit
    public const byte GpuSwitchRequested = 0x01;      // MSI: clear bits 0-1 of the status byte, set bit 0
    public const byte GpuSwitchWakeOff = 0x00;        // read on this unit
    public const byte GpuSwitchWakeOn = 0x02;

    public const byte CoolerBoostBit = 0x80;

    // Charge limit at 0xD7, from MSI's own battery tool (MSIBatteryCalibration.exe,
    // WriteECBatteryMode_WMIACPI_2, read 2026-12-11): bit 7 is a flag MSI keeps
    // as it is, the low seven bits are the ceiling in percent. MSI writes only
    // 100 (Best for Mobility), 80 (Balanced) and 60 (Best for Battery).
    // This unit reads E4: flag set, 100%.
    public const byte ChargeLimitFlag = 0x80;
    public static readonly IReadOnlyList<int> ChargeLimitPercents = [100, 80, 60];

    public const byte ShiftHighest = 0xC4;   // observed (MSI Center: Extreme)
    public const byte ShiftLowPower = 0xC2;  // observed (MSI Center: Silent)

    // MSI Center's Balanced scenario. Never observed on this unit because MSI
    // Center stopped applying modes to the firmware (watch log 2026-12-11), but
    // it is the value MSI's own code computes for Balanced (shift type "Green",
    // 0xC0 + 1) and the middle mode msi-ec lists for this board.
    public const byte ShiftMiddle = 0xC1;

    public const byte FanAuto = 0x0D;        // observed
    public const byte FanSilent = 0x1D;      // documented only

    public const byte SuperBatteryOff = 0x00; // observed
    public const byte SuperBatteryOn = 0x0F;  // observed

    /// <summary>Tachometer constant from the Linux kernel documentation for MSI_ACPI.</summary>
    public const int TachometerDivisor = 480_000;
}

public enum PerformanceMode
{
    Unknown,
    LowPower,
    Middle,
    Highest,
}

public enum FanMode
{
    Unknown,
    Auto,
    Silent,
    Advanced,
}

/// <summary>
/// Firmware values involved in a GPU switch, as read. <see cref="SwitchArmed"/>
/// is the bit MSI's software checks before it shuts the laptop down.
/// </summary>
public sealed record GpuSwitchRegisters(string ApReplyHex, byte ApStatus, byte SwitchRegister, byte WakeRegister)
{
    public bool SwitchArmed => (ApStatus & 0x02) != 0;
}
