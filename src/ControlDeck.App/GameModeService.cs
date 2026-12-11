using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Performance;
using Microsoft.Win32;

namespace ControlDeck.App;

/// <summary>
/// What the panel shows about Game Mode. <see cref="Seq"/> goes up with each
/// start and end, so the panel shows <see cref="Message"/> once as a change message.
/// </summary>
internal sealed record GameModeStatus(
    bool Enabled,
    bool Active,
    string? Game,
    string? GamePath,
    DateTimeOffset? Since,
    IReadOnlyList<string> Notes,
    int Seq = 0,
    string? Message = null,
    bool Warn = false);

/// <summary>
/// Game Mode. It looks for the games on the lag detective's list every few
/// seconds (the user keeps one list of games); when one
/// starts it notes the current profile, applies the gaming profile through the
/// agent's existing commands, switches Cooler Boost on and runs the chosen
/// "game prep" steps. When the last listed game ends, everything it changed in
/// the firmware and power plan is put back.
///
/// It lives in the tray app because the per-user steps (shutting down WSL,
/// closing app windows, the per-app graphics preference under HKCU) must run
/// as the signed-in user. The firmware is only touched through the agent.
/// </summary>
internal sealed class GameModeService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    /// <summary>The game list changes only when the user edits it; read it from the agent this often.</summary>
    private static readonly TimeSpan GameListInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// When Game Mode switches the temperature rule off while the rule had the
    /// boost on, the rule hands the boost back (switches it off) on its next
    /// sample. The start is checked once more after this long to catch that.
    /// </summary>
    private static readonly TimeSpan SettleAfter = TimeSpan.FromSeconds(15);

    private static readonly string SessionFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ControlDeck",
        $"game-mode-session{(Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "")}.json");

    private readonly AgentClient _agent = new();
    private readonly GameWatch _watch = new(GameWatch.DefaultEndGrace);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    private IReadOnlyList<string> _games = [];
    private string? _statusKey;
    private int _seq;
    private DateTimeOffset _gamesReadAt = DateTimeOffset.MinValue;

    /// <summary>Guards <see cref="_snapshot"/> and <see cref="_ending"/>: the power source service may replace the snapshot.</summary>
    private readonly Lock _snapshotGate = new();
    private GameModeSnapshot? _snapshot;
    private bool _ending;
    private DateTimeOffset? _settleAt;
    private volatile GameModeStatus _status = new(false, false, null, null, null, []);

    public GameModeService()
    {
        // A session left open by an earlier run (the tray app was closed or
        // crashed mid-game) is carried on, so its settings are still put back.
        _snapshot = LoadSession();
        if (_snapshot is not null)
        {
            _watch.Resume(_snapshot.Game);
            _statusKey = _snapshot.Game;
            _status = new GameModeStatus(true, true, _snapshot.Game, null, _snapshot.StartedAt, []);
        }

        _loop = Task.Run(LoopAsync);
    }

    /// <summary>Raised on a worker thread when a session starts or ends.</summary>
    public event Action<GameModeStatus>? Changed;

    public GameModeStatus Status => _status;

    /// <summary>
    /// Sets the RTX GPU for a game the user just added with its full path, so
    /// even its first launch uses it. Does nothing unless Game Mode and that
    /// option are on. Returns a problem to show, or null.
    /// </summary>
    public string? PreferGpuNow(string? exePath)
    {
        var settings = GameModeSettings.Parse(SettingsStore.Load());
        return exePath is not null && settings.Enabled && settings.PreferDiscreteGpu && GameModeSettings.IsExecutablePath(exePath)
            ? SetGpuPreference(exePath)
            : null;
    }

    /// <summary>
    /// The power source changed during a game: when the game ends, put back
    /// <paramref name="profile"/> instead of the settings from before the game.
    /// The session file is updated too, so this holds if the tray app is
    /// closed mid-game. Returns false when no game session is open (or it is
    /// ending right now); the caller then applies the profile itself.
    /// </summary>
    public bool EndOn(GameProfile profile)
    {
        lock (_snapshotGate)
        {
            if (_snapshot is null || _ending)
            {
                return false;
            }

            _snapshot = _snapshot.EndingOn(profile);
            SaveSession(_snapshot);
            return true;
        }
    }

    /// <summary>Re-reads the game list on the next check, after the user changed it.</summary>
    public void GamesChanged() => _gamesReadAt = DateTimeOffset.MinValue;

    /// <summary>Puts the settings back if a game is still running when the tray app exits.</summary>
    public void Shutdown(TimeSpan wait)
    {
        _stop.Cancel();
        try
        {
            _loop.Wait(wait);
        }
        catch (AggregateException)
        {
            // The loop ended with an error; there is nothing more to do on exit.
        }

        if (_watch.Active is not null && _snapshot is not null)
        {
            Task.Run(() => EndAsync(GameModeSettings.Parse(SettingsStore.Load()))).Wait(wait);
        }
    }

    public void Dispose() => _stop.Dispose();

    private async Task LoopAsync()
    {
        using var timer = new PeriodicTimer(PollInterval);
        do
        {
            try
            {
                await TickAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug.WriteLine($"Game Mode: {ex}");
            }
        }
        while (await WaitAsync(timer).ConfigureAwait(false));
    }

    private async Task<bool> WaitAsync(PeriodicTimer timer)
    {
        try
        {
            return await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task TickAsync()
    {
        var settings = GameModeSettings.Parse(SettingsStore.Load());
        if (_status.Enabled != settings.Enabled)
        {
            _status = _status with { Enabled = settings.Enabled };
        }

        if (settings.Enabled && DateTimeOffset.Now - _gamesReadAt >= GameListInterval)
        {
            await ReadGamesAsync().ConfigureAwait(false);
        }

        var running = settings.Enabled ? FindRunning(_games) : new Dictionary<string, string?>();
        var watchEvent = settings.Enabled
            ? _watch.Update(running.Keys, DateTimeOffset.Now)
            : _watch.Stop();

        if (watchEvent == GameWatchEvent.Started)
        {
            await StartAsync(_watch.Active!, running.GetValueOrDefault(_watch.Active!), settings).ConfigureAwait(false);
        }
        else if (watchEvent == GameWatchEvent.Ended)
        {
            await EndAsync(settings).ConfigureAwait(false);
        }
        else if (_watch.Active is { } active)
        {
            var exe = running.GetValueOrDefault(active);
            if (active != _statusKey || (exe is not null && _status.GamePath is null))
            {
                // Another listed game took over the session, or a resumed session found its game again.
                _statusKey = active;
                _status = _status with { Game = DisplayName(active, exe), GamePath = exe };
                Changed?.Invoke(_status);
            }

            if (_settleAt is { } settle && DateTimeOffset.Now >= settle)
            {
                _settleAt = null;
                var notes = await RunStepsAsync(await PlanStartAsync(settings).ConfigureAwait(false)).ConfigureAwait(false);
                if (notes.Count > 0)
                {
                    _status = _status with { Notes = [.. _status.Notes, .. notes] };
                }
            }
        }
    }

    /// <summary>The lag detective's game list, from the agent: plain exe names without ".exe".</summary>
    private async Task ReadGamesAsync()
    {
        var response = await _agent.SendAsync(AgentProtocol.LagStatus, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        if (response.Ok && response.Data is { ValueKind: JsonValueKind.Object } data &&
            data.TryGetProperty("games", out var games) && games.ValueKind == JsonValueKind.Array)
        {
            _games = games.EnumerateArray()
                .Where(g => g.ValueKind == JsonValueKind.String)
                .Select(g => GameList.Normalize(g.GetString()!))
                .Where(g => g.Length > 0)
                .Distinct()
                .ToArray();
            _gamesReadAt = DateTimeOffset.Now;
        }
    }

    private async Task StartAsync(string game, string? exePath, GameModeSettings settings)
    {
        var problems = new List<string>();
        var done = new List<string>();
        var name = DisplayName(game, exePath);
        var now = DateTimeOffset.Now;
        _statusKey = game;
        _status = new GameModeStatus(true, true, name, exePath, now, ["Setting up…"], _seq);
        Changed?.Invoke(_status);

        // 1. Note how the laptop is set now, then apply the gaming profile and the boost.
        var state = await ReadStateAsync().ConfigureAwait(false);
        var profileApplied = false;
        if (state is null)
        {
            problems.Add("The background service did not answer, so the profile was not changed");
        }
        else
        {
            lock (_snapshotGate)
            {
                _snapshot = GameModeSnapshot.Take(game, state, now);
                SaveSession(_snapshot);
            }

            problems.AddRange(await RunStepsAsync(GameModePlanner.Start(state, settings.Profile, settings.BoostAtStart, settings.PairWindowsPowerMode)).ConfigureAwait(false));
            profileApplied = true;
            _settleAt = now + SettleAfter;
        }

        // 2. Run on the RTX GPU from the next launch on (Windows reads it when the game starts).
        if (settings.PreferDiscreteGpu && exePath is not null && SetGpuPreference(exePath) is { } gpuProblem)
        {
            problems.Add(gpuProblem);
        }

        // 3. Game prep, in the order that frees the most memory last.
        foreach (var app in settings.CloseApps.Where(a => !string.Equals(a.Key, exePath, StringComparison.OrdinalIgnoreCase)))
        {
            var (closed, note) = await CloseAppAsync(app).ConfigureAwait(false);
            (closed ? done : problems).Add(note);
        }

        if (settings.ShutDownWsl)
        {
            var (ok, note) = await ShutDownWslAsync().ConfigureAwait(false);
            (ok ? done : problems).Add(note);
        }

        if (settings.FreeMemory)
        {
            var freed = await _agent.SendAsync(AgentProtocol.FreeMemory, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            if (freed.Ok)
            {
                done.Add(FreedNote(freed.Data));
            }
            else
            {
                problems.Add($"Memory was not freed: {freed.Error}");
            }
        }

        var message = GameModeReport.Started(
            name,
            profileApplied ? settings.Profile.Name : null,
            profileApplied && settings.BoostAtStart,
            done,
            problems);
        _status = _status with { Notes = [.. done, .. problems], Seq = ++_seq, Message = message, Warn = problems.Count > 0 };
        Changed?.Invoke(_status);
    }

    private async Task EndAsync(GameModeSettings settings)
    {
        _settleAt = null;
        _statusKey = null;
        GameModeSnapshot? snapshot;
        lock (_snapshotGate)
        {
            // From here on the snapshot is final: a power source change now is applied by its own service.
            snapshot = _snapshot;
            _ending = true;
        }

        var problems = new List<string>();
        var restored = false;
        try
        {
            if (snapshot is not null)
            {
                var state = await ReadStateAsync().ConfigureAwait(false);
                if (state is null)
                {
                    // Keep the saved session: the next start of the tray app tries again.
                    problems.Add("The background service did not answer, so the earlier profile was not put back");
                    return;
                }

                problems.AddRange(await RunStepsAsync(GameModePlanner.Restore(snapshot, state, settings.PairWindowsPowerMode)).ConfigureAwait(false));
                restored = true;
            }

            lock (_snapshotGate)
            {
                _snapshot = null;
                DeleteSession();
            }
        }
        finally
        {
            lock (_snapshotGate)
            {
                _ending = false;
            }

            _status = new GameModeStatus(settings.Enabled, false, null, null, null, problems, ++_seq, GameModeReport.Ended(restored, problems, snapshot?.Profile), problems.Count > 0);
            Changed?.Invoke(_status);
        }
    }

    private async Task<IReadOnlyList<AgentStep>> PlanStartAsync(GameModeSettings settings) =>
        await ReadStateAsync().ConfigureAwait(false) is { } state
            ? GameModePlanner.Start(state, settings.Profile, settings.BoostAtStart, settings.PairWindowsPowerMode)
            : [];

    private Task<MachineState?> ReadStateAsync() => AgentSteps.ReadStateAsync(_agent);

    /// <summary>Runs the steps in order and returns a note for each one that did not take.</summary>
    private Task<List<string>> RunStepsAsync(IReadOnlyList<AgentStep> steps) => AgentSteps.RunAsync(_agent, steps);

    private async Task<(bool Closed, string Note)> CloseAppAsync(CloseAppEntry app)
    {
        var outcome = await AppCloser.StopAsync(_agent, app.Key, force: false).ConfigureAwait(false);
        if (!outcome.Ok)
        {
            return (false, $"{app.Name} was not closed: {outcome.Error}");
        }

        var data = JsonSerializer.SerializeToElement(outcome.Data, AgentProtocol.Json);
        var stopped = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("stopped", out var s) && s.ValueKind == JsonValueKind.True;
        return stopped ? (true, $"{app.Name} closed") : (false, Message(data) ?? $"{app.Name} is still running");
    }

    /// <summary>Runs "wsl --shutdown" as the signed-in user. Docker Desktop's engine runs in WSL and stops with it.</summary>
    private static async Task<(bool Ok, string Note)> ShutDownWslAsync()
    {
        var wsl = Path.Combine(Environment.SystemDirectory, "wsl.exe");
        if (!File.Exists(wsl))
        {
            return (true, "WSL not installed");
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(wsl, "--shutdown")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? (true, "WSL shut down") : (false, $"wsl --shutdown ended with code {process.ExitCode}");
        }
        catch (OperationCanceledException)
        {
            return (false, "WSL took over a minute to shut down");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (false, $"WSL could not be shut down: {ex.Message}");
        }
    }

    /// <summary>
    /// Sets "High performance" (the RTX GPU) for this program in Windows'
    /// per-app graphics settings, keeping any other values in that entry.
    /// Returns a problem to show, or null.
    /// </summary>
    private static string? SetGpuPreference(string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(GpuPreference.KeyPath, writable: true);
            var existing = key.GetValue(exePath) as string;
            if (GpuPreference.WithHighPerformance(existing) is { } value)
            {
                key.SetValue(exePath, value, RegistryValueKind.String);
            }

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return $"The graphics preference was not set: {ex.Message}";
        }
    }

    /// <summary>
    /// The listed games running now, in list order, with the full path of the
    /// program when Windows lets us read it (null otherwise).
    /// </summary>
    private static Dictionary<string, string?> FindRunning(IReadOnlyList<string> games)
    {
        var found = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (games.Count == 0)
        {
            return found;
        }

        var listed = new HashSet<string>(games, StringComparer.Ordinal);
        var paths = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                var name = GameList.Normalize(process.ProcessName);
                if (listed.Contains(name) && (!paths.TryGetValue(name, out var known) || known is null))
                {
                    paths[name] = ImagePath(process.Id);
                }
            }
        }

        // Keep the order of the list, so the first listed game names the session.
        foreach (var game in games.Where(paths.ContainsKey))
        {
            found[game] = paths[game];
        }

        return found;
    }

    /// <summary>The program's own name ("Cyberpunk 2077") when it has one, else its exe name.</summary>
    private static string DisplayName(string game, string? exePath)
    {
        if (exePath is not null)
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(exePath).FileDescription?.Trim();
                if (!string.IsNullOrEmpty(description) && description.Length <= 60)
                {
                    return description;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Unreadable version information: the exe name is used instead.
            }
        }

        return game;
    }

    private static string FreedNote(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("freedBytes", out var b) && b.TryGetInt64(out var bytes) && bytes > 0
            ? $"{bytes / (1024.0 * 1024 * 1024):0.0} GB freed"
            : "memory freed";

    private static string? Message(JsonElement? data) => AgentSteps.Message(data);

    private static GameModeSnapshot? LoadSession()
    {
        try
        {
            return File.Exists(SessionFile)
                ? JsonSerializer.Deserialize<GameModeSnapshot>(File.ReadAllText(SessionFile), AgentProtocol.Json)
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void SaveSession(GameModeSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SessionFile)!);
            File.WriteAllText(SessionFile, JsonSerializer.Serialize(snapshot, AgentProtocol.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Game Mode session not saved: {ex.Message}");
        }
    }

    private static void DeleteSession()
    {
        try
        {
            File.Delete(SessionFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Game Mode session not deleted: {ex.Message}");
        }
    }

    // Process.MainModule fails for 32-bit games and for games running as
    // administrator; the limited query right works for both.
    private static string? ImagePath(int pid)
    {
        const uint QueryLimitedInformation = 0x1000;
        var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
