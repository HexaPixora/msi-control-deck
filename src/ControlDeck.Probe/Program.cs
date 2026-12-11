using ControlDeck.Core.Firmware;
using ControlDeck.Windows.Firmware;

// Read-only probe: prints the firmware state once. Run from an elevated prompt.
if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Windows only.");
    return 2;
}

try
{
    using var transport = new WmiFirmwareTransport();
    var state = new FirmwareReader(transport).ReadState();

    Console.WriteLine($"Interface version   {state.InterfaceMajor}.{state.InterfaceMinor}");
    Console.WriteLine($"Controller          {state.ControllerVersion} (verified: {state.IsVerifiedController})");
    Console.WriteLine($"CPU / GPU           {state.CpuTemperatureC} C / {state.GpuTemperatureC} C");
    Console.WriteLine($"Fan                 {state.FanRpm} RPM");
    Console.WriteLine($"Performance mode    {state.PerformanceMode} (0x{state.ShiftModeRaw:X2})");
    Console.WriteLine($"Fan mode            {state.FanMode} (0x{state.FanModeRaw:X2})");
    Console.WriteLine($"Cooler Boost        {(state.CoolerBoost ? "on" : "off")} (0x{state.CoolerBoostRaw:X2})");
    Console.WriteLine($"Super Battery       {(state.SuperBattery ? "on" : "off")} (0x{state.SuperBatteryRaw:X2})");
    Console.WriteLine($"Charge limit        {state.ChargeLimitPercent?.ToString() ?? "none"} (0x{state.ChargeLimitRaw:X2})");
    return 0;
}
catch (FirmwareException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
