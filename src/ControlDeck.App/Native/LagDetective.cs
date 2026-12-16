using System.Text.Json;
using System.Windows.Threading;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>
/// The lag recorder's state, shared by the header, Performance and Games: asked
/// for every 3 seconds while recording, otherwise every 15 to notice a game
/// starting it. Holds the one list of games, with their titles.
/// </summary>
internal sealed class LagDetective
{
    private readonly DeckSource _source;
    private readonly Action _gamesSaved;
    private readonly Poll _poll;
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, GameInfo> _titles = new(StringComparer.OrdinalIgnoreCase);
    private string _titlesFor = "";
    private string[] _earlier = [];
    private bool _live;
    private int _actions;

    /// <param name="gamesSaved">Game Mode uses the same list and is told when it changed.</param>
    public LagDetective(DeckSource source, Action gamesSaved)
    {
        (_source, _gamesSaved) = (source, gamesSaved);
        _poll = new Poll(TimeSpan.FromSeconds(15), LoadAsync);
        _clock.Tick += (_, _) => Ticked?.Invoke();
    }

    /// <summary>New state, or new game titles.</summary>
    public event Action? Changed;

    /// <summary>Once a second while recording, for the running clocks.</summary>
    public event Action? Ticked;

    /// <summary>A change message: the text, and whether it is a warning.</summary>
    public event Action<string, bool>? Said;

    public LagStatus? Status { get; private set; }

    public string? Error { get; private set; }

    public bool IsBusy { get; private set; }

    /// <summary>When the report ended that the user made by pressing Stop.</summary>
    public DateTimeOffset? StoppedByHand { get; private set; }

    public bool IsReady => Status is not null && !IsBusy;

    public IReadOnlyList<string> Games => Status?.Games ?? [];

    public double Elapsed => Status is { Recording: true, StartedAt: { } at } ? Math.Max(0, (DateTimeOffset.Now - at).TotalSeconds) : 0;

    /// <summary>"Red Dead Redemption 2" when it is known, else the plain name.</summary>
    public string TitleOf(string game) => _titles.GetValueOrDefault(game)?.Title ?? game;

    /// <summary>Finds the titles of these games too: they were played, but may no longer be on the list.</summary>
    public void LookUp(IEnumerable<string> games)
    {
        _earlier = [.. games];
        _ = LoadTitlesAsync();
    }

    public GameInfo? InfoOf(string game) => _titles.GetValueOrDefault(game);

    public void Run(bool live)
    {
        _live = live;
        _poll.Run(live);
        _clock.IsEnabled = live && Status is { Recording: true };
    }

    public Task StartAsync() => ActAsync(AgentProtocol.LagStart, null, _ => "Recording started");

    public Task StopAsync() => ActAsync(AgentProtocol.LagStop, null, next => $"Report ready: {LagText.Outcome(next.LastReport)}");

    /// <summary>Saves the shared game list. Returns false when it was refused.</summary>
    public async Task<bool> SetGamesAsync(IEnumerable<string> games, string done)
    {
        var saved = await ActAsync(AgentProtocol.LagGamesSet, JsonSerializer.Serialize(games), _ => done);
        _gamesSaved();
        return saved;
    }

    private async Task<bool> ActAsync(string command, string? arg, Func<LagStatus, string> done)
    {
        _actions++;
        IsBusy = true;
        Changed?.Invoke();
        var (next, error) = await _source.AskAsync<LagStatus>(command, arg, 30);
        IsBusy = false;
        if (next is not null)
        {
            Error = null;
            StoppedByHand = command == AgentProtocol.LagStop ? next.LastReport?.EndedAt : StoppedByHand;
            Take(next, announce: false);
        }
        else
        {
            Changed?.Invoke();
        }

        Said?.Invoke(next is null ? error ?? "The change was refused." : done(next), next is null);
        return next is not null;
    }

    private async Task LoadAsync()
    {
        var asked = _actions;
        var (next, error) = await _source.AskAsync<LagStatus>(AgentProtocol.LagStatus);
        if (asked != _actions)
        {
            return; // Something was clicked meanwhile; this answer is older than that.
        }

        Error = error;
        if (next is null)
        {
            Changed?.Invoke();
            return;
        }

        Take(next, announce: true);
    }

    private void Take(LagStatus next, bool announce)
    {
        var before = Status;
        Status = next;
        _poll.Every = TimeSpan.FromSeconds(next.Recording ? 3 : 15);
        _clock.IsEnabled = _live && next.Recording;
        if (announce && before is not null && before.Recording != next.Recording)
        {
            // Started or stopped on its own: a listed game opened or closed.
            var text = !next.Recording ? $"Report ready: {LagText.Outcome(next.LastReport)}"
                : next.Game is { } game ? $"Recording started: {TitleOf(game)} is running"
                : "Recording started";
            Said?.Invoke(text, false);
        }

        Changed?.Invoke();
        _ = LoadTitlesAsync();
    }

    /// <summary>Looks the games up when the list changes, and when one starts: a running game shows where it is.</summary>
    private async Task LoadTitlesAsync()
    {
        var names = JsonSerializer.Serialize(Games.Union(_earlier).Take(GameList.MaxGames));
        var wanted = $"{names}|{Status?.Recording}";
        if (_titlesFor == wanted || Games.Count + _earlier.Length == 0 || _source.IsSample)
        {
            return;
        }

        _titlesFor = wanted;
        foreach (var game in await Task.Run(() => GameLibrary.Describe(names)))
        {
            _titles[game.Exe] = game;
        }

        Changed?.Invoke();
    }
}
