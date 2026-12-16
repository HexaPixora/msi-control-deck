using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ControlDeck.Core.Ipc;

/// <summary>
/// Wire format between the tray app and the agent: one JSON object per line
/// over a local named pipe. The command list is fixed; there is no way to pass
/// a raw firmware address through this protocol.
/// </summary>
public static class AgentProtocol
{
    private const string DefaultPipeName = "ControlDeck.Agent.v1";

    /// <summary>Pipe name; <c>CONTROLDECK_PIPE</c> overrides it so a test agent can run beside the real one.</summary>
    public static string PipeName =>
        Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } custom ? custom : DefaultPipeName;

    public const string Status = "status";
    public const string Apps = "apps";
    public const string Services = "services";

    /// <summary>Read-only: what the BIOS reports about the GPU switch.</summary>
    public const string GpuSwitch = "gpu-switch";

    /// <summary>Read-only: the firmware status byte and two registers MSI's software uses for a GPU switch.</summary>
    public const string GpuSwitchFirmware = "gpu-switch-firmware";

    /// <summary>Argument: the app key from <see cref="Apps"/>. Ends its processes and stops its own services.</summary>
    public const string StopApp = "stop-app";

    /// <summary>Argument: the service name from <see cref="Services"/>.</summary>
    public const string StopService = "stop-service";

    /// <summary>No argument. Trims process working sets and clears the standby list.</summary>
    public const string FreeMemory = "free-memory";

    /// <summary>Argument: "on" or "off". The only firmware write exposed; no address or value crosses the pipe.</summary>
    public const string CoolerBoost = "cooler-boost";

    /// <summary>
    /// Argument: "highest", "balanced" or "low-power". Also sets the matching
    /// Windows power mode unless ";firmware-only" is appended.
    /// </summary>
    public const string PerformanceMode = "performance-mode";

    /// <summary>
    /// Argument: "hybrid" or "integrated". Writes the BIOS graphics setting and
    /// arms the switch in the firmware; it takes effect after a shutdown.
    /// </summary>
    public const string GpuSwitchSet = "gpu-switch-set";

    /// <summary>Argument: JSON {"enabled", "onAtC", "offBelowC"}. The current values come with the status report.</summary>
    public const string AutoBoostSet = "auto-boost-set";

    /// <summary>Argument: "100", "80" or "60". Sets the battery charge ceiling in the firmware (0xD7) as MSI does.</summary>
    public const string ChargeLimit = "charge-limit";

    /// <summary>Read-only: the fan speeds in the controller, the factory ones and the custom curve kept on.</summary>
    public const string FanCurve = "fan-curve";

    /// <summary>
    /// Argument: six speeds in percent such as "45,50,58,68,76,85", each from
    /// the factory speed of its step to 100 and never falling, or "off" for
    /// factory speeds and automatic control.
    /// </summary>
    public const string FanCurveSet = "fan-curve-set";

    /// <summary>
    /// Argument: "100", "99", "80" or "60". Sets the Windows "Maximum processor
    /// state" of the active power plan for both core classes, mains and battery,
    /// and removes any clock cap. 99 switches Turbo Boost off.
    /// </summary>
    public const string CpuLimit = "cpu-limit";

    /// <summary>
    /// Argument: "4200", "3800", "3400", or "0" for no cap. Sets the Windows
    /// "Maximum processor frequency" in MHz of the active power plan for both
    /// core classes, mains and battery, with the processor state at 100.
    /// </summary>
    public const string CpuClock = "cpu-clock";

    /// <summary>Read-only: drive health and the laptop's details (model, BIOS, CPU, memory, graphics, Windows).</summary>
    public const string DeviceInfo = "device-info";

    /// <summary>Argument: "on" or "off". Adds or removes the tray app's start-with-Windows entry.</summary>
    public const string Autostart = "autostart";

    /// <summary>Read-only: the lag recorder's state, the report so far and the last saved report.</summary>
    public const string LagStatus = "lag-status";

    /// <summary>Read-only: a few seconds of temperature and load readings, judged for cooling health.</summary>
    public const string CoolingCheck = "cooling-check";

    /// <summary>No argument. Starts a lag recording by hand. Reads only, but it writes a report file.</summary>
    public const string LagStart = "lag-start";

    /// <summary>No argument. Stops the recording, saves its report and returns it.</summary>
    public const string LagStop = "lag-stop";

    /// <summary>Argument: JSON array of game executable names that start a recording on their own.</summary>
    public const string LagGamesSet = "lag-games-set";

    /// <summary>Read-only: the saved game sessions, newest first, without their minutes.</summary>
    public const string GameSessions = "game-sessions";

    /// <summary>Read-only. Argument: the id of a session from <see cref="GameSessions"/>. That session with its minutes.</summary>
    public const string GameSession = "game-session";

    /// <summary>Argument: the id of a session, or "all". Deletes it from the history.</summary>
    public const string GameSessionDelete = "game-session-delete";

    /// <summary>Argument: "on" or "off". Whether the games played from now on go into the history.</summary>
    public const string GameHistorySet = "game-history-set";

    /// <summary>Read-only: the keyboard registers (Fn lock and MSI's flag at 0xD9, the mute lights at 0x2C and 0x2D).</summary>
    public const string FnKeys = "fn-keys";

    /// <summary>
    /// Argument: "mic-on", "mic-off", "speaker-on" or "speaker-off". Lights or
    /// clears the F5 or F1 mute light: bit 1 of 0x2C or 0x2D, nothing else.
    /// </summary>
    public const string MuteLight = "mute-light";

    /// <summary>Read-only: the keyboard light's level, 0 (off) to 3.</summary>
    public const string KeyboardLight = "keyboard-light";

    /// <summary>Argument: "0" (off) to "3". Writes the keyboard light at 0xD3, nothing else.</summary>
    public const string KeyboardLightSet = "keyboard-light-set";

    /// <summary>
    /// No argument. The mode was just changed by MSI's own key handler: reads the
    /// firmware and records its mode as the user's choice, to be put back after a
    /// restart. Writes nothing to the firmware.
    /// </summary>
    public const string KeepMode = "keep-mode";

    /// <summary>
    /// Read-only: the last ten minutes of temperatures, CPU speed, fan, GPU
    /// power and load for the live graphs. Argument "latest" returns only the
    /// newest sample and "no-gpu" the graphs without waking the graphics card;
    /// otherwise the GPU's power and load are read for a little while.
    /// </summary>
    public const string History = "history";

    /// <summary>
    /// Argument: the process id of the game in front. Its frames per second and
    /// the newest readings. Frames are counted only while this keeps being asked.
    /// Changes no setting, but it starts an event session as administrator, so it
    /// is kept to the tray app.
    /// </summary>
    public const string Overlay = "overlay";

    public static readonly IReadOnlySet<string> ReadCommands =
        new HashSet<string>(StringComparer.Ordinal) { Status, Apps, Services, GpuSwitch, GpuSwitchFirmware, LagStatus, CoolingCheck, FnKeys, KeyboardLight, History, DeviceInfo, FanCurve, GameSessions, GameSession };

    /// <summary>
    /// Commands that change the system or the agent's saved state. Only the tray
    /// app may send these. The lag recorder's commands read sensors only, but
    /// they write files beside the agent, so they are kept to the tray app too.
    /// </summary>
    public static readonly IReadOnlySet<string> ChangeCommands =
        new HashSet<string>(StringComparer.Ordinal) { StopApp, StopService, FreeMemory, CoolerBoost, PerformanceMode, Autostart, GpuSwitchSet, AutoBoostSet, ChargeLimit, CpuLimit, CpuClock, LagStart, LagStop, LagGamesSet, MuteLight, KeyboardLightSet, FanCurveSet, KeepMode, Overlay, GameSessionDelete, GameHistorySet };

    public static bool IsKnown(string command) =>
        ReadCommands.Contains(command) || ChangeCommands.Contains(command);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}

