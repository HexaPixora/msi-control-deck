using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>The lag detective, the one list of games and what Game Mode does when one of them starts; and, as a second view, the history of games.</summary>
internal sealed class GamesPage : UserControl, IDeckPage
{
    private readonly NativeWindow _deck;
    private readonly Section _list = new("\uE8FD", "Your games", flush: true);
    private readonly StackPanel _rows = Ui.Stack();
    private readonly TextBox _name = new TextBox { Tag = "game.exe" }.Styled("Input").Named("Game program name");
    private readonly Button _add;
    private readonly Button _running;
    private readonly Button _browse;
    private readonly RunningApps _gamePicker;
    private readonly CheckBox _enabled;
    private readonly StackPanel _mode = Ui.Stack();
    private readonly Picker _profile = new("Gaming profile");
    private readonly Row _profileRow;
    private readonly List<(CheckBox Switch, Func<GameModeSettings, bool> Value)> _switches = [];
    private readonly StackPanel _closeRows = Ui.Stack();
    private readonly Button _closeAdd;
    private readonly RunningApps _closePicker;
    private readonly OverlayCard _overlay;
    private readonly Segmented _views = new() { Width = 250 };
    private readonly ContentControl _filter = new() { Focusable = false };
    private readonly StackPanel _overview;
    private string _shownGames = "";
    private string _shownClose = "";
    private bool _live;

