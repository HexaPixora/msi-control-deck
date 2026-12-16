using System.Windows;
using ControlDeck.App.Native;
using ControlDeck.Core.FnKeys;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>Tray application: an icon in the notification area and the main window it opens.</summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private AppRequests? _requests;
    private Forms.NotifyIcon? _tray;
    private NativeWindow? _panel;
    private Notices? _notices;
    private UpdateNotice? _updateNotice;
    private GameNotice? _gameNotice;
    private HealthNotice? _healthNotice;
    private Action? _balloonClicked;
    private GameModeService? _gameMode;
    private FnKeyService? _fnKeys;
    private TemperatureAlertService? _tempAlert;
    private PowerSourceService? _powerSource;
    private KeyboardLightService? _keyboardLight;
    private ScreenColourService? _screenColour;
    private ShortcutService? _shortcuts;
    private GameOverlayService? _overlay;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Drawn by the CPU: the window is mostly still, and this keeps the graphics
        // driver out of the process, which costs 75 MB and a second at every start.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        if (e.Args is ["--pictures", var folder, ..])
        {
            SavePictures(folder, e.Args[2..]);
            return;
        }

        if (e.Args is ["--setup-art", var art])
        {
            SetupArt.Save(art);
            Shutdown();
            return;
        }

        if (e.Args.Contains("--sample") || e.Args.Contains("--look"))
        {
            OpenToLook(e.Args);
            return;
        }

        // One tray app per agent pipe, so a test pair can run beside the real one.
        _singleInstance = new Mutex(initiallyOwned: true, $@"Local\ControlDeck.App.{AgentProtocol.PipeName}", out var isFirst);
        var request = AppRequest.FromArgs(e.Args);
        if (!isFirst)
        {
            // Already running (for example started with Windows): opening the
            // Start Menu shortcut again just brings up the existing window, and
            // an entry of the taskbar menu does its work there.
            if (!e.Args.Contains("--background"))
            {
                AppRequests.Send(request);
            }

            Shutdown();
            return;
        }

        PanelLog.Write($"{Updater.AppName} {Updater.CurrentVersion} started{(e.Args.Length > 0 ? " with " + string.Join(' ', e.Args) : "")}");
        _gameMode = new GameModeService();
        _fnKeys = new FnKeyService(Dispatcher);
        _powerSource = new PowerSourceService(_gameMode);
        _screenColour = new ScreenColourService();
        _screenColour.ApplySaved();
        var source = new DeckSource();
        var quick = new QuickControls(source, _fnKeys.ShowPopup);
        _shortcuts = new ShortcutService(source.Settings);
        _overlay = new GameOverlayService(source, _fnKeys.ShowPopup, Dispatcher);
        _shortcuts.Pressed += action => Do(action, quick);

        _panel = new NativeWindow(source)
        {
            GameMode = _gameMode,
            FnKeys = _fnKeys,
            Shortcuts = _shortcuts,
            GameOverlay = _overlay,
            PowerSource = _powerSource,
            ScreenColour = _screenColour,
        };

        var readings = AddTray(quick, source, _panel);
        _gameMode.Changed += status => Dispatcher.BeginInvoke(() => readings.ShowGame(status.Active ? status.Game : null));
        _notices = new Notices(_panel, quick, (words, clicked) => Balloon(10_000, words.Title, words.Text, Forms.ToolTipIcon.Info, clicked));
        _tempAlert = new TemperatureAlertService();
        _tempAlert.Fired += (limit, cpu) => Dispatcher.BeginInvoke(() => _ = _notices.HeatAsync(limit, cpu));
        _tray!.BalloonTipClicked += (_, _) => _balloonClicked?.Invoke();
        _panel.Notices = _notices;
        _panel.Calibration.Told += words => _notices.Calibration(words);
        _keyboardLight = new KeyboardLightService(source);
        _overlay.Changed += _panel.ReadSettings;
        _updateNotice = new UpdateNotice(_panel, _notices);
        _gameNotice = new GameNotice(_panel, _notices);
        _healthNotice = new HealthNotice(_panel, _notices);

        // A minute after signing in, when the laptop has calmed down. Opening the window asks at once.
        var calm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        calm.Tick += (_, _) =>
        {
            calm.Stop();
            _panel.Updates.Start();
        };
        calm.Start();

        _panel.HiddenToTray += () => _notices.Tray();
        var taskbar = new TaskbarMenu();
        taskbar.Show(source.Settings().Profiles);
        _shortcuts.Changed += () => taskbar.Show(source.Settings().Profiles);

        _requests = new AppRequests();
        _requests.Came += asked => Dispatcher.BeginInvoke(() => Do(asked, _panel, quick));
        _requests.Listen();

        // "--background" is used by the start-with-Windows entry: tray icon only.
        if (!e.Args.Contains("--background"))
        {
            Do(request, _panel, quick);
        }
    }

    private void Do(ShortcutAction action, QuickControls quick)
    {
        if (action.Id == ShortcutAction.GameOverlay)
        {
            _overlay?.Toggle();
        }
        else
        {
            quick.Do(action);
        }
    }

    private static void Do(AppRequest request, NativeWindow window, QuickControls quick)
    {
        if (request.IsProfile)
        {
            quick.SetProfile(request.Value);
            return;
        }

        window.ShowPanel();
        if (request.Kind == "page")
        {
            window.Open(request.Value);
        }
    }

    /// <summary>The icon in the notification area, with its menu and readings.</summary>
    private TrayReadings AddTray(QuickControls quick, DeckSource source, NativeWindow window)
    {
        _tray = new Forms.NotifyIcon
        {
            Icon = TrayIcon.Create(),
            Visible = true,
        };
        TrayPanel? menu = null;
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                window.ShowPanel();
            }
            else if (args.Button == Forms.MouseButtons.Right)
            {
                (menu ??= new TrayPanel(quick, window.ShowPanel, window.ReloadPanel, Quit)).Toggle();
            }
        };
        quick.Changed += () =>
        {
            if (window.IsVisible)
            {
                _ = window.RefreshAsync();
            }
        };
        return new TrayReadings(_tray, source, Dispatcher);
    }

    /// <summary>
    /// Opens only a window, beside an installed Control Deck: no Fn keys and no
    /// Game Mode. "--sample" shows made-up data, with a
    /// tray icon and shortcuts of its own that change only that data.
    /// "--look" shows the laptop's own readings; the background service
    /// refuses changes from a copy that is not the installed one.
    /// </summary>
    private void OpenToLook(string[] args)
    {
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        if (args.Contains("--sample"))
        {
            var source = new DeckSource(new SampleAgent());
            var popup = new KeyPopup();
            void Say(FnPopup said, bool always) => popup.Present(said, source.Settings());
            var quick = new QuickControls(source, Say);
            _overlay = new GameOverlayService(source, Say, Dispatcher);
            _shortcuts = new ShortcutService(source.Settings);
            _shortcuts.Pressed += action => Do(action, quick);
            var sample = new NativeWindow(source, "Sample data") { ClosesApp = true, Shortcuts = _shortcuts, GameOverlay = _overlay };
            _overlay.Changed += sample.ReadSettings;
            MainWindow = sample;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            AddTray(quick, source, sample);
            _notices = sample.Notices = new Notices(sample, quick, (words, _) => sample.Notify(words.Title, warn: false));
            _updateNotice = new UpdateNotice(sample, _notices);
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
        else
        {
            new NativeWindow(new DeckSource(keeps: false), "Look only") { ClosesApp = true }.ShowPanel();
        }
    }

    private async void SavePictures(string folder, string[] only)
    {
        try
        {
            await Pictures.SaveAsync(folder, only);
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
        _keyboardLight?.Dispose();

        // A game still running: put the earlier profile back before the watcher goes away.
        _gameMode?.Shutdown(TimeSpan.FromSeconds(10));
        _gameMode?.Dispose();
        _requests?.Dispose();
        _shortcuts?.Dispose();
        _overlay?.Dispose();
        _fnKeys?.Dispose();
        _tempAlert?.Dispose();
        _notices?.Dispose();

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
