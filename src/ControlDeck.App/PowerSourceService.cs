using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Power;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>
/// What the panel shows about the power source switch. <see cref="Seq"/> goes
/// up with each change it makes, so the panel shows <see cref="Message"/> once.
/// </summary>
internal sealed record PowerSourceStatus(string? Source, int Seq = 0, string? Message = null, bool Warn = false);

/// <summary>
/// Applies the profile the user chose for the power source when the laptop is
/// plugged in or unplugged (Settings › Power source). The decision itself is
/// <see cref="PowerSourcePolicy"/>; this class watches Windows, keeps the
/// source it saw last (so a flip while the laptop was off counts), and sends
/// the agent's existing commands. No firmware write of its own.
///
/// It lives in the tray app beside Game Mode, which it defers to: during a
/// game it only changes what the end of the game puts back.
/// </summary>
internal sealed class PowerSourceService : IDisposable
{
    /// <summary>A loose plug can flip the source a few times; act once it has held this long.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    /// <summary>A safety net for a missed event; reading the source costs nothing.</summary>
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(30);

    /// <summary>After a wake the agent can take a moment to answer.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(15);

    private const int MaxRetries = 8;

    /// <summary>
    /// Switching the temperature rule off while it has the boost on makes it hand
    /// the boost back on its next sample. A "max" profile is checked again after this.
    /// </summary>
    private static readonly TimeSpan BoostSettle = TimeSpan.FromSeconds(15);

    private static readonly string StateFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ControlDeck",
        $"power-source{(Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "")}.json");

    private readonly AgentClient _agent = new();
    private readonly GameModeService _gameMode;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _timer;

    private PowerSource? _lastSeen;
    private volatile bool _eventPending;
    private int _retries;
    private int _seq;
    private bool _disposed;
    private volatile PowerSourceStatus _status = new(null);

    public PowerSourceService(GameModeService gameMode)
    {
        _gameMode = gameMode;
        _lastSeen = LoadLastSeen();
        _timer = new Timer(_ => _ = CheckAsync());
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _eventPending = true;
        Schedule(Settle);
    }

    public PowerSourceStatus Status => _status;

    public void Dispose()
    {
        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Dispose();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // StatusChange covers plugging in and unplugging (and battery level steps,
        // which the policy ignores); Resume covers a flip while asleep.
        if (e.Mode is PowerModes.StatusChange or PowerModes.Resume)
        {
            _eventPending = true;
            _retries = 0;
            Schedule(Settle);
        }
    }

    private void Schedule(TimeSpan after)
    {
        if (!_disposed)
        {
            _timer.Change(after, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task CheckAsync()
    {
        if (!await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            // A check is running; it reschedules when it ends.
            _eventPending = true;
            return;
        }

        var retry = false;
        try
        {
            _eventPending = false;
            retry = !await CheckOnceAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Power source: {ex}");
        }
        finally
        {
            _gate.Release();
            if (_eventPending)
            {
                Schedule(Settle);
            }
            else if (retry && ++_retries <= MaxRetries)
            {
                Schedule(RetryAfter);
            }
            else
            {
                _retries = 0;
                Schedule(Poll);
            }
        }
    }

    /// <summary>Returns false when the agent did not answer, so the change is tried again.</summary>
    private async Task<bool> CheckOnceAsync()
    {
        if (ReadSource() is not { } now)
        {
            return true;
        }

        if (_status.Source != Name(now))
        {
            _status = _status with { Source = Name(now) };
        }

        var settings = PowerSourceSettings.Parse(SettingsStore.Load());
        var decision = PowerSourcePolicy.Decide(settings, _lastSeen, now, _gameMode.Status.Active);
        switch (decision.Action)
        {
            case PowerSourceAction.AfterGame when _gameMode.EndOn(decision.Profile!):
                Remember(now);
                Report(PowerSourcePolicy.AfterGame(now, decision.Profile!.Name), warn: false);
                return true;

            case PowerSourceAction.AfterGame:
                // The game is ending right now: let its restore finish, then apply.
                for (var waited = 0; _gameMode.Status.Active && waited < 60; waited++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                }

                return await ApplyAsync(now, decision.Profile!, settings).ConfigureAwait(false);

            case PowerSourceAction.Apply:
                return await ApplyAsync(now, decision.Profile!, settings).ConfigureAwait(false);

            default:
                Remember(now);
                return true;
        }
    }

    private async Task<bool> ApplyAsync(PowerSource source, GameProfile profile, PowerSourceSettings settings)
    {
        var state = await AgentSteps.ReadStateAsync(_agent).ConfigureAwait(false);
        if (state is null)
        {
            if (_retries >= MaxRetries)
            {
                // Give up for this change; the next plug or unplug tries again.
                Remember(source);
                Report($"{PowerSourcePolicy.EventName(source)}: {profile.Name} not applied, the background service did not answer", warn: true);
            }

            return false;
        }

        var problems = await AgentSteps.RunAsync(_agent, PowerSourcePolicy.Steps(state, profile, settings.PairWindowsPowerMode)).ConfigureAwait(false);
        Remember(source);
        Report(PowerSourcePolicy.Applied(source, profile.Name, problems), warn: problems.Count > 0);

        if (profile.Cooling == "max" && problems.Count == 0)
        {
            _ = SettleBoostAsync(source, profile, settings);
        }

        return true;
    }

    /// <summary>Puts the boost back on if the temperature rule handed it back just after the switch.</summary>
    private async Task SettleBoostAsync(PowerSource source, GameProfile profile, PowerSourceSettings settings)
    {
        await Task.Delay(BoostSettle).ConfigureAwait(false);
        if (_disposed || _lastSeen != source || _gameMode.Status.Active || ReadSource() != source)
        {
            return;
        }

        if (await AgentSteps.ReadStateAsync(_agent).ConfigureAwait(false) is { } state)
        {
            await AgentSteps.RunAsync(_agent, PowerSourcePolicy.Steps(state, profile, settings.PairWindowsPowerMode)).ConfigureAwait(false);
        }
    }

    private void Report(string message, bool warn) =>
        _status = _status with { Seq = ++_seq, Message = message, Warn = warn };

    private static PowerSource? ReadSource() => Forms.SystemInformation.PowerStatus.PowerLineStatus switch
    {
        Forms.PowerLineStatus.Online => PowerSource.PluggedIn,
        Forms.PowerLineStatus.Offline => PowerSource.Battery,
        _ => null,
    };

    private static string Name(PowerSource source) => source == PowerSource.PluggedIn ? "pluggedIn" : "battery";

    private void Remember(PowerSource source)
    {
        if (_lastSeen == source)
        {
            return;
        }

        _lastSeen = source;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(new { lastSeen = source }, AgentProtocol.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still kept for this run; a flip while the laptop is off may then go unnoticed once.
            Debug.WriteLine($"Power source not saved: {ex.Message}");
        }
    }

    private static PowerSource? LoadLastSeen()
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(StateFile));
            return document.RootElement.TryGetProperty("lastSeen", out var value) &&
                   value.ValueKind == JsonValueKind.String &&
                   Enum.TryParse<PowerSource>(value.GetString(), out var source)
                ? source
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // First run, or a damaged file: the first check only notes the source.
            return null;
        }
    }
}
