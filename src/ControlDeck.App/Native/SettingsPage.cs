using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Display;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>Things set once and left alone: the groups on the left, the chosen one on the right.</summary>
internal sealed class SettingsPage : UserControl, IDeckPage
{
    private static readonly (string Key, string Label, string Glyph, Func<NativeWindow, SettingsGroup> Create)[] Groups =
    [
        ("general", "General", "\uE713", d => new GeneralGroup(d)),
        ("profiles", "Profiles", "\uE77B", d => new ProfilesGroup(d)),
        ("fnkeys", "Fn keys", "\uE765", d => new FnKeysGroup(d)),
        ("shortcuts", "Shortcuts", "\uE945", d => new ShortcutsGroup(d)),
        ("notifications", "Notifications", "\uEA8F", d => new NoticesGroup(d)),
        ("screen", "Screen", "\uE706", d => new ScreenGroup(d)),
        ("updates", "Updates", "\uE895", d => new UpdatesGroup(d)),
        ("about", "This laptop", "\uE946", d => new LaptopGroup(d)),
    ];

    private readonly NativeWindow _deck;
    private readonly Dictionary<string, SettingsGroup> _built = [];
    private readonly Dictionary<string, RadioButton> _items = [];
    private readonly ContentControl _host = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _new = new TextBlock { Text = "New", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private SettingsGroup? _group;
    private StatusReport? _status;
    private bool _live;

    public SettingsPage(NativeWindow deck)
    {
        _deck = deck;
        _new.Colour("Brand");
        var list = Ui.Stack().Named("Settings");
        foreach (var (key, label, glyph, _) in Groups)
        {
            var content = new DockPanel();
            if (key == "updates")
            {
                content.Children.Add(_new.Docked(Dock.Right));
            }

            content.Children.Add(new TextBlock { Text = label });
            var item = new RadioButton { Content = content, Tag = glyph, GroupName = "SettingsGroups" }.Styled("NavItem").Named(label);
            item.Checked += (_, _) => Switch(key);
            _items[key] = item;
            list.Children.Add(item);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 760 });
        list.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(list);
        grid.Children.Add(_host.InColumn(2));
        Content = grid;
        deck.Updates.Changed += ShowNew;
        ShowNew();
        Open("general");
    }

    public void Open(string group) => _items[group].IsChecked = true;

    public void SetLive(bool live)
    {
        _live = live;
        _group?.SetLive(live);
    }

    public void Show(StatusReport? status)
    {
        _status = status;
        _group?.Show(status);
    }

    private void ShowNew() => _new.ShowIf(_deck.Updates.Available);

    private void Switch(string key)
    {
        _group?.SetLive(false);
        if (!_built.TryGetValue(key, out var group))
        {
            _built[key] = group = Groups.First(g => g.Key == key).Create(_deck);
        }

        _group = group;
        _host.Content = group;
        group.Show(_status);
        group.SetLive(_live);
    }
}

/// <summary>One group of settings.</summary>
internal abstract class SettingsGroup(NativeWindow deck) : UserControl
{
    protected NativeWindow Deck => deck;

    public virtual void SetLive(bool live)
    {
    }

    public virtual void Show(StatusReport? status)
    {
    }
}

internal sealed class GeneralGroup : SettingsGroup
{
    private readonly CheckBox _autostart;
    private readonly Border _problemBlock;
    private readonly TextBlock _problem = Ui.Note(colour: "Warn");
    private readonly Segmented _theme = new() { Width = 224 };
    private readonly Segmented _speed = new() { Width = 160 };
    private readonly List<(CheckBox Box, Func<PanelSettings, bool> Value)> _switches = [];

    public GeneralGroup(NativeWindow deck)
        : base(deck)
    {
        var section = new Section("\uE713", "General", flush: true);
        _autostart = Ui.Switch("Start with Windows", on => _ = SetAutostartAsync(on));
        _problemBlock = Ui.Block(_problem, 8);
        _theme.Offer("Theme", [new Choice("dark", "Dark", ""), new Choice("light", "Light", ""), new Choice("system", "System", "The same as Windows")]);
        _theme.Chosen += theme => deck.ChangeSettings(s => SettingsEdit.Set(s, theme, "theme"));
        _speed.Offer("Update speed", [new Choice("normal", "Normal", ""), new Choice("slow", "Slow", "")]);
        _speed.Chosen += speed => deck.ChangeSettings(s => SettingsEdit.Set(s, speed, "refresh"));
        section.Body.Children.Add(new Row("Start with Windows", "Show the tray icon when you sign in. Closing the window also leaves it there.", _autostart));
        section.Body.Children.Add(_problemBlock);
        section.Body.Children.Add(new Row("Theme", null, _theme));
        Add("Windows accent colour", "Buttons, switches and links in the colour you chose in Windows. The graphs keep their own.", "windowsAccent", s => s.WindowsAccent);
        section.Body.Children.Add(new Row("Update speed", "Slow uses less power; numbers refresh less often.", _speed));
        Add("Set Windows power mode with each mode", "Extreme: Best performance. Balanced: Balanced. Super Battery: Best power efficiency.", "pairWindowsPowerMode", s => s.PairWindowsPowerMode);
        Add("Ask before stopping", "Confirm before an app or service is stopped.", "confirmStop", s => s.ConfirmStop);
        Add("Show protected apps", "Windows and security components. They can never be stopped.", "showProtected", s => s.ShowProtected);
        Add("Show memory on Home", "The memory bar and the Free RAM button.", "showMemory", s => s.ShowMemory);
        Content = section;

        void Add(string title, string hint, string name, Func<PanelSettings, bool> value)
        {
            var box = Ui.Switch(title, on => deck.ChangeSettings(s => SettingsEdit.Set(s, on, name)));
            _switches.Add((box, value));
            section.Body.Children.Add(new Row(title, hint, box));
        }
    }

