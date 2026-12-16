using System.Text.Json;
using ControlDeck.Core.Ipc;

namespace ControlDeck.Core.Performance;

/// <summary>One minute of a session, each reading averaged over it. A reading that was missing stays null.</summary>
public sealed record SessionMinute(double? Fps, double? LowFps, double? CpuC, double? GpuC, double? FanRpm);

/// <summary>
/// What the laptop was set to while the game ran, in the words of the agent's
/// own commands: a mode, "off", "auto" or "max" for the cooling, and a CPU choice.
/// </summary>
public sealed record SessionSetup(string? Mode, string? Cooling, string? Cpu, bool? OwnFanCurve, bool? PluggedIn);

/// <summary>
/// One time a listed game was played. The shares (0 to 1) count the seconds in
/// which that cause was there, over the seconds it could be read.
/// </summary>
/// <param name="Seconds">The time the game ran, without the time the laptop slept.</param>
/// <param name="LowFps">The worst moments: the average of the slowest one in a hundred frames.</param>
/// <param name="SetupChanged">The settings were not the same all the time; <paramref name="Setup"/> is what was set the longest.</param>
/// <param name="Minutes">Empty in a list of sessions.</param>
public sealed record GameSession(
    string Id,
    string Game,
    DateTimeOffset StartedAt,
    double Seconds,
    double? Fps,
    double? LowFps,
    double? CpuAverageC,
    double? CpuMaxC,
    double? GpuAverageC,
    double? GpuMaxC,
    double? FanAverageRpm,
    double HeatShare,
    double PowerShare,
    double MemoryShare,
    SessionSetup Setup,
    bool SetupChanged,
    IReadOnlyList<SessionMinute> Minutes);

/// <summary>The saved sessions, newest first and without their minutes, and whether new ones are saved.</summary>
public sealed record GameSessionsReport(bool Saving, IReadOnlyList<GameSession> Sessions);

/// <summary>
/// Adds up a session while the game runs. Only a line for each minute and the
/// totals are held, so a long evening costs no more than a short one.
/// </summary>
public sealed class GameSessionBuilder(string game, DateTimeOffset startedAt)
{
    /// <summary>A shorter run is a launcher, a crash or a quick look.</summary>
    public const double ShortestSeconds = 3 * 60;

    /// <summary>A day. The totals go on after that, the graph does not.</summary>
    public const int MaxMinutes = 24 * 60;

    /// <summary>Samples come about once a second. A longer gap is the laptop asleep, not time played.</summary>
    private const double LongestStep = 5;

    private readonly List<SessionMinute> _minutes = [];
    private readonly List<(SessionSetup Setup, int Minutes)> _setups = [];
    private readonly FrameTally _frames = new();
    private Mean _cpu, _gpu, _fan, _minuteCpu, _minuteGpu, _minuteFan;
    private Share _heat, _power, _memory;
    private DateTimeOffset? _last;
    private double _seconds;
    private double _minuteSeconds;

    public string Game { get; } = game;

    /// <summary>Adds one second. True when a minute is full: then <see cref="EndMinute"/> is due.</summary>
    public bool Add(LagSample sample)
    {
        var step = Math.Clamp((sample.At - (_last ?? startedAt)).TotalSeconds, 0, LongestStep);
        _last = sample.At;
        _seconds += step;
        _minuteSeconds += step;

        _cpu.Add(sample.CpuTemperatureC);
        _minuteCpu.Add(sample.CpuTemperatureC);
        _gpu.Add(sample.GpuTemperatureC);
        _minuteGpu.Add(sample.GpuTemperatureC);
        _fan.Add(sample.FanRpm);
        _minuteFan.Add(sample.FanRpm);

        // Only heat itself: a CPU held back by a setting or an empty battery is not hot.
        _heat.Add(sample.CpuTemperatureC is not null || sample.GpuReasons is not null, LagAnalyzer.IsCpuHot(sample) || LagAnalyzer.IsGpuThermalCapped(sample));
        _power.Add(sample.GpuReasons is not null, LagAnalyzer.IsGpuPowerCapped(sample));
        _memory.Add(sample.MemoryTotalBytes > 0, LagAnalyzer.IsMemoryPressure(sample));
        return _minuteSeconds >= 60;
    }

    /// <param name="frames">The frames counted since the last minute, or null when none were.</param>
    /// <param name="setup">What the laptop is set to now.</param>
    public void EndMinute(FrameTally? frames, SessionSetup? setup)
    {
        if (_minutes.Count < MaxMinutes)
        {
            _minutes.Add(new SessionMinute(Round(frames?.Fps), Round(frames?.LowFps), Round(_minuteCpu.Value), Round(_minuteGpu.Value), Round(_minuteFan.Value, 0)));
        }

        _frames.Add(frames);
        (_minuteCpu, _minuteGpu, _minuteFan, _minuteSeconds) = (default, default, default, 0);
        if (setup is null)
        {
            return;
        }

        var known = _setups.FindIndex(s => s.Setup == setup);
        if (known < 0)
        {
            _setups.Add((setup, 1));
        }
        else
        {
            _setups[known] = (setup, _setups[known].Minutes + 1);
        }
    }

