using System.Windows;
using ControlDeck.Core.Ipc;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>Tray application: an icon in the notification area and the main window it opens.</summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _showRequest;
    private Forms.NotifyIcon? _tray;
    private PanelWindow? _panel;
    private GameModeService? _gameMode;
    private FnKeyService? _fnKeys;
    private TemperatureAlertService? _tempAlert;
    private PowerSourceService? _powerSource;
    private ScreenColourService? _screenColour;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // One tray app per agent pipe, so a test pair can run beside the real one.
        var scope = AgentProtocol.PipeName;
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\ControlDeck.App.Show.{scope}");
        _singleInstance = new Mutex(initiallyOwned: true, $@"Local\ControlDeck.App.{scope}", out var isFirst);
        if (!isFirst)
        {
            // Already running (for example started with Windows): opening the
            // Start Menu shortcut again just brings up the existing window.
            if (!e.Args.Contains("--background"))
            {
                _showRequest.Set();
            }

            Shutdown();
            return;
        }

        PanelLog.Write($"Control Deck {Updater.CurrentVersion} started{(e.Args.Length > 0 ? " with " + string.Join(' ', e.Args) : "")}");
        _gameMode = new GameModeService();
        _fnKeys = new FnKeyService(Dispatcher);
        _powerSource = new PowerSourceService(_gameMode);
        _screenColour = new ScreenColourService();
        _screenColour.ApplySaved();
        _panel = new PanelWindow
        {
            GameMode = _gameMode,
            FnKeys = _fnKeys,
            PowerSource = _powerSource,
            ScreenColour = _screenColour,
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Control Deck", null, (_, _) => _panel.ShowPanel());
        // If the window ever stays blank, this starts its page again without quitting.
        menu.Items.Add("Reload window", null, (_, _) => _panel.ReloadPanel());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Quit());

        _tray = new Forms.NotifyIcon
        {
            Icon = TrayIcon.Create(),
            Text = "Control Deck",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _gameMode.Changed += status => Dispatcher.BeginInvoke(() =>
        {
            if (_tray is not null)
            {
                // The tray tooltip is limited to 63 characters.
                var text = status.Active ? $"Control Deck · Game Mode: {status.Game}" : "Control Deck";
                _tray.Text = text.Length > 63 ? text[..63] : text;
            }
        });
        _tempAlert = new TemperatureAlertService();
        _tempAlert.Fired += message => Dispatcher.BeginInvoke(() =>
        {
            // Window in use: a change message there. Hidden or behind others, such as a game: a Windows notification.
            if (_panel.IsActive && _panel.PostEvent("temp-alert", message))
            {
                return;
            }

            _tray?.ShowBalloonTip(10_000, "CPU running hot", message, Forms.ToolTipIcon.Warning);
        });
        _panel.HiddenToTray += () => _tray?.ShowBalloonTip(
            6_000, "Control Deck is still running", "It stays in the notification area. Right-click the icon there to quit.", Forms.ToolTipIcon.Info);
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                _panel.ShowPanel();
            }
        };

        var listener = new Thread(() =>
        {
            while (_showRequest.WaitOne())
            {
                Dispatcher.BeginInvoke(() => _panel.ShowPanel());
            }
        })
        { IsBackground = true, Name = "show-request" };
        listener.Start();

        // "--background" is used by the start-with-Windows entry: tray icon only.
        if (!e.Args.Contains("--background"))
        {
            _panel.ShowPanel();
        }
    }

    private void Quit()
    {
        _panel?.PrepareToQuit();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _panel?.PrepareToQuit();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _powerSource?.Dispose();

        // A game still running: put the earlier profile back before the watcher goes away.
        _gameMode?.Shutdown(TimeSpan.FromSeconds(10));
        _gameMode?.Dispose();
        _fnKeys?.Dispose();
        _tempAlert?.Dispose();

        // Leave the screen in its own colours once nothing is left to keep Warm on.
        _screenColour?.Restore();
        _screenColour?.Dispose();

        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }

        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
