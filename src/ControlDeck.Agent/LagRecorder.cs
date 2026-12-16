using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Performance;
using ControlDeck.Windows.Control;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// The lag detective. While a recording runs it takes one sample a second
/// (temperatures, clocks, limits, memory and the busiest processes), all from
/// reads; nothing here writes to the firmware. A recording starts by hand from
/// the panel, or on its own when a listed game is running, and stops by hand
/// or a little after that game exits. The last report and the game list are
/// kept beside the agent, and so is a short history of each time a listed
/// game was played.
/// </summary>
public sealed class LagRecorder(
    FirmwareMonitor firmware,
    CpuMeter cpuMeter,
    SystemInspector inspector,
    FrameReader frames,
    GameSessionStore history,
    ILogger<LagRecorder> logger)
    : BackgroundService
{
    /// <summary>About two hours at one sample a second; older samples are dropped.</summary>
    public const int MaxSamples = 2 * 60 * 60;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan GameGoneAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FirmwareMaxAge = TimeSpan.FromSeconds(15);
    private const int GameCheckEvery = 5; // seconds between game checks while idle

    private static readonly JsonSerializerOptions FileJson = new(AgentProtocol.Json) { WriteIndented = true };

    // A test agent on another pipe keeps its own folder.
    private static readonly string DataFolder = Path.Combine(
        AppContext.BaseDirectory,
        "lag-data" + (Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : ""));

    /// <summary>Where the history of games is kept.</summary>
    public static string HistoryFolder => Path.Combine(DataFolder, "history");

    private static string ReportPath => Path.Combine(DataFolder, "last-report.json");
    private static string GamesPath => Path.Combine(DataFolder, "games.json");

    private readonly Lock _gate = new();
    private readonly LoadMeter _loadMeter = new();
    private LagSampler? _sampler;
    private Session? _session;
    private LagReport? _lastReport;
    private IReadOnlyList<string>? _games;
    private string? _suppressedGame;

    private sealed class Session(string mode, string? game)
    {
        public string Mode { get; } = mode;
        /// <summary>Filled in later for a recording started by hand, once a listed game is seen running.</summary>
        public string? Game { get; set; } = game;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;
        public List<LagSample> Samples { get; } = [];
        public bool Trimmed { get; set; }
        public DateTimeOffset? GameMissingSince { get; set; }
        /// <summary>The session for the history, while its game runs.</summary>
        public GameSessionBuilder? Play { get; set; }
    }

    private LagSampler Sampler => _sampler ??= new LagSampler(cpuMeter, _loadMeter, inspector);

    private IReadOnlyList<string> Games => _games ??= LoadGames();

    public LagStatus Status()
    {
        lock (_gate)
        {
            _lastReport ??= LoadReport();
            return new LagStatus(
                _session is not null,
                _session?.Mode,
                _session?.Game,
                _session?.StartedAt,
                _session?.Samples.Count ?? 0,
                Games,
                _session is { } s ? Report(s, DateTimeOffset.Now) : null,
                _lastReport,
                _session is not null ? _sampler?.GpuError : null,
                history.Saving);
        }
    }

    public LagStatus Start()
    {
        lock (_gate)
        {
            if (_session is null)
            {
                Begin("manual", null);
            }
        }

        return Status();
    }

    public LagStatus Stop()
    {
        lock (_gate)
        {
            if (_session is { } session)
            {
                // Do not start again straight away while the same game is still open:
                // the new recording would replace the report just made.
                _suppressedGame = session.Game;

                Finish(session);
            }
        }

        return Status();
    }

    /// <summary>Returns null when saved, otherwise what is wrong.</summary>
    public string? SetGames(string? json)
    {
        if (GameList.Parse(json) is not { } games)
        {
            return $"The list must be up to {GameList.MaxGames} plain program names, such as game.exe.";
        }

        lock (_gate)
        {
            _games = games;
            try
            {
                Directory.CreateDirectory(DataFolder);
                File.WriteAllText(GamesPath, JsonSerializer.Serialize(games, FileJson));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Game list not saved: {Message}", ex.Message);
                return "The list is used now but could not be saved.";
            }
        }

        logger.LogInformation("Lag recorder game list: {Games}.", string.Join(", ", games));
        return null;
    }

    /// <summary>
    /// The idle cooling check: four readings a second apart, judged on their
    /// median. Takes about four seconds.
    /// </summary>
    public CoolingCheckResult CheckCooling()
    {
        var readings = new List<CoolingReading>();
        using var load = new LoadMeter();
        for (var i = 0; i < 4; i++)
        {
            Thread.Sleep(Interval);
            var (busy, _, _) = load.Sample();
            var (gpu, _) = NvidiaSmi.ReadOnce(TimeSpan.FromSeconds(5));
            readings.Add(new CoolingReading(CpuTemperature(), busy, gpu?.TemperatureC, gpu?.UtilizationPercent, FanRpm()));
        }

        var result = CoolingCheck.Evaluate(readings);
        logger.LogInformation("Cooling check: {Verdict} {Message}", result.Verdict, result.Message);
        return result;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var tick = 0; !stoppingToken.IsCancellationRequested; tick++)
        {
            try
            {
                Tick(tick);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Lag recorder sample failed.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        lock (_gate)
        {
            if (_session is { } session)
            {
                Finish(session);
            }

            _sampler?.Dispose();
            _loadMeter.Dispose();
        }
    }

    private void Tick(int tick)
    {
        lock (_gate)
        {
            if (_session is { } session)
            {
                var (sample, running) = Sampler.Sample(CpuTemperature(), FanRpm());
                session.Samples.Add(sample);
                if (session.Samples.Count > MaxSamples)
                {
                    session.Samples.RemoveRange(0, session.Samples.Count - MaxSamples);
                    session.Trimmed = true;
                }

                if (session.Game is null && GameList.FindRunning(running, Games) is { } seen)
                {
                    session.Game = seen;
                    logger.LogInformation("The recording started by hand is for {Game}.", seen);
                }

                if (session.Game is { } game)
                {
                    if (GameList.FindRunning(running, [game]) is null)
                    {
                        session.GameMissingSince ??= DateTimeOffset.Now;
                        if (DateTimeOffset.Now - session.GameMissingSince >= GameGoneAfter)
                        {
                            EndPlay(session);
                            if (session.Mode == "auto")
                            {
                                Finish(session);
                            }
                        }
                    }
                    else
                    {
                        session.GameMissingSince = null;
                        Play(session, game, sample);
                    }
                }

                return;
            }

            if (tick % GameCheckEvery != 0 || Games.Count == 0)
            {
                return;
            }

            var names = ProcessCpuTracker.RunningNames();
            if (_suppressedGame is { } suppressed && GameList.FindRunning(names, [suppressed]) is null)
            {
                _suppressedGame = null;
            }

            var candidates = Games.Where(g => g != _suppressedGame).ToArray();
            if (GameList.FindRunning(names, candidates) is { } found)
            {
                Begin("auto", found);
            }
        }
    }

    private void Play(Session session, string game, LagSample sample)
    {
        if (session.Play is null)
        {
            // What an earlier game left behind is not this one's.
            _ = frames.Take(game);
            session.Play = new GameSessionBuilder(game, sample.At);
        }

        if (session.Play.Add(sample))
        {
            session.Play.EndMinute(frames.Take(game), Setup());
        }
    }

    private void EndPlay(Session session)
    {
        if (session.Play is not { } play)
        {
            return;
        }

        session.Play = null;
        var left = frames.Take(play.Game);
        if (!history.Saving || play.Finish(left, Setup()) is not { } done)
        {
            return;
        }

        var problem = history.Add(done);
        logger.LogInformation(
            "Game session of {Game}, {Seconds:0} s, {Fps} FPS: {Outcome}.",
            done.Game, done.Seconds, (object?)done.Fps ?? "no", problem ?? "saved");
    }

    /// <summary>What the laptop is set to now, from what is read anyway and from Windows.</summary>
    private SessionSetup? Setup()
    {
        var state = FreshState();
        var (plan, _) = ProcessorPower.Read();
        return new SessionSetup(
            state is null ? null : GameModePlanner.ArgFromMode(state.PerformanceMode),
            state is null ? null : firmware.AutoBoost.Settings.Enabled ? "auto" : state.CoolerBoost ? "max" : "off",
            plan?.Choice,
            state is null ? null : state.FanMode == FanMode.Advanced,
            PowerSource.IsPluggedIn());
    }

    private void Begin(string mode, string? game)
    {
        _session = new Session(mode, game);
        Sampler.Begin();
        logger.LogInformation("Lag recording started ({Mode}{Game}).", mode, game is null ? "" : ", " + game);
    }

    private void Finish(Session session)
    {
        EndPlay(session);
        _session = null;
        _sampler?.End();
        if (session.Samples.Count == 0)
        {
            logger.LogInformation("Lag recording stopped before the first sample; nothing saved.");
            return;
        }

        var report = Report(session, DateTimeOffset.Now);
        _lastReport = report;
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(ReportPath, JsonSerializer.Serialize(report, FileJson));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Lag report not saved: {Message}", ex.Message);
        }

        logger.LogInformation(
            "Lag recording stopped: {Seconds:0} s, {Samples} samples, {Findings} findings.",
            report.TotalSeconds, report.SampleCount, report.Findings.Count);
    }

    // A recording started by hand can span several games, so none of the listed ones counts as background there.
    private LagReport Report(Session session, DateTimeOffset endedAt) =>
        LagAnalyzer.Build(
            session.Samples, session.Game, session.StartedAt, endedAt, session.Trimmed,
            session.Mode == "manual" ? Games : null);

    private FirmwareState? FreshState() =>
        firmware.Latest is { Available: true, State: { } state, ReadAt: { } readAt } &&
        DateTimeOffset.Now - readAt <= FirmwareMaxAge
            ? state
            : null;

    private double? CpuTemperature() => FreshState() is { CpuTemperatureC: > 0 } state ? state.CpuTemperatureC : null;

    private int? FanRpm() => FreshState()?.FanRpm;

    private IReadOnlyList<string> LoadGames()
    {
        try
        {
            return GameList.Parse(File.ReadAllText(GamesPath)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private LagReport? LoadReport()
    {
        try
        {
            return JsonSerializer.Deserialize<LagReport>(File.ReadAllText(ReportPath), FileJson);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
