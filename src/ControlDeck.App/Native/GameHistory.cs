using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>
/// Each time a listed game was played: the list at the left, one session or two
/// side by side at the right. The background service saves them; this only
/// shows them, and asks for them while it is in sight.
/// </summary>
internal sealed class GameHistory : ContentControl
{
    private readonly NativeWindow _deck;
    private readonly Dictionary<string, GameSession> _whole = []; // With their minutes, as far as they were opened.
    private readonly List<SessionEntry> _entries = [];
    private readonly StackPanel _list = Ui.Stack();
    private readonly ScrollViewer _scroller;
    private readonly StackPanel _pane = Ui.Stack();
    private readonly CheckBox _save;
    private readonly CheckBox _count;
    private readonly Row _countRow;
    private readonly ContentControl _clear = new() { Focusable = false };
    private readonly Border _keep;
    private readonly TextBlock _emptyTitle = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _emptyText = Ui.Note();
    private readonly StackPanel _emptyRoom;
    private readonly StackPanel _left;
    private readonly Grid _columns;
    private GameSessionsReport? _report;
    private string? _game;
    private string? _chosen;
    private string? _second;
    private bool _comparing;
    private string _oneView = SessionPlot.Fps;
    private string _twoView = SessionPlot.Fps;
    private string _titles = "";
    private bool _live;
    private bool? _recording;

    public GameHistory(NativeWindow deck)
    {
        _deck = deck;
        Focusable = false;
        _scroller = new ScrollViewer { Content = _list, MaxHeight = 452, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 0, 0, 6) };
        _scroller.PreviewMouseWheel += LetThePageScroll;

        _save = Ui.Switch("Save game sessions", on => _ = ChangeAsync(AgentProtocol.GameHistorySet, on ? "on" : "off", on ? "Game sessions are saved" : "Game sessions are no longer saved"));
        _count = Ui.Switch("Count FPS for the history", on => _deck.ChangeSettings(s => SettingsEdit.Set(s, on, "gameHistory", "countFps")));
        _countRow = new Row("Count FPS", "Only while the game is in front.", _count);
        var first = new Row("Save game sessions", "Listed games, from 3 minutes.", _save) { BorderThickness = default };
        _keep = new Border { Child = Ui.Stack(first, _countRow, _clear) }.Styled("CardBox");