    public override void Show(StatusReport? status)
    {
        var settings = Deck.Settings;
        if (_autostart.IsEnabled)
        {
            _autostart.IsChecked = Deck.Source.IsSample || SettingsStore.Autostart;
        }

        _problemBlock.ShowIf(_problem.Text.Length > 0);
        _theme.Value = settings.Theme;
        _speed.Value = settings.SlowRefresh ? "slow" : "normal";
        foreach (var (box, value) in _switches)
        {
            box.IsChecked = value(settings);
        }
    }

    private async Task SetAutostartAsync(bool on)
    {
        _autostart.IsEnabled = false;
        var (result, error) = await Deck.Source.AskAsync<ActionResult>(AgentProtocol.Autostart, on ? "on" : "off");
        _problem.Text = result is { Applied: true } ? "" : result?.Message ?? error ?? "";
        _autostart.IsEnabled = true;
        Show(null);
    }
}

/// <summary>Lists the profiles and lets the user add or remove their own.</summary>
internal sealed class ProfilesGroup : SettingsGroup
{
    private readonly StackPanel _rows = Ui.Stack();
    private readonly TextBox _name = new TextBox { Tag = "Name, for example Gaming", MaxLength = 18 }.Styled("Input").Named("Profile name");
    private readonly Segmented _mode = new() { Value = "balanced" };
    private readonly Segmented _cooling = new() { Value = "auto" };
    private readonly CpuChoice _cpu = new("New profile: CPU speed");
    private readonly Button _add;
    private readonly TextBlock _problem = Ui.Note(colour: "Warn").Placed(left: 8);
    private string _cpuValue = "99";
    private IReadOnlyList<GameProfile>? _shown;

    public ProfilesGroup(NativeWindow deck)
        : base(deck)
    {
        _add = Ui.Button("Add profile", Add);
        _problem.VerticalAlignment = VerticalAlignment.Center;
        _name.TextChanged += (_, _) => ShowAdd();
        _mode.Offer("New profile: performance", PanelChoices.Modes);
        _mode.Chosen += mode => _mode.Value = mode;
        _cooling.Offer("New profile: cooling", PanelChoices.Coolings);
        _cooling.Chosen += cooling => _cooling.Value = cooling;
        _cpu.Chosen += cpu =>
        {
            _cpuValue = cpu;
            _cpu.Show(cpu, null);
        };
        _cpu.Show(_cpuValue, null);
        var section = new Section("\uE77B", "Profiles", flush: true);
        section.Body.Children.Add(_rows);
        section.Body.Children.Add(Ui.Block(Ui.Stack(
            Ui.Title("New profile"), _name.Placed(top: 8), _mode.Placed(top: 8), _cooling.Placed(top: 8), _cpu.Placed(top: 8), Ui.Line(_add, _problem).Placed(top: 8))));
        Content = section;
    }

    public override void Show(StatusReport? status)
    {
        ShowAdd();
        var profiles = Deck.Settings.Profiles;
        if (_shown is not null && _shown.SequenceEqual(profiles))
        {
            return;
        }

        _shown = profiles;
        _rows.Children.Clear();
        foreach (var profile in profiles)
        {
            FrameworkElement end = GameProfile.BuiltIn.Contains(profile)
                ? Ui.Note("Built in")
                : Ui.IconButton("\uE74D", $"Remove {profile.Name}", () => Deck.ChangeSettings(s => SettingsEdit.RemoveProfile(s, profile.Id)));
            _rows.Children.Add(new Row(profile.Name, PanelChoices.Describe(profile), end));
        }
    }

