using System.Text.Json;
using ControlDeck.Core.Device;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Panel;

/// <summary>
/// Made-up answers in the agent's own format, to work on the window without the
/// laptop ("--sample"). A change is remembered here and reaches no hardware.
/// </summary>
public sealed class SampleAgent
{
    private const double Gb = 1024d * 1024 * 1024;

    private byte _shift = FirmwareMap.ShiftHighest;
    private bool _boost;
    private byte _charge = 100;
    private string _cpu = "99";
    private AutoBoostSettings _rule = new(false, 88, 75);
    private int[]? _fan = [45, 50, 58, 68, 76, 85];
    private int _light = 2;
    private bool _recording;
    private DateTimeOffset _recordingSince;
    private IReadOnlyList<string> _games = ["samplequest", "demo racer"];
    private readonly List<GameSession> _sessions = SampleSessions.Make(DateTimeOffset.Now);
    private bool _saving = true;

    /// <summary>Every command asked for, in order, for the tests.</summary>
    public List<string> Asked { get; } = [];

    public AgentResponse Answer(string command, string? arg)
    {
        Asked.Add(arg is null ? command : $"{command} {arg}");
        return command switch
        {
            AgentProtocol.Status => Ok(Status()),
            AgentProtocol.History => Ok(History(DateTimeOffset.UtcNow)),
            AgentProtocol.Overlay => Ok(new OverlayReport(87, null, History(DateTimeOffset.UtcNow).Samples[^1])),
            AgentProtocol.DeviceInfo => Ok(Device()),
            AgentProtocol.GpuSwitch => Ok(new GraphicsMode(true, true, 0, 0, IntegratedSupported: true)),
            AgentProtocol.Apps => Ok(Apps),
            AgentProtocol.Services => Ok(Services),
            AgentProtocol.StopApp or AgentProtocol.StopService => Ok(new StopResult(true, "Stopped (sample data).", 1, [], [])),
            AgentProtocol.FanCurve => Ok(Fan()),
            AgentProtocol.FanCurveSet => Set(() => _fan = Firmware.FanCurve.Parse(arg)),
            AgentProtocol.LagStatus => Ok(Lag()),
            AgentProtocol.LagStart => Recording(true),
            AgentProtocol.LagStop => Recording(false),
            AgentProtocol.LagGamesSet => Games(arg),
            AgentProtocol.GameSessions => Ok(Sessions()),
            AgentProtocol.GameSession => _sessions.Find(s => s.Id == arg) is { } session ? Ok(session) : AgentResponse.Failure("sample", "that session is no longer saved"),
            AgentProtocol.GameSessionDelete => Deleted(arg),
            AgentProtocol.GameHistorySet => Saving(arg == "on"),
            AgentProtocol.CoolingCheck => Ok(new CoolingCheckResult(CoolingVerdict.Busy, "The CPU is 34% busy, so this is not a fair test.", "Close heavy apps, wait a minute and check again.", 88, 66, 34, 12, false, false, 3120)),
            AgentProtocol.FnKeys => Ok(new KeyRegisters(true, null, false, false, false, false)),
            AgentProtocol.KeyboardLight => Ok(new KeyboardLightReport(true, _light, null)),
            AgentProtocol.KeyboardLightSet => Set(() => _light = int.Parse(arg ?? "0", System.Globalization.CultureInfo.InvariantCulture)),
            AgentProtocol.Autostart => Ok(new ActionResult(true, "Saved.")),
            AgentProtocol.FreeMemory => Ok(new FreeMemoryResult(true, "Freed 2.1 GB.", (long)(2.1 * Gb), Memory, Memory, [])),
            AgentProtocol.PerformanceMode => Set(() => _shift = arg?.Split(';')[0] switch { "highest" => FirmwareMap.ShiftHighest, "balanced" => FirmwareMap.ShiftMiddle, _ => FirmwareMap.ShiftLowPower }),
            AgentProtocol.CoolerBoost => Set(() => _boost = arg == "on"),
            AgentProtocol.AutoBoostSet => Set(() => _rule = JsonSerializer.Deserialize<AutoBoostSettings>(arg ?? "", AgentProtocol.Json) ?? _rule),
            AgentProtocol.CpuLimit or AgentProtocol.CpuClock => Set(() => _cpu = arg ?? _cpu),
            AgentProtocol.ChargeLimit => Set(() => _charge = byte.Parse(arg ?? "100", System.Globalization.CultureInfo.InvariantCulture)),
            _ => AgentResponse.Failure("sample", "This is not in the sample data yet."),
        };
    }