        var glyph = Ui.Glyph("", 30, "MutedText");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyText.TextAlignment = TextAlignment.Center;
        _emptyRoom = Ui.Stack(new Border { Padding = new Thickness(30, 54, 30, 54), Child = Ui.Stack(glyph, _emptyTitle.Placed(top: 12), _emptyText.Placed(top: 6)) }.Styled("CardBox").Placed(bottom: 12));
        _left = Ui.Stack(new Border { Child = _scroller }.Styled("CardBox").Named("Game sessions").Placed(bottom: 12));
        _columns = Ui.Columns(_left, _pane, new GridLength(292));
        Content = Ui.Stack(_emptyRoom.ShownIf(false), _columns.ShownIf(false)); // Nothing before the first answer.
        deck.Lag.Changed += OnLagChanged;
    }

    /// <summary>Other games are in the list than before, or their titles became known.</summary>
    public event Action? GamesChanged;

    /// <summary>The games in the history with their titles, the one played last first.</summary>
    public IReadOnlyList<Choice> Games => [.. (_report?.Sessions ?? []).Select(s => s.Game).Distinct().Select(g => new Choice(g, _deck.Lag.TitleOf(g), ""))];

    /// <summary>Only this game's sessions; null for all.</summary>
    public string? Game
    {
        get => _game;
        set
        {
            _game = value;
            (_comparing, _second) = (false, null);
            ShowList();
        }
    }

    public void SetLive(bool live)
    {
        if (live && !_live)
        {
            _ = LoadAsync();
        }

        _live = live;
    }

    public void ShowSettings()
    {
        _count.IsChecked = _deck.Settings.CountFps;
        _save.IsChecked = _report?.Saving ?? true;
        _save.IsEnabled = _report is not null;
        _countRow.Opacity = _report?.Saving == false ? 0.6 : 1;
    }

    /// <summary>Opens a session, or puts it beside the first one while two are compared.</summary>
    internal void Pick(string id)
    {
        if (!_comparing)
        {
            _chosen = id;
        }
        else if (id == _second)
        {
            _second = null;
        }
        else if (id != _chosen)
        {
            _second = id;
        }

        Mark();
        ShowPane();
    }

    internal void Compare()
    {
        (_comparing, _second) = (true, null);
        Mark();
        ShowPane();
    }

    internal void View(string view)
    {
        (_oneView, _twoView) = (view, view);
        ShowPane();
    }

    internal async Task LoadAsync()
    {
        var (report, error) = await _deck.Source.AskAsync<GameSessionsReport>(AgentProtocol.GameSessions);
        if (report is not null || _report is null)
        {
            Take(report, error);
        }

        // Else what is shown stays; the window itself says that the service does not answer.
    }

    private void Take(GameSessionsReport? report, string? error = null)
    {
        _report = report;
        if (_game is not null && Games.All(g => g.Value != _game))
        {
            _game = null;
        }

        _deck.Lag.LookUp(Games.Select(g => g.Value));
        _emptyTitle.Text = report is null ? "The sessions cannot be read" : "No sessions yet";
        _emptyText.Text = report is null ? error ?? "The background service did not answer." : "Play a game from your list for at least 3 minutes. It shows up here when you close it.";
        ShowClear(asking: false);
        ShowSettings();
        GamesChanged?.Invoke();
        ShowList();
    }

    private void OnLagChanged()
    {
        // A session is saved when its game ends.
        var recording = _deck.Lag.Status?.Recording;
        if (_live && _recording == true && recording == false)
        {
            _ = LoadAsync();
        }

        _recording = recording ?? _recording;
        if (_report is not null && _titles != Titles())
        {
            GamesChanged?.Invoke();
            ShowList();
        }
    }

    private string Titles() => string.Join('|', Games.Select(g => $"{g.Value}:{g.Label}:{_deck.Lag.InfoOf(g.Value)?.Path}"));

    private async Task ChangeAsync(string command, string arg, string done)
    {
        var (report, error) = await _deck.Source.AskAsync<GameSessionsReport>(command, arg);
        _deck.Notify(report is null ? error ?? "The change was refused." : done, warn: report is null);
        if (report is null)
        {
            // Back from the question to how it was.
            ShowClear(asking: false);
            ShowPane();
            return;
        }

        Take(report);
        _deck.GameOverlay?.GamesChanged(); // It has the frames counted, and only for sessions that are saved.
    }

    private void ShowList()
    {
        _titles = Titles();
        GameSession[] sessions = [.. (_report?.Sessions ?? []).Where(s => _game is null || s.Game == _game)];
        _emptyRoom.ShowIf(sessions.Length == 0);
        _columns.ShowIf(sessions.Length > 0);

        // The switches stand below the list, and below the words when there is none.
        (_keep.Parent as Panel)?.Children.Remove(_keep);
        (sessions.Length == 0 ? _emptyRoom : _left).Children.Add(_keep);
        _list.Children.Clear();
        _entries.Clear();
        if (sessions.Length == 0)
        {
            (_chosen, _second, _comparing) = (null, null, false);
            return;
        }

        if (sessions.All(s => s.Id != _chosen))
        {
            (_chosen, _second, _comparing) = (sessions[0].Id, null, false);
        }

        if (sessions.All(s => s.Id != _second))
        {
            _second = null;
        }

        var now = DateTimeOffset.Now;
        foreach (var group in sessions.GroupBy(s => SessionText.Group(s.StartedAt, now)))
        {
            var heading = Ui.Note(group.Key);
            heading.FontWeight = FontWeights.Medium;
            _list.Children.Add(heading.Placed(16, 12, 16, 5));
            foreach (var session in group)
            {
                var entry = new SessionEntry(session, _deck.Lag.TitleOf(session.Game), _deck.Lag.InfoOf(session.Game)?.Path, now);
                entry.Click += (_, _) => Pick(session.Id);
                _entries.Add(entry);
                _list.Children.Add(entry);
            }
        }

        Mark();
        ShowPane();
    }

    private void Mark()
    {
        var first = _entries.FirstOrDefault(e => e.Session.Id == _chosen)?.Session;
        foreach (var entry in _entries)
        {
            entry.Show(_comparing, entry.Session.Id == _chosen ? 0 : entry.Session.Id == _second ? 1 : null, fits: entry.Session.Game == first?.Game);
        }
    }

    /// <summary>What is at the right. The minutes of a session are asked for when it is opened.</summary>
    private async void ShowPane()
    {
        var (chosen, second, comparing) = (_chosen, _second, _comparing);
        if (chosen is null)
        {
            return;
        }

        var one = await WholeAsync(chosen);
        var two = comparing && second is not null ? await WholeAsync(second) : null;
        if ((chosen, second, comparing) != (_chosen, _second, _comparing))
        {
            return; // Something else was picked meanwhile.
        }

        var focused = _pane.IsKeyboardFocusWithin;
        _pane.Children.Clear();
        if (one is null || (comparing && second is not null && two is null))
        {
            _pane.Children.Add(Words("This session cannot be read", "It may have been deleted, or the background service does not answer.", comparing ? Ui.Button("Cancel", StopComparing) : null));
        }
        else if (!comparing)
        {
            ShowOne(one);
        }
        else if (two is null)
        {
            _pane.Children.Add(Words(
                $"Pick a second session of {_deck.Lag.TitleOf(one.Game)}",
                "Choose it in the list on the left. Only sessions of the same game can be compared.",
                Ui.Button("Cancel", StopComparing)));
        }
        else
        {
            ShowTwo(one, two);
        }

        if (focused)
        {
            // The button just used is gone.
            _pane.UpdateLayout();
            _pane.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    private async Task<GameSession?> WholeAsync(string id)
    {
        if (!_whole.TryGetValue(id, out var session))
        {
            (session, _) = await _deck.Source.AskAsync<GameSession>(AgentProtocol.GameSession, id);
            if (session is not null)
            {
                _whole[id] = session;
            }
        }

        return session;
    }

    private void StopComparing()
    {
        (_chosen, _second, _comparing) = (_second ?? _chosen, null, false);
        Mark();
        ShowPane();
    }

    private void ShowOne(GameSession session)
    {
        var title = _deck.Lag.TitleOf(session.Game);
        var head = new DockPanel { Margin = new Thickness(16, 14, 16, 13) };
        head.Children.Add(new AppIcon { Width = 38, Height = 38, CornerRadius = new CornerRadius(12), Title = title, Path = _deck.Lag.InfoOf(session.Game)?.Path }.Docked(Dock.Left).Placed(right: 12));
        var actions = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(actions.Docked(Dock.Right).Placed(left: 12));
        var when = Ui.Note($"{SessionText.When(session.StartedAt, DateTimeOffset.Now)} · {SessionText.Played(session.Seconds)}");
        when.TextWrapping = TextWrapping.NoWrap;
        when.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(Ui.Stack(GameName(title), when));
        Usual();

        var counted = session.Fps is not null;
        var figures = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        figures.Children.Add(Big("Average", session.Fps, "FPS", counted ? "whole session" : "not counted", first: true));
        figures.Children.Add(Big("Worst moments", session.LowFps, "FPS", counted ? "slowest 1 in 100" : "not counted"));
        figures.Children.Add(Big("CPU highest", session.CpuMaxC, "°C", $"average {SessionText.Figure(session.CpuAverageC)} °C"));
        figures.Children.Add(Big("GPU highest", session.GpuMaxC, "°C", $"average {SessionText.Figure(session.GpuAverageC)} °C"));
        var band = new Border { Child = figures, BorderThickness = new Thickness(0, 1, 0, 1) };
        band.SetResourceReference(Border.BorderBrushProperty, "Line");

        var graph = Graph(SessionPlot.OneViews, 276, _oneView, view => _oneView = view, view =>
        {
            var plot = SessionPlot.Of(session, view);
            var chart = plot is null ? null : new SessionChart(plot, $"{title}: {PanelChoices.Label(SessionPlot.OneViews, view)} over the session");
            (string, string, double)[] key = plot is null ? [] : view switch
            {
                SessionPlot.Temperature => [.. plot.Lines.Select(l => (l.Colour, l.Name, 1d))],
                SessionPlot.Fan => [],
                _ => [("First", "Average", 1), ("First", "Worst moments", 0.35)],
            };
            return (chart, key, view == SessionPlot.Fps ? "No FPS for this session" : "No readings for this session",
                view == SessionPlot.Fps ? "It is counted while “Count FPS” is on and the game is in front." : "The laptop did not report them.");
        });
        _pane.Children.Add(new Border { Child = Ui.Stack(head, band, graph) }.Styled("CardBox").Named($"{title}, one session").Placed(bottom: 12));

        var slowed = Ui.Stack(Heading("Slowed down by"));
        slowed.Children.Add(LagCard.Share("Heat", session.HeatShare, "CPU at 95 °C, or GPU too hot"));
        slowed.Children.Add(LagCard.Share("Graphics power limit", session.PowerShare, null));
        slowed.Children.Add(LagCard.Share("Full memory", session.MemoryShare, null));

        var profiles = _deck.Settings.Profiles;
        var used = new DockPanel { Margin = new Thickness(0, 13, 0, 5) };
        used.Children.Add(ProfileLook.Tile(SessionText.ProfileOf(session.Setup, profiles)?.Id ?? "").Docked(Dock.Left).Placed(right: 11));
        used.Children.Add(Ui.Stack(Heading(SessionText.ProfileName(session.Setup, profiles)), Ui.Note(SessionText.Mode(session.Setup) ?? "")));
        var chips = new WrapPanel();
        foreach (var setting in SessionText.Settings(session.Setup))
        {
            chips.Children.Add(Ui.Badge(setting, Tone.Normal).Placed(top: 7, right: 7));
        }

        var with = Ui.Stack(Heading("Played with"), used, chips);
        if (session.SetupChanged)
        {
            with.Children.Add(Ui.Note("Something was changed while playing. These were set the longest.").Placed(top: 10));
        }

        _pane.Children.Add(Ui.Columns(Card(slowed), Card(with)));

        void Usual()
        {
            var (text, tone) = SessionText.Heat(session);
            var compare = Ui.Button("Compare", Compare, hint: "Put another session of this game beside it", glyph: "").Placed(left: 12);
            compare.IsEnabled = _report!.Sessions.Count(s => s.Game == session.Game) > 1;
            actions.Content = Ui.Line(Ui.Badge(text, tone), compare, Ui.IconButton("", "Delete this session", Ask, style: "RemoveButton").Placed(left: 8));
        }

        void Ask() => Put(actions, Sure("Delete this session?", () => _ = ChangeAsync(AgentProtocol.GameSessionDelete, session.Id, "Session deleted"), Usual));
    }

    private void ShowTwo(GameSession a, GameSession b)
    {
        var now = DateTimeOffset.Now;
        var title = _deck.Lag.TitleOf(a.Game);
        var head = new DockPanel { Margin = new Thickness(16, 14, 16, 13) };
        var buttons = Ui.Line(
            Ui.Button("Swap", () =>
            {
                (_chosen, _second) = (_second, _chosen);
                Mark();
                ShowPane();
            }, hint: "Put the second session first", glyph: ""),
            Ui.Button("Done", StopComparing, "PrimaryButton").Placed(left: 8));
        buttons.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(buttons.Docked(Dock.Right).Placed(left: 12));
        head.Children.Add(Ui.Stack(GameName(title), Ui.Note("Two sessions side by side")));
        var verdict = new TextBlock { Text = SessionText.Verdict(a, b), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }.Placed(16, 0, 16, 12);

        var graph = Graph(SessionPlot.TwoViews, 300, _twoView, view => _twoView = view, view =>
        {
            var plot = SessionPlot.Of(a, b, view);
            var chart = plot is null ? null : new SessionChart(plot, $"{title}: {PanelChoices.Label(SessionPlot.TwoViews, view)} of both sessions");
            return (chart, plot is null ? [] : [("First", "A", 1d), ("Second", "B", 1d)],
                view == SessionPlot.Fps ? "FPS was not counted in both sessions" : "Not read in both sessions", "");
        });
        _pane.Children.Add(new Border { Child = Ui.Stack(head, verdict, Table(a, b, now), graph) }.Styled("CardBox").Named($"{title}, two sessions").Placed(bottom: 12));

        var different = Ui.Stack(Heading("What was different"));
        var changes = SessionText.Differences(a.Setup, b.Setup, _deck.Settings.Profiles);
        foreach (var change in changes)
        {
            var label = Ui.Note(change.Label);
            label.Width = 84;
            label.VerticalAlignment = VerticalAlignment.Center;
            var line = Ui.Line(label, new TextBlock { Text = change.First }, Ui.Glyph("", 10, "MutedText").Placed(10, 0, 10, 0), Heading(change.Second));
            different.Children.Add(line.Placed(top: different.Children.Count == 1 ? 10 : 8).Named($"{change.Label}: {change.First}, then {change.Second}"));
        }

        if (changes.Count == 0)
        {
            different.Children.Add(new TextBlock { Text = "The settings were the same." }.Placed(top: 8));
        }

        different.Children.Add(Ui.Note("Another place in the game also changes the FPS. For a fair test, play the same part twice.").Placed(top: 10));
        _pane.Children.Add(Card(different));
    }

    private static Grid Table(GameSession a, GameSession b, DateTimeOffset now)
    {
        var table = new Grid();
        foreach (var words in new[] { true, false, false, true })
        {
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = words ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        }

        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Add(Who(a, 0), 1);
        Add(Who(b, 1), 2);
        var against = Ui.Note("B against A");
        against.VerticalAlignment = VerticalAlignment.Bottom;
        Add(against, 3);
        foreach (var line in SessionText.Compare(a, b))
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Rule();
            Add(new TextBlock { Text = line.Label, TextTrimming = TextTrimming.CharacterEllipsis }, 0);
            Add(Value(line.First, line.Unit), 1);
            Add(Value(line.Second, line.Unit), 2);
            Add(Change(line), 3);
        }

        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Rule();
        return table;

        void Add(FrameworkElement part, int column)
        {
            part.Margin = new Thickness(column == 0 ? 16 : 8, 6, column == 3 ? 16 : 8, 6);
            part.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Grid.SetRow(part, table.RowDefinitions.Count - 1);
            table.Children.Add(part.InColumn(column));
        }

        void Rule()
        {
            var rule = new Border { BorderThickness = new Thickness(0, 1, 0, 0) };
            rule.SetResourceReference(Border.BorderBrushProperty, "Line");
            Grid.SetColumnSpan(rule, 4);
            Grid.SetRow(rule, table.RowDefinitions.Count - 1);
            table.Children.Add(rule);
        }

        // In a narrow window the letter goes above the words.
        WrapPanel Who(GameSession session, int place) => new()
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Children =
            {
                new PairMark(place).Placed(right: 9, bottom: 2),
                Ui.Stack(Heading(SessionText.Day(session.StartedAt, now)), Ui.Note($"{SessionText.Time(session.StartedAt)} · {SessionText.Played(session.Seconds)}")),
            },
        };

        static FrameworkElement Value(string value, string unit) => value == "–" ? new TextBlock { Text = value } : Ui.Line(new TextBlock { Text = value }, Unit(unit));

        static FrameworkElement Change(SessionDifference line)
        {
            if (line.Tone == Tone.Normal)
            {
                var words = new TextBlock { Text = line.Change };
                words.Colour(line.Change.Any(char.IsDigit) ? "Foreground" : "MutedText");
                return words;
            }

            var better = line.Tone == Tone.Ok;
            var strong = Heading(line.Change);
            strong.Colour(line.Tone.Key(""));
            return Ui.Line(Ui.Glyph(better ? "" : "", 11, line.Tone.Key("")).Placed(right: 6), strong).Named($"{line.Change}, {(better ? "better" : "worse")}");
        }
    }

    /// <summary>A choice of graphs, the colours' meaning at its right, and the chosen graph below.</summary>
    /// <param name="make">The graph and its colours, or the words in its place.</param>
    private static StackPanel Graph(
        IReadOnlyList<Choice> views, double width, string view, Action<string> chosen,
        Func<string, (SessionChart? Chart, (string Colour, string Text, double Opacity)[] Key, string Title, string Why)> make)
    {
        var pick = new Segmented { Width = width };
        pick.Offer("Graph", views);
        var key = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var room = new ContentControl { Focusable = false };
        pick.Chosen += next =>
        {
            chosen(next);
            Show(next);
        };
        var head = new DockPanel { LastChildFill = false, Margin = new Thickness(16, 13, 16, 0) };
        head.Children.Add(pick.Docked(Dock.Left));
        head.Children.Add(key.Docked(Dock.Right));
        Show(views.Any(v => v.Value == view) ? view : views[0].Value);
        return Ui.Stack(head, room.Placed(16, 10, 16, 14));

        void Show(string next)
        {
            pick.Value = next;
            var (chart, meaning, title, why) = make(next);
            key.Children.Clear();
            foreach (var (colour, text, opacity) in meaning)
            {
                var mark = new Rectangle { Width = 9, Height = 9, RadiusX = 3, RadiusY = 3, VerticalAlignment = VerticalAlignment.Center, Opacity = opacity };
                mark.SetResourceReference(Shape.FillProperty, colour);
                key.Children.Add(Ui.Line(mark, Ui.Note(text).Placed(left: 6)).Placed(left: 12));
            }

            room.Content = chart ?? (UIElement)Said(title, why, null, 196);
        }
    }

    private void ShowClear(bool asking)
    {
        var count = _report?.Sessions.Count ?? 0;
        if (count == 0)
        {
            _clear.Content = null;
        }
        else if (asking)
        {
            Put(_clear, Ui.Block(Sure(
                count == 1 ? "Delete the saved session?" : $"Delete all {count} sessions?",
                () => _ = ChangeAsync(AgentProtocol.GameSessionDelete, "all", "All sessions deleted"),
                () => ShowClear(asking: false),
                below: true)));
        }
        else
        {
            var foot = new DockPanel();
            var clear = Ui.Button("Clear…", () => ShowClear(asking: true), hint: "Delete every saved session");
            clear.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(clear.Docked(Dock.Right).Placed(left: 10));
            var where = Ui.Note($"On this laptop only, the last {GameSessionStore.MaxSessions}.");
            where.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(where);
            _clear.Content = Ui.Block(foot);
        }
    }

    /// <summary>Puts a question where the button was that asked it, with the focus on its first answer.</summary>
    private static void Put(ContentControl place, UIElement question)
    {
        place.Content = question;
        place.UpdateLayout();
        question.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private static StackPanel Sure(string question, Action delete, Action keep, bool below = false)
    {
        var words = new TextBlock { Text = question, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
        var yes = Ui.Button("Delete", delete).Placed(left: 8);
        yes.SetResourceReference(ForegroundProperty, "Bad");
        var answers = Ui.Line(Ui.Button("Keep", keep), yes);
        return below ? Ui.Stack(words, answers.Placed(top: 9)) : Ui.Line(words.Placed(right: 12), answers);
    }

    private static Border Big(string label, double? value, string unit, string detail, bool first = false)
    {
        var figure = Ui.Line(new TextBlock { Text = SessionText.Figure(value), FontSize = 24, FontWeight = FontWeights.SemiBold });
        if (value is not null)
        {
            var small = Unit(unit);
            small.VerticalAlignment = VerticalAlignment.Bottom;
            small.Margin = new Thickness(5, 0, 0, 4);
            figure.Children.Add(small);
        }

        var below = Ui.Note(value is null && unit != "FPS" ? "not read" : detail);
        below.TextWrapping = TextWrapping.NoWrap;
        below.TextTrimming = TextTrimming.CharacterEllipsis;
        var part = new Border { Child = Ui.Stack(Ui.Note(label), figure, below), Padding = new Thickness(16, 10, 6, 11), BorderThickness = new Thickness(first ? 0 : 1, 0, 0, 0) };
        part.SetResourceReference(Border.BorderBrushProperty, "Line");
        return part;
    }

    private static TextBlock Unit(string unit)
    {
        var text = Ui.Note(unit).Placed(left: 4);
        text.VerticalAlignment = VerticalAlignment.Center;
        return text;
    }

    private static TextBlock GameName(string title) => new() { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = title };

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

    private static Border Card(UIElement content) => new Border { Child = content, Padding = new Thickness(16, 14, 16, 16) }.Styled("CardBox");

    private static Border Words(string title, string why, Button? button) => new Border { Child = Said(title, why, button, 330) }.Styled("CardBox");

    private static Border Said(string title, string why, Button? button, double height)
    {
        var heading = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var words = Ui.Note().Placed(top: 6);
        words.Say(why);
        words.TextAlignment = TextAlignment.Center;
        var all = Ui.Stack(heading, words);
        all.VerticalAlignment = VerticalAlignment.Center;
        if (button is not null)
        {
            button.HorizontalAlignment = HorizontalAlignment.Center;
            all.Children.Add(button.Placed(top: 16));
        }

        return new Border { Child = all, MinHeight = height, Padding = new Thickness(30, 10, 30, 10) };
    }

    /// <summary>At the end of the list the wheel moves the page, not nothing.</summary>
    private void LetThePageScroll(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta > 0 ? _scroller.VerticalOffset > 0 : _scroller.VerticalOffset < _scroller.ScrollableHeight)
        {
            return;
        }

        e.Handled = true;
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }
}

