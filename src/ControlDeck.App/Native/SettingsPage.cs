using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ControlDeck.Core.Display;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>Things set once and left alone: the groups as tabs at the top, which stay in sight, the chosen one under them.</summary>
internal sealed class SettingsPage : UserControl, IDeckPage
{
    private static readonly (string Key, string Label, string Glyph, Func<NativeWindow, SettingsGroup> Create)[] Groups =
    [
        ("general", "General", "\uE713", d => new GeneralGroup(d)),
        ("look", "UI Controls", "\uE790", d => new LookGroup(d)),
        ("profiles", "Profiles", "\uE77B", d => new ProfilesGroup(d)),
        ("fnkeys", "Fn keys", "\uE765", d => new FnKeysGroup(d)),
        ("shortcuts", "Shortcuts", "\uE945", d => new ShortcutsGroup(d)),
        ("notifications", "Notifications", "\uEA8F", d => new NoticesGroup(d)),
        ("screen", "Screen", "\uE706", d => new ScreenGroup(d)),
        ("updates", "Updates", "\uE895", d => new UpdatesGroup(d)),
        ("about", "This laptop", "\uE977", d => new LaptopGroup(d)),
    ];

    private readonly NativeWindow _deck;
    private readonly Dictionary<string, SettingsGroup> _built = [];
    private readonly Dictionary<string, RadioButton> _items = [];
    private readonly SlidingPill _pill = new() { Radius = 13 };
    private readonly ScrollViewer _view = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly ContentControl _host = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _new = new TextBlock { Text = "Update" };
    private SettingsGroup? _group;
    private StatusReport? _status;
    private bool _live;

    public SettingsPage(NativeWindow deck)
    {
        _deck = deck;
        _new.Colour("Brand");
        var row = new UniformGrid { Rows = 1 };
        foreach (var (key, label, glyph, _) in Groups)
        {
            // A new version stands where its tab's name is.
            var name = new TextBlock { Text = label };
            var item = new RadioButton { Content = key == "updates" ? new Grid { Children = { name, _new } } : name, Tag = glyph, GroupName = "SettingsGroups" }.Styled("TabItem").Named(label);
            item.Checked += (_, _) => Switch(key);
            _items[key] = item;
            row.Children.Add(item);
        }

        row.SizeChanged += (_, _) => _pill.Settle();
        var tabs = new Border { Padding = new Thickness(5), Margin = new Thickness(0, 0, 14, 12), Child = new Grid { Children = { _pill, row } } }.Styled("CardBox").Named("Settings");
        _host.Margin = new Thickness(0, 0, 14, 4);
        _view.Content = _host;
        var all = new DockPanel();
        all.Children.Add(tabs.Docked(Dock.Top));
        all.Children.Add(_view);
        Content = all;

        // Room for the scrollbar, which the window's own pages have beside them.
        Margin = new Thickness(0, 0, -14, -16);
        deck.Updates.Changed += ShowNew;
        ShowNew();
        Open("general");
    }

    public bool FillsWindow => true;

    public void Open(string group) => _items[group].IsChecked = true;

    /// <summary>Puts settings in the form for a new profile and asks for its name.</summary>
    public void FillProfile(GameProfile settings) => ((ProfilesGroup)_built["profiles"]).Fill(settings);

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

    private void ShowNew()
    {
        _new.ShowIf(_deck.Updates.Available);
        ((Grid)_new.Parent).Children[0].ShowIf(!_deck.Updates.Available);
    }