    public StatusReport Status() => new(
        new FirmwareStatus(true, null, new FirmwareState(2, 8, FirmwareMap.VerifiedControllerVersion, 71, 58, _boost ? 7058 : 3120, _shift, FirmwareMap.FanAuto, _boost ? FirmwareMap.CoolerBoostBit : (byte)0, 0, (byte)(_charge | 0x80)), DateTimeOffset.UtcNow),
        Memory,
        328,
        "sample",
        Elevated: true,
        new AutoBoostStatus(_rule, false, false),
        new CpuStatus(99, 99, 2294, 2400, 100, null, _cpu, 0, 0),
        new BatteryReport(true, "LION", 52, 31.8, 27.4, 38.9, null, false, false, true, -14.2, null, 116, null));

    private static MemoryOverview Memory { get; } = new((long)(15.7 * Gb), (long)(3.3 * Gb), (long)(22.4 * Gb), (long)(31.4 * Gb), (long)(1.6 * Gb));

    private static DeviceInfoReport Device()
    {
        VolumeReport[] volumes =
        [
            new("C:", null, (ulong)(300 * Gb), (ulong)(24 * Gb), 8, DriveVerdict.Warn),
            new("E:", "Data", (ulong)(630 * Gb), (ulong)(211 * Gb), 33.5, DriveVerdict.Good),
        ];
        return new DeviceInfoReport(
            [new DriveReport("Sample NVMe 1TB", 1_000_204_886_016, "NVMe", "SSD", "Healthy", null, true, 46, 80, 6, 11_500, 0, 0, volumes, [new DriveWarning(DriveVerdict.Warn, "C: has only 8% free. Windows needs room to update.", "C:")], DriveVerdict.Warn, null)],
            null,
            new AboutReport(
                "Sample Maker", "Sample Laptop 15", "MS-0000", "0000.1", "E0000IMS.100", "1 Jan 2026", "Sample BIOS", FirmwareMap.VerifiedControllerVersion,
                new CpuInfo("Sample CPU i7", 10, 16),
                new MemoryInfo((ulong)(16 * Gb), 1, 2, 5200, 5600, [new MemoryModule("Slot 1", (ulong)(16 * Gb), "Sample", "SMP-16", 5200, 5600)]),
                [new GpuInfo("Sample Graphics", "32.0.101.1000", null, "1 Jan 2026", null), new GpuInfo("Sample RTX", "32.0.16.2101", "621.01", "1 Jan 2026", (ulong)(8 * Gb))],
                new WindowsInfo("Windows 11 Pro", "25H2", "26200.1", "64-bit"), 52, 31.8, "sample", new SerialNumbers("SAMPLE-0001", "SAMPLE-0002")),
            null, DateTimeOffset.UtcNow);
    }

    /// <summary>Nine months of a battery that slowly wears, with the small ups and downs a real one shows.</summary>
    public static BatteryHistory Capacity(DateOnly today) => new(
    [
        .. Enumerable.Range(0, 38).Select(week => new CapacityReading(
            today.AddDays((week - 38) * 7),
            today.AddDays((week - 37) * 7),
            Math.Round(36.4 - week * 0.12 + Math.Sin(week * 1.7) * 0.5 + (week == 37 ? -0.1 : 0), 1),
            52)),
    ]);

    /// <summary>Ten minutes of readings that move with the clock: a hot idle CPU and a short game-like burst.</summary>
    public static HistoryReport History(DateTimeOffset now)
    {
        var samples = new List<HistorySample>();
        for (var i = 149; i >= 0; i--)
        {
            var at = now - TimeSpan.FromSeconds(i * 4);
            var k = at.ToUnixTimeMilliseconds() / 1000d;
            var burst = Math.Pow(Math.Max(0, Math.Sin(k / 90)), 3);
            var wobble = Math.Sin(k / 7) * 1.5 + Math.Sin(k / 23) * 2;
            samples.Add(new HistorySample(
                at,
                Math.Round(88 + burst * 7 + wobble),
                Math.Round(66 + burst * 12 + wobble / 2),
                2.3 + burst * 1.5 + Math.Sin(k / 5) * 0.25,
                Math.Round((3100 + burst * 1900 + Math.Sin(k / 31) * 120) / 10) * 10,
                null,
                Math.Min(100, 14 + burst * 60),
                null));
        }

        return new HistoryReport(2, 300, samples, null);
    }