    public GamesPage(NativeWindow deck)
    {
        _deck = deck;
        _add = Ui.Button("Add", AddTyped).Placed(left: 6);
        _add.Height = 32;
        _running = Ui.Button("Running app", () => _gamePicker!.Toggle(), hint: "Pick a game that is running now", glyph: "\uE710").Placed(left: 8);
        _browse = Ui.Button("Browse…", Browse, hint: "Find the game's .exe", glyph: "\uE838").Placed(left: 6);
        _gamePicker = new RunningApps(deck, app => IsListed(app.ExePath!), app => _ = AddAsync(app.ExePath!, app.Name));
        _name.TextChanged += (_, _) => ShowReady();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _add.IsEnabled)
            {
                AddTyped();
            }
        };

        var field = new DockPanel();
        field.Children.Add(_add.Docked(Dock.Right));
        field.Children.Add(_name);
        var orAdd = Ui.Note("Or add");
        orAdd.VerticalAlignment = VerticalAlignment.Center;
        _list.Body.Children.Add(_rows);
        _list.Body.Children.Add(Ui.Block(Ui.Stack(field, Ui.Line(orAdd, _running, _browse).Placed(top: 8), _gamePicker.Placed(top: 8))));

        _enabled = Ui.Switch("Game Mode", on => Save("enabled", on));
        _profile.Chosen += id => _deck.ChangeSettings(s => SettingsEdit.Set(s, id, "gameMode", "profileId"));
        _profileRow = new Row("Gaming profile", "", _profile);
        _closeAdd = Ui.Button("Running app", () => _closePicker!.Toggle(), glyph: "\uE710");
        _closeAdd.HorizontalAlignment = HorizontalAlignment.Left;
        _closePicker = new RunningApps(
            deck,
            app => deck.Settings.GameMode.CloseApps.Any(a => string.Equals(a.Key, app.Key, StringComparison.OrdinalIgnoreCase)) || IsListed(app.ExePath!),
            app => SaveCloseApps([.. deck.Settings.GameMode.CloseApps, new CloseAppEntry(app.Key, app.Name)]));

        _mode.Children.Add(_profileRow);
        Add("Cooler Boost at once", "Fans to full as soon as the game starts, instead of waiting for the temperature.", "boostAtStart", s => s.BoostAtStart);
        Add("Run games on the RTX GPU", "Sets Windows graphics preference High performance for each game Game Mode sees.", "preferDiscreteGpu", s => s.PreferDiscreteGpu);
        var heading = Ui.Note("Game prep");
        heading.FontWeight = FontWeights.SemiBold;
        _mode.Children.Add(Ui.Block(heading, 8));
        Add("Shut down WSL and Docker", "Runs wsl --shutdown. Frees the memory Linux and Docker hold; unsaved work there is lost.", "shutDownWsl", s => s.ShutDownWsl);
        Add("Free RAM", "After the other steps, the same as Free RAM on Home.", "freeMemory", s => s.FreeMemory);
        _mode.Children.Add(new Row("Close these apps", "Asked to close the same way as the stop button. An app waiting to save is left open."));
        _mode.Children.Add(_closeRows);
        _mode.Children.Add(Ui.Block(Ui.Stack(_closeAdd, _closePicker.Placed(top: 8))));
        var mode = new Section("\uE7FC", "Game Mode", flush: true) { Aside = _enabled };
        mode.Body.Children.Add(Ui.Block(Ui.Note("When a game on the list starts, get the laptop ready for it. When it ends, put everything back.")));
        mode.Body.Children.Add(_mode);

        _list.VerticalAlignment = mode.VerticalAlignment = VerticalAlignment.Top;
        _overlay = new OverlayCard(deck);
        _overview = Ui.Stack(new LagCard(deck, ShowHistory).Placed(bottom: 12), Ui.Columns(Ui.Stack(_list, _overlay.Placed(top: 12)), mode));
        History = new GameHistory(deck);
        History.GamesChanged += ShowFilter;
        _views.Offer("View", [new Choice("overview", "Overview", ""), new Choice("history", "History", "Every time you played")]);
        _views.Chosen += Open;
        var top = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 12) };
        top.Children.Add(_views.Docked(Dock.Left));
        top.Children.Add(_filter.Docked(Dock.Right));
        Content = Ui.Stack(top, _overview, History);
        Open("overview");
        deck.Lag.Changed += ShowGames;
        ShowGames();
    }

    internal GameHistory History { get; }

    public void SetLive(bool live)
    {
        _live = live;
        History.SetLive(live && _views.Value == "history");
    }

    internal void Open(string view)
    {
        _views.Value = view;
        var history = view == "history";
        _overview.ShowIf(!history);
        History.ShowIf(history);
        _filter.ShowIf(history);
        History.SetLive(_live && history);
        if (history && !_live)
        {
            _ = History.LoadAsync(); // Opened behind another window.
        }
    }

    private void ShowHistory()
    {
        Open("history");
        _deck.ScrollToTop(); // Its button is further down on this page.
    }

    /// <summary>The games to choose from: as buttons while they fit, else as a list.</summary>
    private void ShowFilter()
    {
        const string All = "";
        var games = History.Games;
        if (games.Count < 2)
        {
            _filter.Content = null;
            return;
        }

        IReadOnlyList<Choice> choices = [new Choice(All, "All games", ""), .. games];
        var now = History.Game ?? All;
        if (games.Count <= 3 && games.Sum(g => g.Label.Length) <= 48)
        {
            var row = _filter.Content as Segmented;
            if (row is null)
            {
                _filter.Content = row = new Segmented();
                row.Chosen += Filter;
            }

            row.Offer("Game", choices, equal: false);
            row.Value = now;
            return;
        }

        var list = _filter.Content as Picker;
        if (list is null)
        {
            _filter.Content = list = new Picker("Game") { MinWidth = 240 };
            list.Chosen += Filter;
        }

        list.Show(choices, now);

        void Filter(string game)
        {
            History.Game = game == All ? null : game;
            ShowFilter();
        }
    }

    public void Show(StatusReport? status)
    {
        History.ShowSettings();
        _overlay.Show();
        var settings = _deck.Settings.GameMode;
        _enabled.IsChecked = settings.Enabled;
        _mode.Opacity = settings.Enabled ? 1 : 0.6;
        _profile.Show(_deck.ProfileChoices, settings.Profile.Id);
        _profileRow.Hint.Say(PanelChoices.Describe(settings.Profile));
        foreach (var (box, value) in _switches)
        {
            box.IsChecked = value(settings);
        }

        _closeAdd.IsEnabled = settings.CloseApps.Count < GameModeSettings.MaxCloseApps;
        _closePicker.IsFull = !_closeAdd.IsEnabled;
        var close = string.Join('|', settings.CloseApps.Select(a => a.Key));
        if (close != _shownClose)
        {
            _shownClose = close;
            _closeRows.Children.Clear();
            foreach (var app in settings.CloseApps)
            {
                _closeRows.Children.Add(Entry(null, app.Name, app.Key, $"Remove {app.Name}", () => SaveCloseApps(_deck.Settings.GameMode.CloseApps.Where(a => a.Key != app.Key)), true));
            }

            _closePicker.Refresh();
        }
    }

    private void Add(string title, string hint, string name, Func<GameModeSettings, bool> value)
    {
        var box = Ui.Switch(title, on => Save(name, on));
        _switches.Add((box, value));
        _mode.Children.Add(new Row(title, hint, box));
    }

    private void Save(string name, bool on) => _deck.ChangeSettings(s => SettingsEdit.Set(s, on, "gameMode", name));

    private void SaveCloseApps(IEnumerable<CloseAppEntry> apps) => _deck.ChangeSettings(s => SettingsEdit.SetCloseApps(s, apps));

    private bool IsListed(string path) => _deck.Lag.Games.Contains(GameList.Normalize(Path.GetFileName(path)));

    private void ShowReady()
    {
        var ready = _deck.Lag.IsReady;
        _add.IsEnabled = ready && _name.Text.Trim().Length > 0;
        _running.IsEnabled = _browse.IsEnabled = ready;
    }

    private void ShowGames()
    {
        var lag = _deck.Lag;
        ShowReady();
        var games = lag.Games;
        _list.Say(lag.Status is null ? lag.Error is null ? "Loading…" : "Cannot reach the background service" : $"{games.Count} {(games.Count == 1 ? "game" : "games")}");

        // Only rebuilt when something on it changed, so the focus stays where it is.
        var shown = string.Join('|', games.Select(g => $"{g}:{lag.TitleOf(g)}:{lag.InfoOf(g)?.Path}")) + lag.IsReady + (lag.Status is null);
        if (shown == _shownGames)
        {
            return;
        }

        _shownGames = shown;
        _rows.Children.Clear();
        foreach (var game in games)
        {
            var title = lag.TitleOf(game);
            var info = lag.InfoOf(game);
            var row = Entry(
                new AppIcon { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Title = title, Path = info?.Path },
                title,
                $"{game}.exe{(info is { Path: null } ? " · title and logo appear after its next start" : "")}",
                $"Remove {title}",
                () => _ = lag.SetGamesAsync(lag.Games.Where(g => g != game), $"{title} removed from Games"),
                lag.IsReady);
            row.ToolTip = info?.Path;
            _rows.Children.Add(row);
        }

        if (lag.Status is not null && games.Count == 0)
        {
            var none = Ui.Note("No games yet. Add a running one, or browse to its .exe.");
            none.TextAlignment = TextAlignment.Center;
            _rows.Children.Add(Ui.Block(none, 24));
        }

        _gamePicker.Refresh();
    }

    private async void AddTyped()
    {
        var name = GameList.Normalize(_name.Text);
        if (name.Length == 0 || !HasRoomFor(name))
        {
            return;
        }

        if (await _deck.Lag.SetGamesAsync([.. _deck.Lag.Games, name], $"{name}.exe added to Games"))
        {
            _name.Clear();
        }
    }

    private async Task AddAsync(string path, string title)
    {
        var name = GameList.Normalize(Path.GetFileName(path));
        if (!_deck.Lag.IsReady || !HasRoomFor(name))
        {
            return;
        }

        if (_deck.Source.Keeps)
        {
            // First, so the new row has its title and logo at once.
            GameLibrary.Remember(path);
        }

        // With the full path, Game Mode can choose the RTX GPU before the game's first start.
        if (await _deck.Lag.SetGamesAsync([.. _deck.Lag.Games, name], $"{title} added to Games") && _deck.GameMode?.PreferGpuNow(path) is { } problem)
        {
            _deck.Notify(problem, warn: true);
        }
    }

    private bool HasRoomFor(string name)
    {
        var problem = _deck.Lag.Games.Contains(name) ? $"{name}.exe is already on the list"
            : _deck.Lag.Games.Count >= GameList.MaxGames ? $"The list holds up to {GameList.MaxGames} games"
            : null;
        if (problem is not null)
        {
            _deck.Notify(problem, warn: true);
        }

        return problem is null;
    }

    private void Browse()
    {
        if (GameLibrary.Pick(_deck) is { } game)
        {
            _ = AddAsync(game.Path, game.Name);
        }
    }

    private static Border Entry(UIElement? icon, string title, string detail, string removeName, Action remove, bool enabled)
    {
        var row = new DockPanel();
        var button = Ui.IconButton("\uE74D", removeName, remove, style: "RemoveButton").Placed(left: 12);
        button.ToolTip = "Remove";
        button.IsEnabled = enabled;
        row.Children.Add(button.Docked(Dock.Right));
        if (icon is not null)
        {
            row.Children.Add(icon.Docked(Dock.Left));
        }

        var note = Ui.Note(detail);
        note.TextWrapping = TextWrapping.NoWrap;
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        note.ToolTip = detail;
        row.Children.Add(Ui.Stack(Ui.Title(title), note).Placed(left: icon is null ? 0 : 12));
        return Ui.Block(row, 9);
    }
}