    private void ShowAdd()
    {
        var name = _name.Text.Trim();
        var problem = Deck.Settings.CustomProfiles.Count() >= PanelSettings.MaxCustomProfiles ? $"You can keep up to {PanelSettings.MaxCustomProfiles} of your own profiles."
            : Deck.Settings.Profiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ? "A profile with that name already exists."
            : null;
        _problem.Say(name.Length > 0 ? problem : null);
        _add.IsEnabled = name.Length > 0 && problem is null;
    }

    private void Add()
    {
        var profile = new GameProfile($"custom-{DateTimeOffset.Now.ToUnixTimeMilliseconds()}", _name.Text.Trim(), _mode.Value!, _cooling.Value!, _cpuValue);
        _name.Clear();
        Deck.ChangeSettings(s => SettingsEdit.AddProfile(s, profile));
    }
}

/// <summary>What the tray app does with the laptop's MSI keys.</summary>
internal sealed class FnKeysGroup : SettingsGroup
{
    private static readonly Dictionary<string, string> KeyNames = new()
    {
        ["MicMute"] = "Microphone (Fn+F5)",
        ["Camera"] = "Camera (Fn+F6)",
        ["ModeKey"] = "Mode (Fn+F7)",
        ["KeyboardBacklight"] = "Keyboard light (Fn+F8)",
        ["FnLock"] = "Fn lock (Fn+Esc)",
        ["FnPressed"] = "Fn",
    };

    private readonly Poll _poll;
    private readonly TextBlock _deaf = Ui.Note(colour: "Warn");
    private readonly Border _deafBlock;
    private readonly TextBlock _msi = Ui.Note();
    private readonly Border _msiBlock;
    private readonly CheckBox _enabled;
    private readonly CheckBox _popups;
    private readonly CheckBox _lights;
    private readonly CheckBox _both;
    private readonly TextBlock _lightsNow = Ui.Note();
    private readonly TextBlock _lightsProblem = Ui.Note(colour: "Warn");
    private readonly TextBlock _firmware = Ui.Note("Reading the keyboard registers…");
    private readonly TextBlock _lastKey = Ui.Note();
    private readonly Button _again;

    public FnKeysGroup(NativeWindow deck)
        : base(deck)
    {
        _poll = new Poll(TimeSpan.FromSeconds(3), () =>
        {
            ShowKeys();
            return Task.CompletedTask;
        });
        _deafBlock = Ui.Block(_deaf, 8);
        _msiBlock = Ui.Block(_msi, 8);
        _enabled = Switch("Handle Fn keys", "enabled");
        _popups = Switch("Show popups", "popups");
        _lights = Switch("Mute lights", "muteLights");
        _both = Switch("Also while MSI runs", "evenWithMsi");
        _again = Ui.IconButton("\uE72C", "Read the keyboard registers again", () => _ = ReadAsync());
        _again.VerticalAlignment = VerticalAlignment.Center;

        var popups = new Row("Show popups", "Microphone, camera, mode, keyboard light, Fn lock, touchpad, Caps Lock and Num Lock. Also for shortcuts and the tray menu.", _popups);
        var sample = Ui.Button("Show a sample", () => deck.FnKeys?.ShowSample(), "PlainButton");
        sample.HorizontalAlignment = HorizontalAlignment.Left;
        sample.Height = 22;
        sample.Padding = new Thickness(6, 0, 6, 0);
        sample.SetResourceReference(ForegroundProperty, "Brand");
        sample.IsEnabled = deck.FnKeys is not null;
        popups.Extra.Children.Add(sample.Placed(-6, 2));
        var lights = new Row(
            "Mute lights",
            "Keeps the lights on F1 and F5 in step with the speaker and microphone mute. Writes one bit in the firmware (bit 1 of 0x2D and 0x2C), as MSI's service did.",
            _lights);
        lights.Extra.Children.Add(_lightsNow);
        lights.Extra.Children.Add(_lightsProblem);

        var foot = new DockPanel();
        foot.Children.Add(_again.Docked(Dock.Right));
        foot.Children.Add(Ui.Stack(_firmware, _lastKey));
        var section = new Section("\uE765", "Fn keys", flush: true);
        foreach (var part in new UIElement[]
        {
            _deafBlock, _msiBlock,
            new Row("Handle Fn keys", "Fn+F5 mutes the microphone and Fn+F7 switches mode, as MSI Center did.", _enabled),
            popups, lights,
            new Row("Also while MSI runs", "Act even while MSI's own handler runs. Both then react to each key, so the microphone is muted and unmuted again.", _both),
            Ui.Block(foot, 8),
        })
        {
            section.Body.Children.Add(part);
        }

        Content = section;
        ShowKeys();
    }

    public override void SetLive(bool live)
    {
        _poll.Run(live);
        if (live)
        {
            _ = ReadAsync();
        }
    }

