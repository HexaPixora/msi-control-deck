using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.FnKeys;
using ControlDeck.Core.Ipc;
using Microsoft.Win32;

namespace ControlDeck.App;

/// <summary>What the panel shows about the Fn keys.</summary>
internal sealed record FnKeyStatus(
    bool Listening,
    string? Error,
    bool MsiBroker,
    bool MsiCenter,
    string? LastKey,
    DateTimeOffset? LastKeyAt,
    string? LightsProblem);

/// <summary>
/// Handles the laptop's MSI keys in place of MSI's own services.
/// The firmware reports them through the WMI event <c>MSI_Event</c>, which the
/// signed-in user can receive (checked on the laptop 2026-12-11), so this runs
/// in the tray app: the microphone mute must be set for the user's own audio
/// session anyway. The firmware is only touched through the agent.
///
/// Fn+F5 mutes the microphone, Fn+F7 switches to the next mode; the camera,
/// keyboard light and Fn lock are switched by the firmware itself and only get
/// a popup. The touchpad key and Caps/Num Lock are Windows' own keys, watched
/// for their popups. While MSI's handlers run, Control Deck leaves their keys
/// to them unless the user asks for both.
/// </summary>
internal sealed class FnKeyService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SettingsInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MsiInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LightsRetry = TimeSpan.FromSeconds(30);

    private const string TouchpadKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status";

    private readonly Dispatcher _ui;
    private readonly AgentClient _agent = new();
    private readonly DispatcherTimer _poll;
    private ManagementEventWatcher? _watcher;
    private KeyPopup? _popup;
    private string? _watchError;

    private FnKeySettings _settings = FnKeySettings.Default;
    private bool _dark = true;
    private DateTimeOffset _settingsAt = DateTimeOffset.MinValue;
    private MsiPresence _msi = MsiPresence.None;
    private DateTimeOffset _msiAt = DateTimeOffset.MinValue;

    private int? _touchpad;
    private bool? _caps;
    private bool? _num;
    private int _tick;

    private bool? _micLightSent;
    private bool? _speakerLightSent;
    private bool _lightsBusy;
    private DateTimeOffset _lightsRetryAt = DateTimeOffset.MinValue;
    private string? _lightsProblem;

    private bool _modeBusy;
    private int _modeSteps;
    private PerformanceMode? _wantedMode;

    /// <summary>MSI writes the mode well within this; a further press starts the wait again.</summary>
    private static readonly TimeSpan MsiModeDelay = TimeSpan.FromSeconds(3);
    private int _msiModePresses;

    private string? _lastKey;
    private DateTimeOffset? _lastKeyAt;

    public FnKeyService(Dispatcher ui)
    {
        _ui = ui;
        _poll = new DispatcherTimer(PollInterval, DispatcherPriority.Background, (_, _) => Poll(), ui);
        _poll.Start();
        StartWatcher();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public FnKeyStatus Status => new(
        _watcher is not null, _watchError, _msi.Broker, _msi.Center, _lastKey, _lastKeyAt, _lightsProblem);

    /// <summary>The panel saved its settings: read them on the next tick.</summary>
    public void SettingsChanged()
    {
        _settingsAt = DateTimeOffset.MinValue;
        _lightsRetryAt = DateTimeOffset.MinValue;
        _micLightSent = null;
        _speakerLightSent = null;
    }

    /// <summary>A sample popup, so the user can see what the keys will show.</summary>
    public void ShowSample() => Present(FnPopups.Mode(PerformanceMode.Middle), force: true);

    /// <summary>A popup for a change made from the tray menu or with a shortcut.</summary>
    public void ShowPopup(FnPopup popup, bool force)
    {
        RefreshSettings();
        Present(popup, force);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
        {
            return;
        }

        // MSI's broker restarts its watcher and re-syncs the lights after sleep; so does this.
        _ui.BeginInvoke(() =>
        {
            StopWatcher();
            StartWatcher();
            _micLightSent = null;
            _speakerLightSent = null;
            _lightsRetryAt = DateTimeOffset.MinValue;
        });
    }

    private void StartWatcher()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();
            var watcher = new ManagementEventWatcher(scope, new WqlEventQuery("SELECT * FROM MSI_Event"));
            watcher.EventArrived += (_, e) =>
            {
                try
                {
                    var raw = Convert.ToUInt32(e.NewEvent["MSIEvt"], System.Globalization.CultureInfo.InvariantCulture);
                    _ui.BeginInvoke(() => OnKey(raw));
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ManagementException)
                {
                    // An event without a usable code: nothing to do.
                }
            };
            watcher.Start();
            _watcher = watcher;
            _watchError = null;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            _watcher = null;
            _watchError = $"The keyboard events could not be received: {ex.Message}";
        }
    }

    private void StopWatcher()
    {
        try
        {
            _watcher?.Stop();
            _watcher?.Dispose();
        }
        catch (Exception ex) when (ex is ManagementException or COMException)
        {
            // Already gone.
        }

        _watcher = null;
    }

    private void OnKey(uint raw)
    {
        RefreshSettings();
        RefreshMsi(force: true);
        var key = FnKeyMap.Decode(raw);
        _lastKey = key.Key == FnKey.Unknown ? $"code {key.Code}" : key.Key.ToString();
        _lastKeyAt = DateTimeOffset.Now;

        var action = FnKeyPlanner.Plan(key, _settings, _msi);
        if (key.Key == FnKey.ModeKey && action == FnAction.None && _msi.Center)
        {
            _ = KeepMsiModeAsync();
            return;
        }

        switch (action)
        {
            case FnAction.ToggleMic:
                var muted = AudioMute.ToggleMic();
                if (muted is null)
                {
                    Present(FnPopups.Problem("No microphone found"));
                    return;
                }

                Present(FnPopups.Mic(muted.Value));
                SyncLights();
                return;

            case FnAction.NextMode:
                _ = StepModeAsync();
                return;

            case FnAction.Show:
                switch (key.Key)
                {
                    case FnKey.Camera:
                        Present(FnPopups.Camera(key.On ?? true));
                        break;
                    case FnKey.KeyboardBacklight:
                        Present(FnPopups.KeyboardLight());
                        break;
                    case FnKey.FnLock:
                        Present(FnPopups.FnLock(null));
                        _ = ShowFnLockStateAsync();
                        break;

                    // The touchpad popup comes from Windows' own setting (see Poll), which this laptop's key changes.
                }

                return;
        }
    }

    /// <summary>
    /// The mode key: the popup shows the next mode at once, the agent's write
    /// (which reads the firmware before and after) follows. Presses that arrive
    /// meanwhile keep stepping, and only the last mode chosen is written.
    /// </summary>
    private async Task StepModeAsync()
    {
        if (_modeBusy)
        {
            if (_wantedMode is { } wanted)
            {
                _wantedMode = FnKeyMap.NextMode(wanted);
                Present(FnPopups.Mode(_wantedMode.Value));
            }
            else
            {
                _modeSteps++;
            }

            return;
        }

        _modeBusy = true;
        _modeSteps = 1;
        try
        {
            var target = await ReadModeAsync();
            for (; _modeSteps > 0; _modeSteps--)
            {
                target = FnKeyMap.NextMode(target);
            }

            _wantedMode = target;
            Present(FnPopups.Mode(target));

            while (true)
            {
                var writing = _wantedMode.Value;
                var arg = KeptSettings.ModeArg(writing) + (_settings.PairWindowsPowerMode ? "" : ";firmware-only");
                var reply = await _agent.SendAsync(AgentProtocol.PerformanceMode, TimeSpan.FromSeconds(30), arg);
                var applied = reply.Ok && reply.Data is { } data && data.TryGetProperty("applied", out var a) && a.ValueKind == JsonValueKind.True;
                if (!applied)
                {
                    Present(FnPopups.Problem($"{FnKeyMap.ModeName(writing)} was not set"));
                }

                if (_wantedMode == writing)
                {
                    break;
                }
            }
        }
        finally
        {
            _modeBusy = false;
            _wantedMode = null;
            _modeSteps = 0;
        }
    }

    /// <summary>
    /// MSI Center switches the mode for this press. Once it has, the agent records
    /// the new mode as the user's choice, so a restart does not bring the old one back.
    /// </summary>
    private async Task KeepMsiModeAsync()
    {
        var press = ++_msiModePresses;
        await Task.Delay(MsiModeDelay);
        if (press == _msiModePresses)
        {
            await _agent.SendAsync(AgentProtocol.KeepMode, TimeSpan.FromSeconds(30));
        }
    }

    private async Task<PerformanceMode> ReadModeAsync()
    {
        var reply = await _agent.SendAsync(AgentProtocol.Status, TimeSpan.FromSeconds(5));
        if (reply.Ok && reply.Data is { } data &&
            data.TryGetProperty("firmware", out var firmware) &&
            firmware.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Object &&
            state.TryGetProperty("performanceMode", out var mode) &&
            Enum.TryParse<PerformanceMode>(mode.GetString(), out var parsed))
        {
            return parsed;
        }

        return PerformanceMode.Unknown;
    }

    /// <summary>Fn lock is switched by the firmware; its state is read back from 0xD9 through the agent (a read).</summary>
    private async Task ShowFnLockStateAsync()
    {
        var reply = await _agent.SendAsync(AgentProtocol.FnKeys, TimeSpan.FromSeconds(10));
        if (reply.Ok && reply.Data is { } data && data.TryGetProperty("fnLock", out var fnLock) &&
            fnLock.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            Present(FnPopups.FnLock(fnLock.GetBoolean()));
        }
    }

    private void Poll()
    {
        _tick++;
        RefreshSettings();
        RefreshMsi(force: false);
        var popups = FnKeyPlanner.ShowsPopup(_settings, _msi);

        // Touchpad (Windows' own Win+Ctrl+F24 shortcut on this laptop).
        var touchpad = Registry.GetValue(TouchpadKey, "Enabled", null) is int enabled ? enabled : (int?)null;
        if (touchpad is not null && _touchpad is not null && touchpad != _touchpad && popups)
        {
            Present(FnPopups.Touchpad(touchpad != 0));
        }

        _touchpad = touchpad;

        var caps = (GetKeyState(VkCapital) & 1) != 0;
        var num = (GetKeyState(VkNumLock) & 1) != 0;
        if (_caps is not null && caps != _caps && popups)
        {
            Present(FnPopups.CapsLock(caps));
        }

        if (_num is not null && num != _num && popups)
        {
            Present(FnPopups.NumLock(num));
        }

        _caps = caps;
        _num = num;

        if (_tick % 2 == 0)
        {
            SyncLights();
        }
    }

    /// <summary>Keeps the F5 and F1 lights in step with the Windows mute state, when the user turned this on.</summary>
    private async void SyncLights()
    {
        if (!FnKeyPlanner.SyncsLights(_settings) || _lightsBusy || DateTimeOffset.Now < _lightsRetryAt)
        {
            return;
        }

        var mic = AudioMute.MicMuted;
        var speaker = AudioMute.SpeakerMuted;
        if ((mic is null || mic == _micLightSent) && (speaker is null || speaker == _speakerLightSent))
        {
            return;
        }

        _lightsBusy = true;
        try
        {
            if (mic is { } m && m != _micLightSent)
            {
                if (await SetLightAsync(m ? "mic-on" : "mic-off"))
                {
                    _micLightSent = m;
                }
            }

            if (speaker is { } s && s != _speakerLightSent && DateTimeOffset.Now >= _lightsRetryAt)
            {
                if (await SetLightAsync(s ? "speaker-on" : "speaker-off"))
                {
                    _speakerLightSent = s;
                }
            }
        }
        finally
        {
            _lightsBusy = false;
        }
    }

    private async Task<bool> SetLightAsync(string arg)
    {
        var reply = await _agent.SendAsync(AgentProtocol.MuteLight, TimeSpan.FromSeconds(15), arg);
        var applied = reply.Ok && reply.Data is { } data && data.TryGetProperty("applied", out var a) && a.ValueKind == JsonValueKind.True;
        if (applied)
        {
            _lightsProblem = null;
            return true;
        }

        _lightsProblem = reply.Error ??
            (reply.Data is { } d && d.TryGetProperty("message", out var message) ? message.GetString() : null) ??
            "The light was not changed.";
        _lightsRetryAt = DateTimeOffset.Now + LightsRetry;
        return false;
    }

    private void RefreshSettings()
    {
        if (DateTimeOffset.Now - _settingsAt < SettingsInterval)
        {
            return;
        }

        _settingsAt = DateTimeOffset.Now;
        var root = SettingsStore.Load();
        _settings = FnKeySettings.Parse(root);
        var theme = root.TryGetProperty("theme", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "dark";
        _dark = theme switch
        {
            "light" => false,
            "system" => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0,
            _ => true,
        };
    }

    private void RefreshMsi(bool force)
    {
        if (!force && DateTimeOffset.Now - _msiAt < MsiInterval)
        {
            return;
        }

        _msiAt = DateTimeOffset.Now;
        _msi = new MsiPresence(Running("OmApSvcBroker"), Running("MSI.CentralServer"));
    }

    private static bool Running(string processName)
    {
        var found = Process.GetProcessesByName(processName);
        foreach (var process in found)
        {
            process.Dispose();
        }

        return found.Length > 0;
    }

    private void Present(FnPopup popup, bool force = false)
    {
        if (!force && !_settings.Popups)
        {
            return;
        }

        _popup ??= new KeyPopup();
        _popup.Present(popup, _dark);
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _poll.Stop();
        StopWatcher();
        _popup?.Close();
    }

    private const int VkCapital = 0x14;
    private const int VkNumLock = 0x90;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);
}
