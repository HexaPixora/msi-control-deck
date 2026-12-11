using System.Windows;
using ControlDeck.Core.Ipc;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>Tray application: an icon in the notification area and a panel above the taskbar.</summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _showRequest;
    private Forms.NotifyIcon? _tray;
    private PanelWindow? _panel;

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
            // Start Menu shortcut again just brings up the existing panel.
            if (!e.Args.Contains("--background"))
            {
                _showRequest.Set();
            }

            Shutdown();
            return;
        }

        PanelLog.Write($"Control Deck {Updater.CurrentVersion} started{(e.Args.Length > 0 ? " with " + string.Join(' ', e.Args) : "")}");
        _panel = new PanelWindow { Pinned = e.Args.Contains("--pin") };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Control Deck", null, (_, _) => _panel.ShowPanel());
        // If the panel ever stays blank, this starts its page again without quitting.
        menu.Items.Add("Reload panel", null, (_, _) => _panel.ReloadPanel());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = TrayIcon.Create(),
            Text = "Control Deck",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                _panel.TogglePanel();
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

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }

        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