/// <summary>The apps running now with a readable path, to pick one from.</summary>
internal sealed class RunningApps : Border
{
    private readonly NativeWindow _deck;
    private readonly Func<AppInfo, bool> _skip;
    private readonly Action<AppInfo> _pick;
    private readonly StackPanel _rows = Ui.Stack();
    private IReadOnlyList<AppInfo>? _apps;
    private string? _error;

    public RunningApps(NativeWindow deck, Func<AppInfo, bool> skip, Action<AppInfo> pick)
    {
        (_deck, _skip, _pick) = (deck, skip, pick);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(0, 4, 0, 4);
        SetResourceReference(BorderBrushProperty, "Line");
        var head = new DockPanel { Margin = new Thickness(12, 0, 4, 2) };
        head.Children.Add(Ui.Button("Done", Toggle, "PlainButton").Docked(Dock.Right));
        var title = Ui.Note("Running apps");
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        Child = Ui.Stack(head, new ScrollViewer { Content = _rows, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        this.ShowIf(false);
    }

    public bool IsFull { get; set; }

    public async void Toggle()
    {
        var open = Visibility != Visibility.Visible;
        this.ShowIf(open);
        if (!open)
        {
            return;
        }

        (_apps, _error) = (null, null);
        Refresh();
        (_apps, _error) = await _deck.Source.AskAsync<IReadOnlyList<AppInfo>>(AgentProtocol.Apps);
        Refresh();
    }

    public void Refresh()
    {
        if (Visibility != Visibility.Visible)
        {
            return;
        }

        _rows.Children.Clear();
        var choices = (_apps ?? []).Where(a => !a.IsProtected && a.ExePath is not null && !_skip(a)).ToArray();
        if (_apps is null || choices.Length == 0)
        {
            _rows.Children.Add(Ui.Note(_error ?? (_apps is null ? "Loading…" : "Nothing else to add."), _error is null ? null : "Warn").Placed(12, 4, 12, 4));
            return;
        }

        foreach (var app in choices)
        {
            var content = new DockPanel();
            content.Children.Add(new AppIcon { Width = 20, Height = 20, Title = app.Name, Path = app.ExePath }.Docked(Dock.Left));
            var file = Ui.Note(Path.GetFileName(app.ExePath!)).Docked(Dock.Right).Placed(left: 8);
            file.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(file);
            var name = new TextBlock { Text = app.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(name.Placed(left: 8));
            var row = new Button { Content = content, Padding = new Thickness(12, 5, 12, 5), IsEnabled = !IsFull }.Styled("StripButton").Named(app.Name);
            row.Click += (_, _) => _pick(app);
            _rows.Children.Add(row);
        }
    }
}
