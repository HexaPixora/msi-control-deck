using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace ControlDeck.App.Native;

/// <summary>
/// Tells the user once about each new version: in the window when it is in use,
/// else with a Windows notification. Never over a game or anything else that
/// fills the screen; it waits until that is over.
/// </summary>
internal sealed class UpdateNotice
{
    private readonly NativeWindow _deck;
    private readonly Action<string, string> _plain;
    private readonly DispatcherTimer _later = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(2) };
    private Toast? _toast;

    /// <param name="plain">Shows a notification without buttons, for when Windows does not take one with them.</param>
    public UpdateNotice(NativeWindow deck, Action<string, string> plain)
    {
        (_deck, _plain) = (deck, plain);
        _later.Tick += (_, _) => Tell();
        deck.Updates.Changed += Tell;
    }

    private bool IsBadMoment =>
        _deck.GameMode?.Status.Active == true
        || (SHQueryUserNotificationState(out var state) == 0 && state is 1 or 2 or 3 or 4); // Locked, full screen, game, presentation.

    private void Tell()
    {
        _later.Stop();
        var updates = _deck.Updates;
        if (updates.IsBusy || updates.ToTell is not { } version)
        {
            return;
        }

        if (_deck.IsActive)
        {
            updates.Told(version);
            _deck.Notify($"Version {version} is ready. See what's new in Settings > Updates.", warn: false);
            return;
        }

        if (IsBadMoment)
        {
            _later.Start();
            return;
        }

        updates.Told(version);
        var title = $"Control Deck {version} is ready";
        var text = updates.NewerChanges is [var first, ..] ? first : "Open Control Deck to see what's new.";
        _toast?.Hide();
        _toast = Toast.Show(title, text, [("update", "Update"), ("later", "Later")], key => _deck.Dispatcher.BeginInvoke(() => Chosen(key)));
        if (_toast is null)
        {
            _plain(title, text);
        }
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

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