    private static IReadOnlyList<AppInfo> Apps { get; } =
    [
        App("Sample Browser", "Sample Corp", 22, 2.6, false),
        App("Code Studio", "Sample Corp", 9, 1.9, false),
        App("Music Player", "Tunes Ltd", 5, 0.62, false),
        App("Chat", "Chat Inc", 7, 0.48, false, "ChatUpdate"),
        App("Windows Explorer", "Microsoft Corporation", 1, 0.31, true),
        App("Security Service", "Microsoft Corporation", 1, 0.27, true, "WinDefend"),
        App("Notes", null, 1, 0.09, false),
    ];

    private static IReadOnlyList<ServiceInfo> Services { get; } =
    [
        new("ChatUpdate", "Chat Update Service", "Automatic", 4120, null, null),
        new("SampleSync", "Sample Sync", "Manual", 5224, null, null),
        new("WinDefend", "Security Service", "Automatic", 3012, null, null, IsProtected: true),
    ];

    private static AppInfo App(string name, string? publisher, int processes, double gb, bool isProtected, params string[] services) =>
        new($@"C:\Sample\{name}.exe", name, publisher, $@"C:\Sample\{name}.exe", processes, (long)(gb * Gb), (long)(gb * 0.8 * Gb), isProtected, [], services);

    private FanCurveStatus Fan() => new(
        true, null, Firmware.FanCurve.Temperatures, Firmware.FanCurve.Factory, Firmware.FanCurve.MaxSpeed, _fan ?? Firmware.FanCurve.Factory, _fan is not null, _fan, _fan is null ? "factory" : "control-deck");

    private AgentResponse Recording(bool on)
    {
        _recording = on;
        _recordingSince = DateTimeOffset.UtcNow;
        return Ok(Lag());
    }

    private AgentResponse Games(string? json)
    {
        _games = GameList.Parse(json) ?? _games;
        return Ok(Lag());
    }

    // As the service sends them: newest first, without their minutes.
    private GameSessionsReport Sessions() => new(_saving, [.. _sessions.OrderByDescending(s => s.StartedAt).Select(s => s with { Minutes = [] })]);

    private AgentResponse Deleted(string? id)
    {
        _sessions.RemoveAll(s => id == "all" || s.Id == id);
        return Ok(Sessions());
    }

    private AgentResponse Saving(bool on)
    {
        _saving = on;
        return Ok(Sessions());
    }

    private LagStatus Lag()
    {
        var report = new LagReport(
            "samplequest", DateTimeOffset.UtcNow.AddHours(-3), DateTimeOffset.UtcNow.AddHours(-2.5), 1_830, 1_830, false,
            new CpuSummary(0.62, 0.55, 0.2, 91, 97, 2100, 46, true),
            new GpuSummary(0.14, 0.1, 0.04, 78, 84, 42, 1900, 88, true),
            new MemorySummary(0.02, 0.71, 0.83, 40, 600, (long)(15.7 * Gb)),
            [new WorstMinute(11, DateTimeOffset.UtcNow, 0.94, "cpu", 97, 84), new WorstMinute(19, DateTimeOffset.UtcNow, 0.81, "cpu", 96, 83)],
            [new ProcessUse("Sample Browser", 6.2), new ProcessUse("Chat", 2.1)],
            [
                new LagFinding("cpu-heat", "high", 0.62, "The CPU was too hot for 62% of the time and slowed down.", "Set Cooling to Auto or Max, or cap the CPU speed at 3.4 GHz."),
                new LagFinding("gpu-power", "low", 0.1, "The graphics card reached its power limit for 10% of the time.", "Normal for a laptop. Lower the graphics settings a little if the game stutters."),
            ],
            new FanSummary(5900, 0.8));
        return new LagStatus(_recording, _recording ? "manual" : null, null, _recording ? _recordingSince : null, 0, _games, null, report, null);
    }

    private static AgentResponse Set(Action change)
    {
        change();
        return Ok(new ActionResult(true, "Saved."));
    }

    private static AgentResponse Ok(object data) => AgentResponse.Success("sample", data);
}
