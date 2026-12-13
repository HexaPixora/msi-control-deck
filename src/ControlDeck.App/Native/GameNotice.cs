using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>
/// Tells how a game went once it has closed: how long it ran and what the lag
/// detective found. Asks the background service for its state, also while the
/// window is closed; nothing is asked while this is switched off.
/// </summary>
internal sealed class GameNotice
{
    private readonly NativeWindow _deck;
    private readonly Notices _notices;
    private DateTimeOffset? _seen;
    private bool _started;

    public GameNotice(NativeWindow deck, Notices notices)
    {
        (_deck, _notices) = (deck, notices);
        new Poll(TimeSpan.FromSeconds(20), CheckAsync).Run(true);
    }

    private async Task CheckAsync()
    {
        if (!_deck.Source.Settings().Notices.Game)
        {
            _started = false;
            return;
        }

        var (status, _) = await _deck.Source.AskAsync<LagStatus>(AgentProtocol.LagStatus);
        if (status is null)
        {
            return;
        }

        var report = status.LastReport;
        if (!_started)
        {
            // Reports from before this app started are old news.
            (_started, _seen) = (true, report?.EndedAt);
            return;
        }

        if (report is null || report.EndedAt == _seen)
        {
            return;
        }

        // The window says it itself while it is in use, and whoever stopped a recording by hand knows.
        if (_deck.IsActive || _deck.Lag.StoppedByHand == report.EndedAt)
        {
            _seen = report.EndedAt;
            return;
        }

        if (Notices.IsBadMoment(_deck.GameMode))
        {
            return; // Asked again in a moment.
        }

        _seen = report.EndedAt;
        var title = report.Game is { } game ? await Task.Run(() => TitleOf(game)) : null;
        if (NoticeText.Game(report, title) is { } words)
        {
            _notices.Game(words);
        }
    }

    private static string TitleOf(string game) => GameLibrary.Describe(JsonSerializer.Serialize(new[] { game })) is [{ Title: { } title }] ? title : game;
}
