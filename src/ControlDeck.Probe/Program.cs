using ControlDeck.Core.Firmware;
using ControlDeck.Windows.Firmware;

// Read-only probe: prints the firmware state once. Run from an elevated prompt.
if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Windows only.");
    return 2;
}

// "agent <command>" asks the running agent over its pipe; no elevation needed.
if (args is ["agent", var command, .. var rest])
{
    var reply = await new ControlDeck.Core.Ipc.AgentClient().SendAsync(command, TimeSpan.FromSeconds(10), rest.FirstOrDefault());
    Console.WriteLine(reply.Ok ? reply.Data?.GetRawText() : $"error: {reply.Error}");
    return reply.Ok ? 0 : 1;
}

// "lag <seconds>" records with the lag sampler and prints the report. Reads only;
// the CPU temperature comes from the running agent's status.
if (args is ["lag", var secondsText] && int.TryParse(secondsText, out var seconds))
{
    var agent = new ControlDeck.Core.Ipc.AgentClient();
    using var cpuMeter = new ControlDeck.Windows.Inspection.CpuMeter();
    using var loadMeter = new ControlDeck.Windows.Inspection.LoadMeter();
    using var sampler = new ControlDeck.Windows.Inspection.LagSampler(cpuMeter, loadMeter, new ControlDeck.Windows.Inspection.SystemInspector());
    var samples = new List<ControlDeck.Core.Performance.LagSample>();
    var started = DateTimeOffset.Now;
    sampler.Begin();
    for (var i = 0; i < seconds; i++)
    {
        await Task.Delay(1000);
        double? cpuTemperature = null;
        int? fanRpm = null;
        var status = await agent.SendAsync("status", TimeSpan.FromSeconds(3));
        if (status.Ok && status.Data is { } data &&
            data.TryGetProperty("firmware", out var fw) && fw.TryGetProperty("state", out var st) &&
            st.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            cpuTemperature = st.GetProperty("cpuTemperatureC").GetInt32();
            fanRpm = st.GetProperty("fanRpm").GetInt32();
        }

        var (sample, _) = sampler.Sample(cpuTemperature, fanRpm);
        samples.Add(sample);
        Console.Error.WriteLine($"{i + 1,3}s CPU {sample.CpuTemperatureC} C {sample.CpuSpeedMhz} MHz limit {sample.CpuLimitPercent}% busy {sample.CpuBusyPercent}% | GPU {sample.GpuTemperatureC} C {sample.GpuPowerW} W {sample.GpuClockMhz} MHz {sample.GpuUtilizationPercent}% {sample.GpuReasons} | RAM {sample.MemoryUsedBytes / 1048576} MB faults {sample.HardFaultsPerSecond}/s | {string.Join(", ", sample.TopProcesses.Take(3).Select(p => $"{p.Name} {p.CpuPercent}%"))}");
    }

    sampler.End();
    if (sampler.GpuError is { } gpuError) Console.Error.WriteLine($"GPU: {gpuError}");
    var report = ControlDeck.Core.Performance.LagAnalyzer.Build(samples, null, started, DateTimeOffset.Now);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions(ControlDeck.Core.Ipc.AgentProtocol.Json) { WriteIndented = true }));
    return 0;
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
