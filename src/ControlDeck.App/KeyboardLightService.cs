using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using ControlDeck.App.Native;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Storage;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>
/// "Keyboard light off on battery": switches it off when the charger goes out
/// and puts its level back when the charger comes in. Off until the user turns
/// it on. The rule is <see cref="KeyboardLight.OnPowerChange"/>. For use on the
/// window's thread.
/// </summary>
internal sealed class KeyboardLightService : IDisposable
{
    /// <summary>A loose plug can flip the source a few times; act once it has held this long.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    /// <summary>After a wake the agent can take a moment to answer.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(15);

    private const int MaxRetries = 8;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ControlDeck",
        $"keyboard-light{(Environment.GetEnvironmentVariable("CONTROLDECK_PIPE") is { Length: > 0 } pipe ? "." + pipe : "")}.json");

    private readonly DeckSource _source;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private Memory _memory;
    private int _retries;
    private bool _busy;

    public KeyboardLightService(DeckSource source)
    {
        _source = source;
        _memory = Read();
        _timer.Tick += (_, _) => _ = CheckAsync();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Schedule(Settle);
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Stop();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.StatusChange or PowerModes.Resume)
        {
            _dispatcher.BeginInvoke(() =>
            {
                _retries = 0;
                Schedule(Settle);
            });
        }
    }

    private void Schedule(TimeSpan after)
    {
        _timer.Stop();
        _timer.Interval = after;
        _timer.Start();
    }

    private async Task CheckAsync()
    {
        _timer.Stop();
        if (_busy)
        {
            Schedule(Settle);
            return;
        }

        bool? now = Forms.SystemInformation.PowerStatus.PowerLineStatus switch
        {
            Forms.PowerLineStatus.Online => true,
            Forms.PowerLineStatus.Offline => false,
            _ => null,
        };
        if (now is not { } pluggedIn || pluggedIn == _memory.PluggedIn)
        {
            return;
        }

        // The first time there is nothing to compare with. Later there is only something to do
        // with the setting on, or with a level waiting to be put back.
        var offOnBattery = _source.Settings().KeyboardLightOffOnBattery;
        if (_memory.PluggedIn is null || (pluggedIn ? _memory.Back is null : !offOnBattery))
        {
            Keep(_memory with { PluggedIn = pluggedIn });
            return;
        }

        _busy = true;
        try
        {
            var (light, error) = await _source.AskAsync<KeyboardLightReport>(AgentProtocol.KeyboardLight);
            if (light is { Level: { } level })
            {
                var (set, back) = KeyboardLight.OnPowerChange(offOnBattery, pluggedIn, level, _memory.Back);
                error = set is { } wanted ? await _source.RunAsync([new AgentStep(AgentProtocol.KeyboardLightSet, $"{wanted}")]) : null;
                if (error is null)
                {
                    Keep(new Memory(pluggedIn, back));
                    return;
                }
            }

            if (++_retries <= MaxRetries)
            {
                Schedule(RetryAfter);
                return;
            }

            PanelLog.Write($"The keyboard light was not changed for the {(pluggedIn ? "charger" : "battery")}: {error ?? light?.Error}");
            Keep(_memory with { PluggedIn = pluggedIn });
        }
        finally
        {
            _busy = false;
        }
    }

    private void Keep(Memory memory)
    {
        _memory = memory;
        try
        {
            SettingsFile.Write(FilePath, JsonSerializer.Serialize(memory, AgentProtocol.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PanelLog.Write($"The keyboard light's level could not be saved: {ex.Message}");
        }
    }

    private static Memory Read()
    {
        try
        {
            return JsonSerializer.Deserialize<Memory>(File.ReadAllText(FilePath), AgentProtocol.Json) ?? new Memory(null, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Memory(null, null); // None yet, or a damaged file.
        }
    }

    /// <param name="PluggedIn">The source seen last, so a flip while the laptop was off counts.</param>
    /// <param name="Back">The level to put back when the charger comes in.</param>
    private sealed record Memory(bool? PluggedIn, int? Back);
}