    /// <summary>The finished session, or null when it was too short to keep.</summary>
    public GameSession? Finish(FrameTally? frames, SessionSetup? setup)
    {
        // A few seconds at the end would be a minute of their own on the graph.
        if (_minuteSeconds >= 20 || _minutes.Count == 0)
        {
            EndMinute(frames, setup);
        }
        else
        {
            _frames.Add(frames);
        }

        if (_seconds < ShortestSeconds)
        {
            return null;
        }

        return new GameSession(
            startedAt.ToUniversalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture),
            Game,
            startedAt,
            Math.Round(_seconds),
            Round(_frames.Fps),
            Round(_frames.LowFps),
            Round(_cpu.Value),
            _cpu.Max,
            Round(_gpu.Value),
            _gpu.Max,
            Round(_fan.Value, 0),
            Math.Round(_heat.Value, 4),
            Math.Round(_power.Value, 4),
            Math.Round(_memory.Value, 4),
            _setups.Count == 0 ? new SessionSetup(null, null, null, null, null) : _setups.MaxBy(s => s.Minutes).Setup,
            _setups.Count > 1,
            [.. _minutes]);
    }

    private static double? Round(double? value, int digits = 1) => value is { } v ? Math.Round(v, digits) : null;

    private struct Mean
    {
        private double _sum;
        private int _count;

        public readonly double? Value => _count == 0 ? null : _sum / _count;

        public double? Max { get; private set; }

        public void Add(double? value)
        {
            if (value is { } v)
            {
                _sum += v;
                _count++;
                Max = Math.Max(Max ?? v, v);
            }
        }
    }

    private struct Share
    {
        private int _hits;
        private int _known;

        public readonly double Value => _known == 0 ? 0 : (double)_hits / _known;

        public void Add(bool known, bool hit)
        {
            if (known)
            {
                _known++;
                _hits += hit ? 1 : 0;
            }
        }
    }
}

/// <summary>
/// The saved sessions: one small file each, on this laptop only. A file that
/// cannot be read is left out. Safe to use from several threads.
/// </summary>
public sealed class GameSessionStore(string folder)
{
    public const int MaxSessions = 200;

    private readonly Lock _gate = new();
    private List<GameSession>? _sessions;

    // Present: no sessions are saved. Saving is the usual, so a missing folder needs nothing.
    private string OffPath => Path.Combine(folder, "off");

    private List<GameSession> Sessions => _sessions ??= Load();

    public bool Saving
    {
        get
        {
            lock (_gate)
            {
                return !File.Exists(OffPath);
            }
        }
    }

    /// <summary>Returns what went wrong, or null.</summary>
    public string? SetSaving(bool on) => Try(() =>
    {
        if (on)
        {
            File.Delete(OffPath);
        }
        else
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(OffPath, "");
        }
    });

    public GameSessionsReport Report()
    {
        lock (_gate)
        {
            return new GameSessionsReport(!File.Exists(OffPath), [.. Sessions]);
        }
    }

    /// <summary>A session with its minutes, or null when there is none with this id.</summary>
    public GameSession? Find(string? id)
    {
        lock (_gate)
        {
            // Only names from the list ever become a path.
            return Sessions.Any(s => s.Id == id) ? Read(PathOf(id!)) : null;
        }
    }

    /// <summary>Saves a session and lets the oldest go when there are too many. Returns what went wrong, or null.</summary>
    public string? Add(GameSession session) => Try(() =>
    {
        Directory.CreateDirectory(folder);

        // Whole or not at all: the laptop may be shutting down.
        var path = PathOf(session.Id);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(session, AgentProtocol.Json));
        File.Move(path + ".new", path, overwrite: true);
        Sessions.RemoveAll(s => s.Id == session.Id);
        Sessions.Add(session with { Minutes = [] });
        Sessions.Sort(NewestFirst);
        foreach (var old in Sessions.Skip(MaxSessions).ToArray())
        {
            Remove(old);
        }
    });

    /// <summary>Deletes one session, or all of them with null. Returns what went wrong, or null.</summary>
    public string? Delete(string? id) => Try(() =>
    {
        foreach (var session in Sessions.Where(s => id is null || s.Id == id).ToArray())
        {
            Remove(session);
        }
    });

    private void Remove(GameSession session)
    {
        File.Delete(PathOf(session.Id));
        Sessions.Remove(session);
    }

    private string? Try(Action change)
    {
        lock (_gate)
        {
            try
            {
                change();
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return ex.Message;
            }
        }
    }

    private List<GameSession> Load()
    {
        try
        {
            var sessions = Directory.EnumerateFiles(folder, "*.json")
                .Select(path => Read(path) is { } s && PathOf(s.Id) == path ? s with { Minutes = [] } : null)
                .OfType<GameSession>()
                .ToList();
            sessions.Sort(NewestFirst);
            return sessions;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static GameSession? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<GameSession>(File.ReadAllText(path), AgentProtocol.Json) is { Id: not null, Game: not null, Setup: not null, Minutes: not null } session ? session : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private string PathOf(string id) => Path.Combine(folder, id + ".json");

    private static int NewestFirst(GameSession a, GameSession b) => b.StartedAt.CompareTo(a.StartedAt);
}
