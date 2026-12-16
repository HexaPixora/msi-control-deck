using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ControlDeck.App.Native;
using ControlDeck.Core.FnKeys;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App;

/// <summary>
/// Shows temperatures, fan speed and FPS on top of a listed game while that
/// game is in front, and has its frames counted for the history of games. With
/// both switched off it does nothing at all: no timer runs. The readings are
/// the ones the service takes anyway; only the frames are counted for this,
/// and only while a game is in front.
/// </summary>
internal sealed class GameOverlayService : IDisposable
{
    private static readonly TimeSpan WithGame = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WithoutGame = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan GamesAge = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ExampleLasts = TimeSpan.FromSeconds(8);

    private readonly DeckSource _source;
    private readonly Action<FnPopup, bool> _popup;
    private readonly DispatcherTimer _timer;
    private OverlayPicture? _picture;
    private OverlaySettings _settings;
    private bool _countsForHistory;
    private bool _savesSessions = true;
    private IReadOnlyList<string> _games = [];
    private DateTimeOffset _gamesReadAt = DateTimeOffset.MinValue;
    private DateTimeOffset _exampleUntil = DateTimeOffset.MinValue;
    private int _frontPid;
    private string? _frontName;
    private bool _busy;
    private string? _told;

    public GameOverlayService(DeckSource source, Action<FnPopup, bool> popup, Dispatcher ui)
    {
        _source = source;
        _popup = popup;
        Read();
        _timer = new DispatcherTimer(WithoutGame, DispatcherPriority.Background, (_, _) => _ = TickAsync(), ui) { IsEnabled = false };
        Run();
    }

    /// <summary>Switched on or off with its shortcut.</summary>
    public event Action? Changed;

    private bool IsExample => DateTimeOffset.Now < _exampleUntil;

    public void SettingsChanged()
    {
        Read();
        Run();
        if (_timer.IsEnabled)
        {
            _ = TickAsync();
        }
    }

    /// <summary>The user changed the list of games, or whether they go into the history: both are read again for the program in front.</summary>
    public void GamesChanged()
    {
        _games = [];
        _gamesReadAt = DateTimeOffset.MinValue;
        _frontPid = 0;
    }

    /// <summary>For its shortcut. A popup says what was set, unless a game is in front: there the figures themselves do.</summary>
    public void Toggle()
    {
        var on = !_settings.Enabled;
        var inGame = _picture is { IsVisible: true } && !IsExample;
        if (!_source.Change(s => SettingsEdit.Set(s, JsonValue.Create(on), "overlay", "enabled")))
        {
            _popup(FnPopups.Problem("Setting not saved"), true);
            return;
        }

        SettingsChanged();
        Changed?.Invoke();
        if (!inGame)
        {
            _popup(FnPopups.Overlay(on), false);
        }
    }

    /// <summary>Shows the figures in the corner of the screen for a few seconds, without a game.</summary>
    public void Example()
    {
        _exampleUntil = DateTimeOffset.Now + ExampleLasts;
        Run();
        _ = TickAsync();
    }

    public void Dispose()
    {
        _timer.Stop();
        _picture?.Dispose();
        _picture = null;
    }

    private void Run()
    {
        var shows = (_settings.Enabled || IsExample) && _settings.ShowsAnything;
        _timer.IsEnabled = shows || _countsForHistory;
        if (!shows)
        {
            _picture?.Hide();
        }
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_settings))]
    private void Read()
    {
        var settings = _source.Settings();
        (_settings, _countsForHistory) = (settings.Overlay, settings.CountFps);
    }

    private async Task TickAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            if (IsExample)
            {
                await ShowExampleAsync();
            }
            else
            {
                Run();
                if (_timer.IsEnabled)
                {
                    await ShowOnGameAsync();
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            // Nothing about the figures is worth disturbing a game for.
            Tell($"Game figures not shown: {ex.Message}");
            _picture?.Hide();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ShowExampleAsync()
    {
        _timer.Interval = WithGame;
        var report = await ReadingsAsync();
        if (!IsExample)
        {
            return;
        }

        var screen = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? default;
        Draw(report, (screen.X, screen.Y, screen.Width, screen.Height));
    }

    private async Task ShowOnGameAsync()
    {
        var window = GetForegroundWindow();
        _ = GetWindowThreadProcessId(window, out var pid);
        if (window == IntPtr.Zero || pid == 0 || !await IsGameAsync((int)pid))
        {
            _timer.Interval = WithoutGame;
            _picture?.Hide();
            return;
        }

        var shows = _settings is { Enabled: true, ShowsAnything: true };
        var counts = (shows && _settings.Fps) || (_countsForHistory && _savesSessions);
        _timer.Interval = shows ? WithGame : WithoutGame;
        var report = counts ? await CountAsync((int)pid) : shows ? await ReadingsAsync() : null;

        // The user may have left the game or switched the figures off while the service answered.
        if (_settings is not { Enabled: true, ShowsAnything: true } || GetForegroundWindow() != window || !GetClientRect(window, out var area))
        {
            _picture?.Hide();
            return;
        }

        var corner = default(WindowPoint);
        ClientToScreen(window, ref corner);
        Draw(report, (corner.X, corner.Y, area.Right, area.Bottom));
    }

    /// <summary>The readings and the frames of the game. Counting costs each frame a few millionths of a second.</summary>
    private async Task<OverlayReport?> CountAsync(int pid)
    {
        var (report, problem) = await _source.AskAsync<OverlayReport>(AgentProtocol.Overlay, pid.ToString(System.Globalization.CultureInfo.InvariantCulture), seconds: 5);
        if ((problem ?? report?.FpsError) is { } wrong)
        {
            Tell($"Game figures: {wrong}");
        }

        return report;
    }

    /// <summary>Only the readings the service takes anyway; nothing is counted.</summary>
    private async Task<OverlayReport> ReadingsAsync()
    {
        var (history, _) = await _source.AskAsync<HistoryReport>(AgentProtocol.History, "latest", seconds: 5);
        return new OverlayReport(null, null, history?.Samples is [.., var newest] ? newest : null);
    }

    private void Draw(OverlayReport? report, (int X, int Y, int Width, int Height) area)
    {
        _picture ??= new OverlayPicture();
        _picture.Show(OverlayText.Figures(_settings, report, DateTimeOffset.Now), _settings.Corner, area);
    }

    /// <summary>Whether the program in front is on the user's list. Its name is looked up once per program; the program itself is not opened.</summary>
    private async Task<bool> IsGameAsync(int pid)
    {
        if (pid != _frontPid)
        {
            _frontPid = pid;
            try
            {
                using var process = Process.GetProcessById(pid);
                _frontName = GameList.Normalize(process.ProcessName);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                _frontName = null;
            }

            if (_frontName is not null && !_games.Contains(_frontName) && DateTimeOffset.Now - _gamesReadAt >= GamesAge)
            {
                _gamesReadAt = DateTimeOffset.Now;
                var (status, _) = await _source.AskAsync<LagStatus>(AgentProtocol.LagStatus, seconds: 10);
                _games = status?.Games ?? _games;
                _savesSessions = status?.SavesSessions ?? _savesSessions;
            }
        }

        return _frontName is not null && _games.Contains(_frontName);
    }

    /// <summary>Writes a problem to the log once, not every second.</summary>
    private void Tell(string problem)
    {
        if (problem != _told)
        {
            _told = problem;
            PanelLog.Write(problem);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowArea
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out WindowArea area);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref WindowPoint point);
}