/// <summary>The letter A or B of a session that is compared, in the colour of its line; an empty place before one is picked.</summary>
internal sealed class PairMark : Border
{
    public PairMark(int? place)
    {
        Width = Height = 28;
        CornerRadius = new CornerRadius(9);
        if (place is not { } at)
        {
            var ring = new Rectangle { RadiusX = 9, RadiusY = 9, StrokeThickness = 1.5, StrokeDashArray = [3, 2.5] };
            ring.SetResourceReference(Shape.StrokeProperty, "MutedText");
            Child = ring;
            return;
        }

        var letter = new TextBlock { Text = at == 0 ? "A" : "B", FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        letter.Colour("OnPair");
        Child = letter;
        this.In(at == 0 ? "First" : "Second");
    }
}

/// <summary>One session in the list.</summary>
internal sealed class SessionEntry : Button
{
    private readonly AppIcon _icon;
    private readonly Grid _front = new() { Width = 28, Height = 28 };

    public SessionEntry(GameSession session, string title, string? path, DateTimeOffset now)
    {
        Session = session;
        this.Styled("StripButton");
        Tag = new CornerRadius(13);
        Margin = new Thickness(6, 0, 6, 2);
        Padding = new Thickness(10, 8, 10, 8);
        _icon = new AppIcon { Title = title, Path = path };
        var (when, played) = (SessionText.When(session.StartedAt, now), SessionText.Played(session.Seconds));
        var fps = Ui.Line(new TextBlock { Text = SessionText.Figure(session.Fps), FontWeight = FontWeights.SemiBold });
        fps.HorizontalAlignment = HorizontalAlignment.Right;
        if (session.Fps is not null)
        {
            var unit = Ui.Note("FPS").Placed(left: 4);
            unit.VerticalAlignment = VerticalAlignment.Center;
            fps.Children.Add(unit);
        }

        var length = Ui.Note(played);
        length.TextAlignment = TextAlignment.Right;
        var date = Ui.Note(when);
        date.TextWrapping = TextWrapping.NoWrap;
        date.TextTrimming = TextTrimming.CharacterEllipsis;
        var content = new DockPanel();
        content.Children.Add(_front.Docked(Dock.Left).Placed(right: 11));
        content.Children.Add(Ui.Stack(fps, length).Docked(Dock.Right).Placed(left: 8));
        content.Children.Add(Ui.Stack(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, date));
        Content = content;
        this.Named($"{title}, {when}, {played}, {(session.Fps is null ? "FPS not counted" : $"{SessionText.Figure(session.Fps)} FPS")}");
        Show(comparing: false, null, fits: true);
    }

    public GameSession Session { get; }

    /// <param name="place">First (0) or second (1) of those compared, or 0 for the one that is open; null for the others.</param>
    /// <param name="fits">It is a session of the same game.</param>
    public void Show(bool comparing, int? place, bool fits)
    {
        _front.Children.Clear();
        _front.Children.Add(comparing ? new PairMark(place) : _icon);
        IsEnabled = !comparing || fits;
        Opacity = IsEnabled ? 1 : 0.4;
        if (place is null)
        {
            Background = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            SetResourceReference(BackgroundProperty, "Chosen");
        }

        AutomationProperties.SetItemStatus(this, place is null ? "" : !comparing ? "Open" : place == 0 ? "First" : "Second");
    }
}
