namespace ControlDeck.Core.Firmware;

public sealed record FirmwareState(
    int InterfaceMajor,
    int InterfaceMinor,
    string ControllerVersion,
    int CpuTemperatureC,
    int GpuTemperatureC,
    int FanRpm,
    byte ShiftModeRaw,
    byte FanModeRaw,
    byte CoolerBoostRaw,
    byte SuperBatteryRaw,
    byte ChargeLimitRaw)
{
    public PerformanceMode PerformanceMode => ShiftModeRaw switch
    {
        FirmwareMap.ShiftHighest => PerformanceMode.Highest,
        FirmwareMap.ShiftMiddle => PerformanceMode.Middle,
        FirmwareMap.ShiftLowPower => PerformanceMode.LowPower,
        _ => PerformanceMode.Unknown,
    };

    public FanMode FanMode => FanModeRaw switch
    {
        FirmwareMap.FanAuto => FanMode.Auto,
        FirmwareMap.FanSilent => FanMode.Silent,
        _ when (FanModeRaw & 0x80) != 0 => FanMode.Advanced,
        _ => FanMode.Unknown,
    };

    public bool CoolerBoost => (CoolerBoostRaw & FirmwareMap.CoolerBoostBit) != 0;

    public bool SuperBattery => (SuperBatteryRaw & 0x0F) != 0;

    /// <summary>Charge limit in percent, or null when the limit flag is not set.</summary>
    public int? ChargeLimitPercent =>
        (ChargeLimitRaw & 0x80) != 0 ? ChargeLimitRaw & 0x7F : null;

    public bool IsVerifiedController =>
        ControllerVersion == FirmwareMap.VerifiedControllerVersion;
}