    public override void Show(StatusReport? status)
    {
        var keys = Deck.Settings.FnKeys;
        _enabled.IsChecked = keys.Enabled;
        _popups.IsChecked = keys.Popups;
        _lights.IsChecked = keys.MuteLights;
        _both.IsChecked = keys.EvenWithMsi;
        _popups.IsEnabled = _lights.IsEnabled = _both.IsEnabled = keys.Enabled;
        ShowKeys();
    }

    private CheckBox Switch(string title, string name) => Ui.Switch(title, on => Deck.ChangeSettings(s => SettingsEdit.Set(s, on, "fnKeys", name)));

    private void ShowKeys()
    {
        var status = Deck.FnKeys?.Status;
        var keys = Deck.Settings.FnKeys;
        _deaf.Text = status is { Listening: false } ? status.Error ?? "The keyboard events are not being received." : "";
        _deafBlock.ShowIf(_deaf.Text.Length > 0);
        var kept = status is null || !keys.Enabled || keys.EvenWithMsi ? null
            : status is { MsiBroker: true, MsiCenter: true } ? "the microphone and mode keys and its popups"
            : status.MsiBroker ? "the microphone key and its popups"
            : status.MsiCenter ? "the mode key"
            : null;
        _msi.Text = $"MSI's own key handler is running, so it keeps {kept}. Control Deck takes over once MSI's services are stopped.";
        _msiBlock.ShowIf(kept is not null);
        _lightsProblem.Say(status?.LightsProblem);
        _lastKey.Say(status?.LastKey is { } key ? $"Last key: {KeyNames.GetValueOrDefault(key, key)}{(status.LastKeyAt is { } at ? $", {at.LocalDateTime:HH:mm:ss}" : "")}." : null);
    }

    /// <summary>One read of the keyboard registers through the agent. Reads only.</summary>
    private async Task ReadAsync()
    {
        _again.IsEnabled = false;
        var (registers, error) = await Deck.Source.AskAsync<KeyRegisters>(AgentProtocol.FnKeys, seconds: 20);
        _again.IsEnabled = true;
        _firmware.Text = registers is { Available: true }
            ? $"Firmware: Fn lock {KeyRegisters.OnOff(registers.FnLock)}, MSI's software flag {(registers.MsiFlag == true ? "set" : "clear")}."
            : $"Firmware not read: {registers?.Error ?? error ?? "not available"}.";
        _lightsNow.Say(registers is { Available: true } ? $"Now: speaker light {KeyRegisters.OnOff(registers.SpeakerLight)}, microphone light {KeyRegisters.OnOff(registers.MicLight)}." : null);
    }
}

/// <summary>The built-in screen's colours.</summary>
internal sealed class ScreenGroup : SettingsGroup
{
    private readonly Segmented _colour = new() { Width = 144 };
    private readonly TextBlock _note = Ui.Note(colour: "Warn").Placed(top: 4);

    public ScreenGroup(NativeWindow deck)
        : base(deck)
    {
        _colour.Offer("Screen colour", [new Choice("default", "Default", "The screen's own colours"), new Choice("warm", "Warm", "Less blue, like MSI's Anti-Blue")]);
        _colour.Chosen += Choose;
        var row = new Row("Screen colour", "Warm cuts blue light on the built-in screen. Default puts its own colours back.", _colour);
        row.Extra.Children.Add(_note);
        var night = new DockPanel();
        night.Children.Add(Ui.Button("Night light", OpenNightLight, glyph: "\uE708").Docked(Dock.Right).Placed(left: 12));
        var hint = Ui.Note("For a schedule or a stronger tint, use Windows Night light. Turn Warm off while Night light is on.");
        hint.VerticalAlignment = VerticalAlignment.Center;
        night.Children.Add(hint);
        var section = new Section("\uE706", "Screen", flush: true);
        section.Body.Children.Add(row);
        section.Body.Children.Add(Ui.Block(night));
        Content = section;
    }

    public override void Show(StatusReport? status)
    {
        var now = Deck.ScreenColour?.Status;
        _colour.Value = now?.Mode ?? Deck.Settings.ScreenColour;
        _colour.IsEnabled = now?.Available ?? Deck.Source.IsSample;
        _note.Say(now?.Message);
    }

    private void Choose(string colour)
    {
        if (!ScreenColour.TryParse(colour, out var mode))
        {
            return;
        }

        if (Deck.ScreenColour?.Set(mode) is { } problem)
        {
            Deck.Notify(problem, warn: true);
        }
        else if (Deck.ChangeSettings(s => SettingsEdit.Set(s, colour, "screenColour")))
        {
            Deck.Notify(mode == ScreenColourMode.Warm ? "Screen colour: Warm. Pick Default to undo." : "Screen colour: Default", warn: false);
        }

        Show(null);
    }

    private void OpenNightLight()
    {
        try
        {
            // Windows' own setting, for a schedule or a stronger warm tint.
            Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Deck.Notify("Night light settings did not open", warn: true);
        }
    }
}
