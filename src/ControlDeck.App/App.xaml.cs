using System.Windows;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>Tray application: an icon in the notification area and a panel above the taskbar.</summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private Forms.NotifyIcon? _tray;
    private PanelWindow? _panel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // One tray app per agent pipe, so a test pair can run beside the real one.
        _singleInstance = new Mutex(initiallyOwned: true, $@"Local\ControlDeck.App.{ControlDeck.Core.Ipc.AgentProtocol.PipeName}", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        _panel = new PanelWindow { Pinned = e.Args.Contains("--pin") };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Control Deck", null, (_, _) => _panel.ShowPanel());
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

        if (e.Args.Contains("--show"))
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