    private void Switch(string key)
    {
        _group?.SetLive(false);
        if (!_built.TryGetValue(key, out var group))
        {
            _built[key] = group = Groups.First(g => g.Key == key).Create(_deck);
        }

        _group = group;
        _host.Content = group;
        _pill.MoveTo(_items[key]);
        _view.ScrollToTop();
        group.Show(_status);
        group.SetLive(_live);
        Dispatcher.BeginInvoke(() => Motion.Rise(_host), System.Windows.Threading.DispatcherPriority.Loaded);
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
    private readonly Segmented _speed = new() { Width = 160 };
    private readonly List<(CheckBox Box, Func<PanelSettings, bool> Value)> _switches = [];

    public GeneralGroup(NativeWindow deck)
        : base(deck)
    {
        var section = new Section("\uE713", "General", flush: true);
        _autostart = Ui.Switch("Start with Windows", on => _ = SetAutostartAsync(on));
        _problemBlock = Ui.Block(_problem, 8);
        _speed.Offer("Update speed", [new Choice("normal", "Normal", ""), new Choice("slow", "Slow", "")]);
        _speed.Chosen += speed => deck.ChangeSettings(s => SettingsEdit.Set(s, speed, "refresh"));
        section.Body.Children.Add(new Row("Start with Windows", "Show the tray icon when you sign in. Closing the window also leaves it there.", _autostart));
        section.Body.Children.Add(_problemBlock);
        section.Body.Children.Add(new Row("Update speed", "Slow uses less power; numbers refresh less often.", _speed));
        Add("Set Windows power mode with each mode", "Extreme: Best performance. Balanced: Balanced. Super Battery: Best power efficiency.", "pairWindowsPowerMode", s => s.PairWindowsPowerMode);
        Add("Ask before stopping", "Confirm before an app or service is stopped.", "confirmStop", s => s.ConfirmStop);
        Add("Show protected apps", "Windows and security components. They can never be stopped.", "showProtected", s => s.ShowProtected);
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
    private readonly Section _list = new("\uE77B", "Profiles", flush: true);
    private readonly TextBlock _problem = Ui.Note(colour: "Warn").Placed(right: 10);
    private string _cpuValue = "99";
    private IReadOnlyList<GameProfile>? _shown;

    public ProfilesGroup(NativeWindow deck)
        : base(deck)
    {
        _add = Ui.Button("Add profile", Add, "PrimaryButton", glyph: "\uE710");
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
        _list.Body.Children.Add(_rows);
        _name.Height = 36;
        var end = new DockPanel { LastChildFill = false };
        end.Children.Add(_add.Docked(Dock.Right));
        end.Children.Add(_problem.Docked(Dock.Right));
        var form = new Section("\uE710", "New profile");
        foreach (var part in new FrameworkElement[] { _name, _mode, _cooling, _cpu, end })
        {
            form.Body.Children.Add(part.Placed(top: part == _name ? 0 : part == end ? 13 : 9));
        }

        Content = Ui.Stack(_list, form.Placed(top: 12));
    }

    /// <summary>The settings of now, ready to get a name.</summary>
    public void Fill(GameProfile settings)
    {
        (_mode.Value, _cooling.Value, _cpuValue) = (settings.Mode, settings.Cooling, settings.Cpu ?? "99");
        _cpu.Show(_cpuValue, null);
        Dispatcher.BeginInvoke(() =>
        {
            _name.BringIntoView();
            _name.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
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
        _list.Say($"{profiles.Count} of {GameProfile.BuiltIn.Count + PanelSettings.MaxCustomProfiles}");
        _rows.Children.Clear();
        foreach (var profile in profiles)
        {
            FrameworkElement end = GameProfile.BuiltIn.Contains(profile)
                ? Ui.Badge("Built in", Tone.Normal)
                : Ui.IconButton("\uE74D", $"Remove {profile.Name}", () => Deck.ChangeSettings(s => SettingsEdit.RemoveProfile(s, profile.Id)), style: "RemoveButton");
            _rows.Children.Add(new Row(profile.Name, PanelChoices.Describe(profile), end, ProfileLook.Tile(profile.Id)));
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
    private readonly CheckBox _pictures;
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
        _pictures = Switch("My own pictures", "ownPictures");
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
            popups,
            new Row("My own pictures", "Show the pictures in your key-icons folder, such as those of MSI Center, in place of the app's own tile.", _pictures).ShownIf(KeyPopup.HasPictures),
            lights,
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
        _pictures.IsChecked = keys.OwnPictures;
        _lights.IsChecked = keys.MuteLights;
        _both.IsChecked = keys.EvenWithMsi;
        _popups.IsEnabled = _pictures.IsEnabled = _lights.IsEnabled = _both.IsEnabled = keys.Enabled;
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
        _msi.Text = $"MSI's own key handler is running, so it keeps {kept}. This app takes over once MSI's services are stopped.";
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
