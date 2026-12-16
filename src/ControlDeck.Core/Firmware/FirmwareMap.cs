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

    // Keyboard registers, from MSI's own code (OmApSvcBroker WMIEvent.SetWMIValue
    // and its FnLock handler, read 2026-12-11) and matching msi-ec.
    // 0xD9: bit 0 = "MSI software installed" (MSI sets it at every start and
    // resume; Control Deck only reads it), bit 1 = Fn lock off when set.
    // 0x2C bit 1 = mic mute light, 0x2D bit 1 = speaker mute light; MSI keeps
    // both in step with the Windows mute state. Only bit 1 is ever changed.
    public const byte KeyFlagsAddress = 0xD9;
    public const byte SoftwarePresentBit = 0x01;
    public const byte FnLockOffBit = 0x02;
    public const byte MicLightAddress = 0x2C;
    public const byte SpeakerLightAddress = 0x2D;
    public const byte MuteLightBit = 0x02;

    // Keyboard light level, see KeyboardLight. (Bit 3 of 0x2C, which MSI's code
    // calls its backlight timer, was never set in MSI's log on this laptop.)
    public const byte KeyboardLightAddress = 0xD3;
    public const byte KeyboardLightBase = 0x80;

    // Charge limit at 0xD7, from MSI's own battery tool (MSIBatteryCalibration.exe,
    // WriteECBatteryMode_WMIACPI_2, read 2026-12-11): bit 7 is a flag MSI keeps
    // as it is, the low seven bits are the ceiling in percent. MSI writes only
    // 100 (Best for Mobility), 80 (Balanced) and 60 (Best for Battery).
    // This unit reads E4: flag set, 100%.
    public const byte ChargeLimitFlag = 0x80;
    public static readonly IReadOnlyList<int> ChargeLimitPercents = [100, 80, 60];

    public const byte ShiftHighest = 0xC4;   // observed (MSI Center: Extreme)

    // The lowest mode. MSI's code writes it for Super Battery only (scenario 4,
    // shift type "ECO"), and the controller sets 0xEB by itself to match. This
    // laptop's log of 2026-12-11 lists it as "Silent", the name it had in
    // Control Deck up to 0.9.
    public const byte ShiftLowPower = 0xC2;  // observed

    // MSI Center's Balanced scenario. Never observed on this unit because MSI
    // Center stopped applying modes to the firmware (watch log 2026-12-11), but
    // it is the value MSI's own code computes for Balanced (shift type "Green",
    // 0xC0 + 1) and the middle mode msi-ec lists for this board.
    public const byte ShiftMiddle = 0xC1;

    public const byte FanAuto = 0x0D;        // observed
    public const byte FanSilent = 0x1D;      // documented only, never written

    // Custom fan curve, from MSI's own code (UserScenario.Adv_Fan and Auto_Fan,
    // read 2026-12-12): Set_Fan with sub-feature 1 carries the CPU fan speeds,
    // then bit 7 of 0xD4 makes the controller follow them. The GPU table
    // (sub-feature 2) and the temperatures (Set_Temperature) are never written.
    public const byte CpuFanTable = 0x01;
    public const byte FanCurveBit = 0x80;
    public const byte FanFollowsCurve = FanAuto | FanCurveBit; // 8D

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

/// <summary>The two mute lights on the keyboard: F5 (microphone) and F1 (speaker).</summary>
public enum MuteLight
{
    Mic,
    Speaker,
}

/// <summary>Keyboard registers as read. Reads only; see <see cref="FirmwareMap.KeyFlagsAddress"/>.</summary>
public sealed record KeyRegisters(byte KeyFlags, byte MicLightRaw, byte SpeakerLightRaw)
{
    /// <summary>MSI's broker reads Fn lock as off when bit 1 is set.</summary>
    public bool FnLock => (KeyFlags & FirmwareMap.FnLockOffBit) == 0;

    public bool SoftwarePresent => (KeyFlags & FirmwareMap.SoftwarePresentBit) != 0;

    public bool MicLight => (MicLightRaw & FirmwareMap.MuteLightBit) != 0;

    public bool SpeakerLight => (SpeakerLightRaw & FirmwareMap.MuteLightBit) != 0;

    public byte Raw(MuteLight light) => light == MuteLight.Mic ? MicLightRaw : SpeakerLightRaw;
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
