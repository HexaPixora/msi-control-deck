using System.IO.Pipes;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Power;
using ControlDeck.Windows.Control;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// Answers the tray app over a local named pipe. Read commands are open to
/// the signed-in user; commands that change the system are accepted only from
/// the tray app, and the stop rules are applied here regardless of the caller.
/// </summary>
public sealed class PipeServer(
    FirmwareMonitor firmware,
    SystemInspector inspector,
    ProcessStopper stopper,
    MemoryCleaner memoryCleaner,
    AutoBoostStore autoBoost,
    CpuMeter cpuMeter,
    BatteryMeter batteryMeter,
    LagRecorder lagRecorder,
    ControlDeck.Core.Firmware.KeptChoices kept,
    HistoryRecorder history,
    FrameReader frames,
    ControlDeck.Core.Performance.GameSessionStore sessions,
    DeviceInfo deviceInfo,
    ILogger<PipeServer> logger)
    : BackgroundService
{
    private const int MaxClients = 8;
    private static readonly string Version =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    private static readonly string WindowsDirectory =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>This agent and its tray app can never be stopped through the agent.</summary>
    private static readonly string[] OwnPaths =
        [Environment.ProcessPath ?? "", .. CallerCheck.TrustedTrayAppPaths(AppContext.BaseDirectory)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Listening on pipe {Pipe}.", AgentProtocol.PipeName);
        var listeners = Enumerable.Range(0, MaxClients).Select(_ => ListenAsync(stoppingToken));
        await Task.WhenAll(listeners);
    }

    private async Task ListenAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = CreatePipe();
                await pipe.WaitForConnectionAsync(stoppingToken);
                await ServeAsync(pipe, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException ex)
            {
                logger.LogDebug("Client disconnected: {Message}", ex.Message);
            }
        }
    }

    private static NamedPipeServerStream CreatePipe()
    {
        // Local, signed-in users may connect; nothing remote.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            WindowsIdentity.GetCurrent().User!,
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));

        return NamedPipeServerStreamAcl.Create(
            AgentProtocol.PipeName,
            PipeDirection.InOut,
            MaxClients,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            security);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        var utf8 = new UTF8Encoding(false);
        using var reader = new StreamReader(pipe, utf8, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true };

        while (await reader.ReadLineAsync(stoppingToken) is { } line)
        {
            var response = Handle(line, pipe);
            await writer.WriteLineAsync(JsonSerializer.Serialize(response, AgentProtocol.Json).AsMemory(), stoppingToken);
        }
    }

    private AgentResponse Handle(string line, NamedPipeServerStream pipe)
    {
        AgentRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<AgentRequest>(line, AgentProtocol.Json);
        }
        catch (JsonException)
        {
            return AgentResponse.Failure("", "malformed request");
        }

        if (request is null || !AgentProtocol.IsKnown(request.Command))
        {
            return AgentResponse.Failure(request?.Id ?? "", "unknown command");
        }

        if (AgentProtocol.ChangeCommands.Contains(request.Command))
        {
            var caller = CallerCheck.GetClientPath(pipe);
            if (!CallerCheck.IsTrayApp(caller))
            {
                logger.LogWarning("Refused {Command} from {Caller}.", request.Command, caller ?? "unknown program");
                return AgentResponse.Failure(request.Id, "only the Control Deck tray app may send this command");
            }
        }

        try
        {
            return request.Command switch
            {
                AgentProtocol.Status => AgentResponse.Success(request.Id, BuildStatus()),
                AgentProtocol.Apps => AgentResponse.Success(request.Id, BuildApps()),
                AgentProtocol.Services => AgentResponse.Success(request.Id, BuildServices()),
                AgentProtocol.GpuSwitch => AgentResponse.Success(request.Id, ControlDeck.Windows.Firmware.GpuSwitchReader.Read()),
                AgentProtocol.GpuSwitchFirmware => AgentResponse.Success(request.Id, ReadGpuSwitchFirmware()),
                AgentProtocol.StopApp =>AgentResponse.Success(request.Id, StopApp(request.Arg)),
                AgentProtocol.StopService => AgentResponse.Success(request.Id, StopService(request.Arg)),
                AgentProtocol.FreeMemory => AgentResponse.Success(request.Id, FreeMemory()),
                AgentProtocol.CoolerBoost => request.Arg is "on" or "off"
                    ? AgentResponse.Success(request.Id, SetCoolerBoost(request.Arg == "on"))
                    : AgentResponse.Failure(request.Id, "argument must be on or off"),
                AgentProtocol.PerformanceMode => (request.Arg ?? "").Split(';') switch
                {
                    ["highest", .. var o] when IsModeOption(o) => AgentResponse.Success(request.Id, SetMode(ControlDeck.Core.Firmware.PerformanceMode.Highest, o.Length == 0)),
                    ["balanced", .. var o] when IsModeOption(o) => AgentResponse.Success(request.Id, SetMode(ControlDeck.Core.Firmware.PerformanceMode.Middle, o.Length == 0)),
                    ["low-power", .. var o] when IsModeOption(o) => AgentResponse.Success(request.Id, SetMode(ControlDeck.Core.Firmware.PerformanceMode.LowPower, o.Length == 0)),
                    _ => AgentResponse.Failure(request.Id, "argument must be highest, balanced or low-power"),
                },
                AgentProtocol.GpuSwitchSet => request.Arg switch
                {
                    "hybrid" => AgentResponse.Success(request.Id, firmware.SwitchGpu(ControlDeck.Core.Firmware.GpuMode.Hybrid, new ControlDeck.Windows.Firmware.GpuSwitchVariable())),
                    "integrated" => AgentResponse.Success(request.Id, firmware.SwitchGpu(ControlDeck.Core.Firmware.GpuMode.Integrated, new ControlDeck.Windows.Firmware.GpuSwitchVariable())),
                    _ => AgentResponse.Failure(request.Id, "argument must be hybrid or integrated"),
                },
                AgentProtocol.AutoBoostSet => AgentResponse.Success(request.Id, SetAutoBoost(request.Arg)),
                AgentProtocol.ChargeLimit => request.Arg is "100" or "80" or "60"
                    ? AgentResponse.Success(request.Id, SetChargeLimit(int.Parse(request.Arg, System.Globalization.CultureInfo.InvariantCulture)))
                    : AgentResponse.Failure(request.Id, "argument must be 100, 80 or 60"),
                AgentProtocol.FanCurve => AgentResponse.Success(request.Id, firmware.ReadFanCurve()),
                AgentProtocol.FanCurveSet => request.Arg == "off"
                    ? AgentResponse.Success(request.Id, SetFanCurve(null))
                    : ControlDeck.Core.Firmware.FanCurve.Parse(request.Arg) is { } speeds
                        ? AgentResponse.Success(request.Id, SetFanCurve(speeds))
                        : AgentResponse.Failure(request.Id, "argument must be off, or six fan speeds from factory to 100 that never fall"),
                AgentProtocol.KeepMode => AgentResponse.Success(request.Id, firmware.KeepMode()),
                AgentProtocol.FnKeys => AgentResponse.Success(request.Id, ReadKeyRegisters()),
                AgentProtocol.MuteLight => request.Arg switch
                {
                    "mic-on" => AgentResponse.Success(request.Id, firmware.SetMuteLight(ControlDeck.Core.Firmware.MuteLight.Mic, true)),
                    "mic-off" => AgentResponse.Success(request.Id, firmware.SetMuteLight(ControlDeck.Core.Firmware.MuteLight.Mic, false)),
                    "speaker-on" => AgentResponse.Success(request.Id, firmware.SetMuteLight(ControlDeck.Core.Firmware.MuteLight.Speaker, true)),
                    "speaker-off" => AgentResponse.Success(request.Id, firmware.SetMuteLight(ControlDeck.Core.Firmware.MuteLight.Speaker, false)),
                    _ => AgentResponse.Failure(request.Id, "argument must be mic-on, mic-off, speaker-on or speaker-off"),
                },
                AgentProtocol.KeyboardLight => AgentResponse.Success(request.Id, firmware.ReadKeyboardLight()),
                AgentProtocol.KeyboardLightSet => request.Arg is "0" or "1" or "2" or "3"
                    ? AgentResponse.Success(request.Id, firmware.SetKeyboardLight(request.Arg[0] - '0'))
                    : AgentResponse.Failure(request.Id, "argument must be 0, 1, 2 or 3"),
                AgentProtocol.CpuLimit => ProcessorLimit.Parse(request.Arg) is { } cap
                    ? AgentResponse.Success(request.Id, SetCpuLimit(cap))
                    : AgentResponse.Failure(request.Id, "argument must be 100, 99, 80 or 60"),
                AgentProtocol.CpuClock => ProcessorLimit.ParseClock(request.Arg) is { } mhz
                    ? AgentResponse.Success(request.Id, SetCpuClock(mhz))
                    : AgentResponse.Failure(request.Id, "argument must be 4200, 3800, 3400 or 0"),
                AgentProtocol.History => AgentResponse.Success(request.Id, request.Arg == "latest" ? history.Latest() : history.Graphs(readGpu: request.Arg != "no-gpu")),
                AgentProtocol.Overlay => int.TryParse(request.Arg, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var game) && game > 4
                    ? AgentResponse.Success(request.Id, ReadOverlay(game))
                    : AgentResponse.Failure(request.Id, "argument must be a process id"),
                AgentProtocol.LagStatus => AgentResponse.Success(request.Id, lagRecorder.Status()),
                AgentProtocol.GameSessions => AgentResponse.Success(request.Id, sessions.Report()),
                AgentProtocol.GameSession => sessions.Find(request.Arg) is { } session
                    ? AgentResponse.Success(request.Id, session)
                    : AgentResponse.Failure(request.Id, "that session is no longer saved"),
                AgentProtocol.GameSessionDelete => request.Arg is { Length: > 0 } which
                    ? Saved(sessions.Delete(which == "all" ? null : which))
                    : AgentResponse.Failure(request.Id, "argument must be a session or all"),
                AgentProtocol.GameHistorySet => request.Arg is "on" or "off"
                    ? Saved(sessions.SetSaving(request.Arg == "on"))
                    : AgentResponse.Failure(request.Id, "argument must be on or off"),
                AgentProtocol.DeviceInfo => AgentResponse.Success(request.Id, deviceInfo.Read(Version)),
                AgentProtocol.CoolingCheck => AgentResponse.Success(request.Id, lagRecorder.CheckCooling()),
                AgentProtocol.LagStart => AgentResponse.Success(request.Id, lagRecorder.Start()),
                AgentProtocol.LagStop => AgentResponse.Success(request.Id, lagRecorder.Stop()),
                AgentProtocol.LagGamesSet => lagRecorder.SetGames(request.Arg) is { } problem
                    ? AgentResponse.Failure(request.Id, problem)
                    : AgentResponse.Success(request.Id, lagRecorder.Status()),
                AgentProtocol.Autostart => request.Arg is "on" or "off"
                    ? AgentResponse.Success(request.Id, SetAutostart(request.Arg == "on"))
                    : AgentResponse.Failure(request.Id, "argument must be on or off"),
                _ => AgentResponse.Failure(request.Id, "unknown command"),
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command {Command} failed.", request.Command);
            return AgentResponse.Failure(request.Id, ex.Message);
        }

        // The history as it is after a change to it.
        AgentResponse Saved(string? problem) => problem is null
            ? AgentResponse.Success(request.Id, sessions.Report())
            : AgentResponse.Failure(request.Id, problem);
    }

    private ControlDeck.Core.Panel.OverlayReport ReadOverlay(int game)
    {
        var (fps, error) = frames.Read(game);
        return new ControlDeck.Core.Panel.OverlayReport(fps, error, history.Latest().Samples is [var newest] ? newest : null);
    }

    private StatusReport BuildStatus() => new(
        firmware.Latest,
        inspector.SampleMemory(),
        System.Diagnostics.Process.GetProcesses().Length,
        Version,
        SystemInspector.IsElevated(),
        firmware.AutoBoost,
        ReadCpu(),
        ReadBattery());

    private BatteryReport ReadBattery()
    {
        var (readings, error) = batteryMeter.Sample();
        return error is not null
            ? BatteryReport.Missing(error)
            : BatteryHealth.FromReadings(readings, firmware.Latest.State?.ChargeLimitPercent);
    }

    private CpuStatus ReadCpu()
    {
        var (plan, planError) = ProcessorPower.Read();
        var (speed, limit, meterError) = cpuMeter.Sample();
        return new CpuStatus(
            plan?.MaxState1.Ac,
            plan?.MaxState1.Dc,
            speed,
            cpuMeter.BaseMhz,
            limit,
            planError ?? meterError,
            plan?.Choice,
            plan?.MaxFrequency1.Ac,
            plan?.MaxFrequency1.Dc);
    }

    private ActionResult SetCpuLimit(int percent) => SetCpuPlan(
        ProcessorPower.SetMaxState(percent),
        ProcessorPlan.ForPercent(percent),
        $"limit {percent}%",
        percent switch
        {
            ProcessorLimit.Turbo => "Turbo Boost is on.",
            ProcessorLimit.NoTurbo => "Turbo Boost is off.",
            _ => $"The CPU is capped at {percent}%.",
        });

    private ActionResult SetCpuClock(int mhz) => SetCpuPlan(
        ProcessorPower.SetClock(mhz),
        ProcessorPlan.ForClock(mhz),
        $"clock {mhz} MHz",
        mhz == ProcessorLimit.NoClockCap
            ? "Turbo Boost is on, with no clock cap."
            : $"The CPU now stays at or below {mhz / 1000.0:0.0} GHz.");

    /// <summary>Reads the plan back after a write: the change counts only if Windows now holds exactly what was asked.</summary>
    private ActionResult SetCpuPlan(string? problem, ProcessorPlan wanted, string what, string doneMessage)
    {
        var (plan, readError) = ProcessorPower.Read();
        logger.LogInformation("CPU {What}: {Outcome}; plan now reads {Plan}.", what, problem ?? "set", (object?)plan ?? readError);
        if (problem is not null)
        {
            return new ActionResult(false, $"The CPU setting was not changed: {problem}.");
        }

        if (plan is null)
        {
            return new ActionResult(false, $"The CPU setting was written but could not be read back: {readError}.");
        }

        return plan == wanted
            ? new ActionResult(true, doneMessage)
            : new ActionResult(false,
                $"Windows reads processor state {plan.MaxState1.Ac}% / {plan.MaxState1.Dc}% and clock cap " +
                $"{plan.MaxFrequency1.Ac} / {plan.MaxFrequency1.Dc} MHz (mains / battery), not what was asked.");
    }

    private object SetAutoBoost(string? json)
    {
        if (AutoBoostStore.Parse(json) is not { } settings)
        {
            return new ActionResult(false, "The settings could not be read.");
        }

        var problem = autoBoost.Save(settings);
        if (problem is null && settings.Enabled)
        {
            kept.ForgetCoolerBoost();
        }

        logger.LogInformation("Automatic Cooler Boost settings {Settings}: {Outcome}", settings, problem ?? "saved");
        return new ActionResult(problem is null, problem ?? "Saved.");
    }

    private IReadOnlyList<AppInfo> BuildApps() => AppGrouper.Group(
        inspector.SampleProcesses(),
        inspector.SampleRunningServices(),
        WindowsDirectory,
        alsoProtectedPaths: OwnPaths);

    private IReadOnlyList<ServiceInfo> BuildServices() => inspector.SampleRunningServices()
        .Select(s => s with { IsProtected = !StopPolicy.ForService(s, WindowsDirectory).Allowed })
        .ToArray();

    private StopResult StopApp(string? key)
    {
        // Look the app up again now: the UI's copy may be stale, and the
        // protected flag must come from this process, not from the caller.
        var app = BuildApps().FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (app is null)
        {
            return new StopResult(true, "That app is no longer running.", 0, [], []);
        }

        var decision = StopPolicy.ForApp(app);
        if (!decision.Allowed)
        {
            return StopResult.Refused(decision.Reason);
        }

        // An app may host a service that is itself protected; leave such services alone.
        var services = inspector.SampleRunningServices();
        var stoppable = app.Services
            .Where(name => services.FirstOrDefault(s => s.Name == name) is { } s && StopPolicy.ForService(s, WindowsDirectory).Allowed)
            .ToArray();

        var result = stopper.StopApp(app with { Services = stoppable });
        logger.LogInformation(
            "Stop app {App}: stopped={Stopped}, processes={Count}, services={Services}, failures={Failures}.",
            app.Name, result.Stopped, result.ProcessesEnded, string.Join(",", result.ServicesStopped), string.Join(" | ", result.Failures));
        return result;
    }

    /// <summary>A mode is the firmware shift mode plus the matching Windows power mode, as in MSI Center.</summary>
    private object ReadGpuSwitchFirmware()
    {
        var (registers, error) = firmware.ReadGpuSwitchRegisters();
        return new
        {
            available = registers is not null,
            error,
            apReplyHex = registers?.ApReplyHex,
            apStatus = registers?.ApStatus,
            switchArmed = registers?.SwitchArmed,
            switchRegister = registers?.SwitchRegister,
            wakeRegister = registers?.WakeRegister,
        };
    }

    private object ReadKeyRegisters()
    {
        var (registers, error) = firmware.ReadKeyRegisters();
        return new
        {
            available = registers is not null,
            error,
            fnLock = registers?.FnLock,
            msiFlag = registers?.SoftwarePresent,
            micLight = registers?.MicLight,
            speakerLight = registers?.SpeakerLight,
            keyFlagsRaw = registers?.KeyFlags,
            micLightRaw = registers?.MicLightRaw,
            speakerLightRaw = registers?.SpeakerLightRaw,
        };
    }

    private ControlDeck.Core.Firmware.FirmwareWriteResult SetCoolerBoost(bool on) =>
        // Kept before the write, like the mode and the charge limit (see KeptChoices).
        kept.ChangeCoolerBoost(on, () => firmware.SetCoolerBoost(on));

    private ControlDeck.Core.Firmware.FirmwareWriteResult SetChargeLimit(int percent)
    {
        // Kept before the write, so a put-back after wake cannot undo it (see KeptChoices).
        return kept.ChangeChargeLimit(percent, () => firmware.SetChargeLimit(percent));
    }

    private ControlDeck.Core.Firmware.FirmwareWriteResult SetFanCurve(int[]? speeds) =>
        // Kept before the write, like the mode and the charge limit (see KeptChoices).
        kept.ChangeFanCurve(speeds, tables => firmware.SetFanCurve(speeds, tables)).Write;

    private static bool IsModeOption(string[] options) => options is [] or ["firmware-only"];

    /// <summary>Adds or removes the start-with-Windows entry for the tray app that ships with this agent.</summary>
    private ActionResult SetAutostart(bool on)
    {
        const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "ControlDeck";
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(RunKey, writable: true);
            if (key is null)
            {
                return new ActionResult(false, "The Windows startup list could not be opened.");
            }

            if (on)
            {
                var trayApp = CallerCheck.TrustedTrayAppPaths(AppContext.BaseDirectory)[0];
                key.SetValue(ValueName, $"\"{trayApp}\" --background");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            logger.LogInformation("Start with Windows set to {On}.", on);
            return new ActionResult(true, on ? "The app starts with Windows." : "The app no longer starts with Windows.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new ActionResult(false, "The agent needs Administrator rights to change this.");
        }
    }

    private ControlDeck.Core.Firmware.FirmwareWriteResult SetMode(ControlDeck.Core.Firmware.PerformanceMode mode, bool pairWindowsPowerMode)
    {
        // Kept before the write, so a put-back after wake cannot undo it (see KeptChoices).
        var result = kept.ChangeMode(mode, pairWindowsPowerMode, () => firmware.SetPerformanceMode(mode));

        if (!result.Applied || !pairWindowsPowerMode)
        {
            return result;
        }

        var problem = WindowsPowerMode.Apply(mode);
        if (problem is null)
        {
            return result;
        }

        logger.LogWarning("Windows power mode not set for {Mode}: {Problem}", mode, problem);
        return result with { Message = $"{result.Message} The Windows power mode was not changed: {problem}." };
    }

    private FreeMemoryResult FreeMemory()
    {
        var result = memoryCleaner.Free();
        logger.LogInformation("Free memory: freed={Freed} bytes={Bytes} {Message}", result.Freed, result.FreedBytes, result.Message);
        return result;
    }

    private StopResult StopService(string? name)
    {
        var service = inspector.SampleRunningServices()
            .FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (service is null)
        {
            return new StopResult(true, "That service is not running.", 0, [], []);
        }

        var decision = StopPolicy.ForService(service, WindowsDirectory);
        if (!decision.Allowed)
        {
            return StopResult.Refused(decision.Reason);
        }

        var result = stopper.StopService(service);
        logger.LogInformation("Stop service {Service}: stopped={Stopped} {Message}", service.Name, result.Stopped, result.Message);
        return result;
    }
}
