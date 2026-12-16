using System.Runtime.InteropServices;
using System.Windows.Threading;
using ControlDeck.App.Native;
using ControlDeck.Core.Panel;

namespace ControlDeck.App;

/// <summary>
/// Shows the app's notifications, one of each kind at a time, and does what
/// their buttons say: in the window's own look, or through Windows where the user
/// prefers that or a game or film fills the screen, which nothing may be drawn
/// over. For use on the window's thread.
/// </summary>
/// <param name="plain">Shows a notification without buttons, for when Windows does not take one with them. The last part is for a click on it.</param>
internal sealed class Notices(NativeWindow window, QuickControls quick, Action<NoticeText, Action> plain) : IDisposable
{
    /// <summary>A heat warning is about now: its button must not wait in the notification centre for hours.</summary>
    private static readonly TimeSpan HeatLasts = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, Action> _shown = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>The screen is locked, or a game, film or presentation fills it.</summary>
    public static bool IsBadMoment(GameModeService? games) =>
        games?.Status.Active == true || (SHQueryUserNotificationState(out var state) == 0 && state is 1 or 2 or 3 or 4);

    /// <summary>False when Windows had to show it and took it only without buttons, or not at all.</summary>
    /// <param name="chosen">Gets the pressed button's key, or "" for the notification itself.</param>
    /// <param name="stays">On screen for about 25 seconds in place of 5, for what should not be missed.</param>
    public bool Show(string kind, NoticeText words, IReadOnlyList<(string Key, string Label)> buttons, Action<string> chosen, TimeSpan? lasts = null, bool stays = false)
    {
        Hide(kind);
        if (!window.Settings.Notices.ByWindows && !IsBadMoment(null))
        {
            var (glyph, tone) = Look(kind);
            var notice = new GlassNotice(window.Settings, window.Mode, glyph, tone, words, buttons, chosen, TimeSpan.FromSeconds(stays ? 25 : 7));
            Keep(kind, notice.Withdraw);
            notice.Present();
            if (stays)
            {
                System.Media.SystemSounds.Asterisk.Play();
            }

            return true;
        }

        var toast = Toast.Show(words.Title, words.Text, buttons, key => _dispatcher.BeginInvoke(() => chosen(key)), stays);
        if (toast is null)
        {
            plain(words, () => chosen(""));
            return false;
        }

        Keep(kind, toast.Hide);
        if (lasts is { } time)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = time };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                toast.Hide();
            };
            timer.Start();
        }

        return true;
    }

    private void Keep(string kind, Action hide) => _shown[kind] = hide;

    private static (string Glyph, Tone Tone) Look(string kind) => kind switch
    {
        "heat" => ("\uE9CA", Tone.Bad),
        "game" => ("\uE7FC", Tone.Normal),
        "drive" => ("\uEDA2", Tone.Warn),
        "battery" => ("\uEBAA", Tone.Warn),
        "calibration" => ("\uEBAA", Tone.Ok),
        "update" => ("\uE895", Tone.Normal),
        _ => ("\uE946", Tone.Normal),
    };

    /// <summary>
    /// The CPU has been too hot for a while. Said in the window while it is in
    /// use, else in a notification whose button does what Max under Cooling does.
    /// </summary>
    public async Task HeatAsync(int limitC, double? cpuC)
    {
        await quick.ReadAsync();
        var fansFull = quick.Status is { } status && PanelChoices.CurrentCooling(status) == "max";
        var words = NoticeText.Heat(limitC, cpuC, fansFull);
        if (!window.IsActive || !window.ShowWarning(words.Text))
        {
            Heat(words, fansFull);
        }
    }

    public bool Game(NoticeText words) => Show("game", words, [("open", "Open report"), ("close", "Close")], key => Open(key, deck => deck.OpenLag()));

    public bool Drive(NoticeText words) => Show("drive", words, [("open", "Show the drive"), ("close", "Close")], key => Open(key, deck => deck.OpenSettings("about")));

    public bool Battery(NoticeText words) => Show("battery", words, [("open", "Show the battery"), ("close", "Close")], key => Open(key, deck => deck.Open("battery")));

    /// <summary>The first time the window is closed.</summary>
    public bool Tray() => Show(
        "tray",
        new NoticeText("Still running", "The app stays beside the clock. Right-click its icon there for the quick settings and to quit."),
        [("ok", "Got it")],
        _ => { });

    public bool Calibration(NoticeText words) =>
        Show("calibration", words, [("open", "Show the battery"), ("close", "Close")], key => Open(key, deck => deck.Open("battery")), stays: true);

    /// <summary>Shows what one kind looks like, with buttons that work.</summary>
    public bool Example(string kind) => kind switch
    {
        "heat" => Heat(AsExample(NoticeText.Heat(95, 97, fansFull: false)), fansFull: false),
        "game" => Game(AsExample(new NoticeText("Far Cry 3: 2 h 15 min", "No slowdown found. CPU up to 84 °C, graphics up to 71 °C."))),
        "drive" => Drive(AsExample(new NoticeText("Low space on C:", "C: is getting full: 24.0 GB free (8%)."))),
        "battery" => Battery(AsExample(new NoticeText("Your battery is worn", "The battery now holds 59% of what it held when new."))),
        _ => Show("update", AsExample(new NoticeText("A new version is ready", "The first thing it changes is shown here.")), [("open", "See what's new"), ("close", "Close")], key => Open(key, deck => deck.OpenSettings("updates"))),
    };

    public void Dispose()
    {
        // Their buttons work only while this app runs.
        foreach (var kind in _shown.Keys.ToArray())
        {
            Hide(kind);
        }
    }

    private static NoticeText AsExample(NoticeText words) => words with { Title = $"Example: {words.Title}" };

    private bool Heat(NoticeText words, bool fansFull) => Show(
        "heat",
        words,
        fansFull ? [("close", "Close")] : [("full-fan", "Full fan speed"), ("close", "Close")],
        key =>
        {
            if (key == "full-fan")
            {
                quick.SetCooling("max");
            }
            else
            {
                Open(key, deck => deck.Open("performance"));
            }
        },
        HeatLasts,
        stays: true);

    private void Open(string key, Action<NativeWindow> page)
    {
        if (key == "close")
        {
            return;
        }

        window.ShowPanel();
        if (window is NativeWindow deck)
        {
            page(deck);
        }
    }

    private void Hide(string kind)
    {
        if (_shown.Remove(kind, out var hide))
        {
            hide();
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
