using System.Windows;
using ControlDeck.App.Native;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>Tray application: an icon in the notification area and the main window it opens.</summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _showRequest;
    private Forms.NotifyIcon? _tray;
    private IDeckWindow? _panel;
    private UpdateNotice? _updateNotice;
    private Action? _balloonClicked;
    private GameModeService? _gameMode;
    private FnKeyService? _fnKeys;
    private TemperatureAlertService? _tempAlert;
    private PowerSourceService? _powerSource;
    private ScreenColourService? _screenColour;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Drawn by the CPU: the window is mostly still, and this keeps the graphics
        // driver out of the process, which costs 75 MB and a second at every start.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        if (e.Args is ["--pictures", var folder])
        {
            SavePictures(folder);
            return;
        }

        if (e.Args.Contains("--sample") || e.Args.Contains("--look"))
        {
            OpenToLook(e.Args);
            return;
        }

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
        // "--web" opens the earlier window, drawn by a browser, until the native one has proved itself.
        _panel = e.Args.Contains("--web")
            ? new PanelWindow
            {
                GameMode = _gameMode,
                FnKeys = _fnKeys,
                PowerSource = _powerSource,
                ScreenColour = _screenColour,
            }
            : new NativeWindow(new DeckSource())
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
            if (_panel.IsActive && _panel.ShowWarning(message))
            {
                return;
            }

            Balloon(10_000, "CPU running hot", message, Forms.ToolTipIcon.Warning);
        });
        _tray.BalloonTipClicked += (_, _) => _balloonClicked?.Invoke();
        if (_panel is NativeWindow native)
        {
            _updateNotice = new UpdateNotice(native, (title, text) => Balloon(10_000, title, text, Forms.ToolTipIcon.Info, () =>
            {
                native.ShowPanel();
                native.OpenSettings("updates");
            }));

            // A few minutes after signing in, when the laptop has calmed down. Opening the window asks at once.
            var calm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
            calm.Tick += (_, _) =>
            {
                calm.Stop();
                native.Updates.Start();
            };
            calm.Start();
        }

        _panel.HiddenToTray += () => Balloon(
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

    /// <summary>
    /// Opens only a window, beside an installed Control Deck: no tray icon, no
    /// keys, no Game Mode. "--sample" shows made-up data in the native window.
    /// "--look" shows the laptop's own readings, in the web window with
    /// "--web" and in the native window without it; the background service
    /// refuses changes from a copy that is not the installed one.
    /// </summary>
    private void OpenToLook(string[] args)
    {
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        if (args.Contains("--sample"))
        {
            var sample = new NativeWindow(new DeckSource(new SampleAgent()), "Sample data") { ClosesApp = true };
            _updateNotice = new UpdateNotice(sample, (title, _) => sample.Notify(title, warn: false));
            sample.StateChanged += (_, _) =>
            {
                // Minimising it shows what a new version looks like to someone who is doing something else.
                if (sample.WindowState == WindowState.Minimized && !sample.Updates.Available)
                {
                    _ = sample.Updates.CheckAsync();
                }
            };
            sample.ShowPanel();
        }
        else if (args.Contains("--web"))
        {
            new PanelWindow { ClosesApp = true }.ShowPanel();
        }
        else
        {
            new NativeWindow(new DeckSource(keeps: false), "Look only") { ClosesApp = true }.ShowPanel();
        }
    }

    private async void SavePictures(string folder)
    {
        try
        {
            await Pictures.SaveAsync(folder);
            Shutdown();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Shutdown(1);
        }
    }

    /// <summary>A notification without buttons. A click does what the last one shown was for.</summary>
    private void Balloon(int milliseconds, string title, string text, Forms.ToolTipIcon icon, Action? clicked = null)
    {
        _balloonClicked = clicked;
        _tray?.ShowBalloonTip(milliseconds, title, text, icon);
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
