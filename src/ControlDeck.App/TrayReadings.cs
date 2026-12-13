using System.Windows.Threading;
using ControlDeck.App.Native;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>
/// Temperatures and fan speed on the tray icon. Windows says when the pointer
/// moves over the icon but not when it leaves, so the newest reading is asked
/// for while the pointer stays where it was last seen there, and nothing is
/// asked otherwise. The service takes these readings anyway.
/// </summary>
internal sealed class TrayReadings
{
    private readonly Forms.NotifyIcon _icon;
    private readonly DeckSource _source;
    private readonly DispatcherTimer _timer;
    private System.Drawing.Point _seen;
    private HistorySample? _sample;
    private string? _game;
    private bool _asking;

    public TrayReadings(Forms.NotifyIcon icon, DeckSource source, Dispatcher ui)
    {
        _icon = icon;
        _source = source;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, (_, _) => Tick(), ui) { IsEnabled = false };
        icon.MouseMove += (_, _) =>
        {
            _seen = Forms.Control.MousePosition;
            if (!_timer.IsEnabled)
            {
                _timer.Start();
                _ = AskAsync();
            }
        };
        Write();
    }

    /// <summary>The game Game Mode is on for, or null.</summary>
    public void ShowGame(string? game)
    {
        _game = game;
        Write();
    }

    private void Tick()
    {
        if (Forms.Control.MousePosition != _seen)
        {
            _timer.Stop();
            return;
        }

        _ = AskAsync();
    }

    private async Task AskAsync()
    {
        if (_asking)
        {
            return;
        }

        _asking = true;
        var (report, _) = await _source.AskAsync<HistoryReport>(AgentProtocol.History, "latest", seconds: 5);
        _asking = false;
        _sample = report?.Samples is [.., var newest] ? newest : null;
        Write();
    }

    private void Write()
    {
        var text = TrayText.Tooltip(_sample, _game, DateTimeOffset.Now);
        if (_icon.Text != text)
        {
            _icon.Text = text;
        }
    }
}
