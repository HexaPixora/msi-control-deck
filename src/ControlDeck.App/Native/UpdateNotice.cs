using System.Windows.Threading;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// Tells the user about a new version with a Windows notification, also while
/// the window is in use: a message inside it is easily missed. Once, and again
/// a day later while it is not installed. Never over a game or anything else
/// that fills the screen; it waits until that is over.
/// </summary>
internal sealed class UpdateNotice
{
    private readonly NativeWindow _deck;
    private readonly Notices _notices;
    private readonly DispatcherTimer _later = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(2) };

    public UpdateNotice(NativeWindow deck, Notices notices)
    {
        (_deck, _notices) = (deck, notices);
        _later.Tick += (_, _) => Tell();
        deck.Updates.Changed += Tell;
    }

    private void Tell()
    {
        _later.Stop();
        var updates = _deck.Updates;
        if (updates.IsBusy || updates.ToTell is not { } version)
        {
            return;
        }

        // Whoever pressed Check sees what it found on the page.
        if (updates.AskedByHand && _deck.IsActive)
        {
            updates.Told(version);
            return;
        }

        // Switched off: the sidebar and Settings > Updates still show it.
        if (!_deck.Source.Settings().Notices.Update)
        {
            return;
        }

        if (Notices.IsBadMoment(_deck.GameMode))
        {
            _later.Start();
            return;
        }

        updates.Told(version);
        var title = $"Control Deck {version} is ready";
        var text = updates.NewerChanges is [var first, ..] ? first : "Open Control Deck to see what's new.";
        _notices.Show("update", new NoticeText(title, text), [("update", "Update"), ("later", "Later")], Chosen, stays: true);
    }

    private void Chosen(string key)
    {
        if (key == "later")
        {
            return;
        }

        // The page shows the changes, the progress and anything that goes wrong.
        _deck.ShowPanel();
        _deck.OpenSettings("updates");
        if (key == "update")
        {
            _ = _deck.Updates.InstallAsync();
        }
    }
}