public sealed record AgentRequest(string Id, string Command, string? Arg = null);

public sealed record AgentResponse(string Id, bool Ok, JsonElement? Data, string? Error)
{
    public static AgentResponse Success(string id, object data) =>
        new(id, true, JsonSerializer.SerializeToElement(data, AgentProtocol.Json), null);

    public static AgentResponse Failure(string id, string error) => new(id, false, null, error);
}

/// <summary>Client side: one short-lived connection per request.</summary>
public sealed class AgentClient(string? pipeName = null)
{
    private readonly string _pipeName = pipeName ?? AgentProtocol.PipeName;

    public async Task<AgentResponse> SendAsync(
        string command,
        TimeSpan timeout,
        string? arg = null,
        CancellationToken cancellation = default)
    {
        var id = Guid.NewGuid().ToString("N");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);

        try
        {
            await using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token);

            var utf8 = new UTF8Encoding(false);
            await using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, utf8, leaveOpen: true);

            await writer.WriteLineAsync(JsonSerializer.Serialize(new AgentRequest(id, command, arg), AgentProtocol.Json).AsMemory(), limit.Token);
            var line = await reader.ReadLineAsync(limit.Token);

            return line is null
                ? AgentResponse.Failure(id, "agent closed the connection")
                : JsonSerializer.Deserialize<AgentResponse>(line, AgentProtocol.Json)
                  ?? AgentResponse.Failure(id, "agent sent an empty reply");
        }
        catch (OperationCanceledException)
        {
            return AgentResponse.Failure(id, "agent is not running or did not answer in time");
        }
        catch (IOException ex)
        {
            return AgentResponse.Failure(id, $"agent connection failed: {ex.Message}");
        }
    }
}
