using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using ControlDeck.Core.Ipc;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ControlDeck.App;

/// <summary>
/// The app's window. It hosts the React UI in WebView2 and relays
/// its requests to the agent. Closing it leaves the tray icon running. Only
/// commands on the agent's fixed list, plus the app's own below, are accepted
/// from the page.
/// </summary>
public partial class PanelWindow : Window
{
    private const string VirtualHost = "app.controldeck";

    // Chromium stops drawing a window it believes is covered by others. A window
    // that is hidden and shown again can be left marked as covered and stay
    // black, so that check is off. Minimising hides the page instead.
    private const string BrowserArguments = "--disable-features=CalculateNativeWinOcclusion";

    // The window's own background. A page that is nothing but this colour has drawn nothing.
    private static readonly System.Drawing.Color Blank = System.Drawing.Color.FromArgb(9, 9, 11);

    private readonly AgentClient _agent = new();
    private readonly Updater _updater = new();
    private readonly Queue<DateTime> _rebuilds = new();
    private WebView2 _web;
    private Task? _starting;
    private DateTime _navigationStartedAt = DateTime.MinValue;
    private DateTime _navigatedAt = DateTime.MinValue;
    private int _showCount;
    private readonly WindowPlace _place = WindowPlace.Load();
    private bool _minimized;
    private bool _quitting;

    public PanelWindow()
    {
        InitializeComponent();
        _web = CreateWebView();
        Frame.Child = _web;
        _place.ApplyTo(this);
        SourceInitialized += (_, _) => TitleBar.Paint(this, SettingsStore.Theme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsPreferenceChanged;
        StateChanged += (_, _) => OnStateChanged();
        Closing += (_, e) =>
        {
            if (_quitting)
            {
                return;
            }

            // Closing the window only hides it; Exit in the tray menu quits.
            e.Cancel = true;
            HidePanel();
        };
        Closed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsPreferenceChanged;
    }

    /// <summary>The first time the window is closed to the tray, so the user can be told the app is still there.</summary>
    public event Action? HiddenToTray;

    /// <summary>Watches for listed games; the panel only reads its state.</summary>
    internal GameModeService? GameMode { get; init; }

    internal FnKeyService? FnKeys { get; init; }
    /// <summary>Applies the chosen profile on a plug or unplug; the panel only reads its state.</summary>
    internal PowerSourceService? PowerSource { get; init; }
    /// <summary>The built-in screen's colour choice.</summary>
    internal ScreenColourService? ScreenColour { get; init; }

    /// <summary>Opens the window, or brings it back from the taskbar or from behind other windows.</summary>
    public async void ShowPanel()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this);
        }

        Activate();

        var show = ++_showCount;
        if (CoreOf(_web) is null)
        {
            if (_starting is { IsCompleted: true })
            {
                // It ran before and is gone, for example after its browser stopped too often.
                await RebuildWebAsync("the web view was gone when the panel opened", force: true);
                return;
            }

            // The first opening starts the web view; the page is checked once it has loaded.
            await StartWebAsync();
            return;
        }

        await CheckPageAsync(show);
    }

    /// <summary>Starts the panel's web view again from nothing, the same as quitting and reopening the app.</summary>
    public async void ReloadPanel()
    {
        await RebuildWebAsync("reload chosen from the tray menu", force: true);
        ShowPanel();
    }

    private void HidePanel()
    {
        if (!IsVisible)
        {
            return;
        }

        _place.TakeFrom(this);
        var first = !_place.TrayExplained;
        _place.TrayExplained = true;
        _place.Save();
        Hide();
        if (first)
        {
            HiddenToTray?.Invoke();
        }
    }

    /// <summary>Lets the window really close, and remembers its size and place if it is open.</summary>
    public void PrepareToQuit()
    {
        _quitting = true;
        if (IsVisible)
        {
            _place.TakeFrom(this);
            _place.Save();
        }
    }

    /// <summary>A minimised page is hidden, so it stops asking for readings, and is checked when it comes back.</summary>
    private void OnStateChanged()
    {
        var minimized = WindowState == WindowState.Minimized;
        if (minimized == _minimized)
        {
            return;
        }

        _minimized = minimized;
        _web.Visibility = minimized ? Visibility.Hidden : Visibility.Visible;
        if (!minimized && IsVisible)
        {
            _ = CheckPageAsync(++_showCount);
        }
    }

    private void OnWindowsPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.General)
        {
            Dispatcher.BeginInvoke(() => TitleBar.Paint(this, SettingsStore.Theme));
        }
    }

    private WebView2 CreateWebView() => new() { DefaultBackgroundColor = Blank, Visibility = _minimized ? Visibility.Hidden : Visibility.Visible };

    /// <summary>The running web view, or null when it has not started or its browser has stopped (then the property throws).</summary>
    private static CoreWebView2? CoreOf(WebView2 web)
    {
        try
        {
            return web.CoreWebView2;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private Task StartWebAsync() => _starting ??= StartWebCoreAsync();

    private async Task StartWebCoreAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            var web = _web;
            try
            {
                await InitializeWebAsync(web);
                return;
            }
            catch (Exception ex) when (ex is not FileNotFoundException && attempt < 3)
            {
                PanelLog.Write($"web view start {attempt} failed: {ex.GetType().Name}: {ex.Message}");
                if (web != _web)
                {
                    return; // replaced meanwhile; the new one is started by whoever replaced it
                }

                // A browser left from the copy that was just closed, for example by
                // an update, may still be shutting down. A control whose start
                // failed cannot be started again, so a fresh one is used.
                await Task.Delay(TimeSpan.FromSeconds(2));
                SwapWebView();
            }
            catch (Exception ex)
            {
                PanelLog.Write($"web view could not start: {ex.GetType().Name}: {ex.Message}");
                if (web == _web)
                {
                    _starting = null;
                    MessageBox.Show(this, $"The window could not start its web view.\n\n{ex.Message}", "Control Deck");
                }

                return;
            }
        }
    }

    private async Task InitializeWebAsync(WebView2 web)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            throw new FileNotFoundException("UI files are missing. Run \"pnpm build\" in the ui folder, then rebuild.", root);
        }

        // Browser profile data stays beside the app instead of in the user profile on C:.
        var dataFolder = Path.Combine(AppContext.BaseDirectory, "webview-data");
        var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = BrowserArguments };
        var environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
        await web.EnsureCoreWebView2Async(environment);
        if (web != _web)
        {
            return;
        }

        PanelLog.Write($"web view started, runtime {environment.BrowserVersionString}");

        var core = web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.SetVirtualHostNameToFolderMapping(VirtualHost, root, CoreWebView2HostResourceAccessKind.Deny);

        // The page may only ever be our own local files.
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{VirtualHost}/", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
            }
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (web != _web)
            {
                return;
            }

            _navigatedAt = DateTime.UtcNow;
            if (!e.IsSuccess)
            {
                PanelLog.Write($"page did not load: {e.WebErrorStatus}");
            }

            if (IsVisible)
            {
                _ = CheckPageAsync(_showCount);
            }
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessage;
        core.ProcessFailed += (_, e) => OnProcessFailed(web, e);

        _navigationStartedAt = DateTime.UtcNow;
        _navigatedAt = DateTime.MinValue;
        core.Navigate($"https://{VirtualHost}/index.html");
    }

    private void OnProcessFailed(WebView2 web, CoreWebView2ProcessFailedEventArgs e)
    {
        PanelLog.Write($"web view process failed: {e.ProcessFailedKind}, reason {e.Reason}, exit code {e.ExitCode}");
        if (web != _web)
        {
            return;
        }

        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            // Not from inside the control's own event: it is replaced once this handler has returned.
            var reason = $"its {e.ProcessFailedKind}";
            Dispatcher.InvokeAsync(() => RebuildWebAsync(reason));
        }
        else if (IsVisible)
        {
            // The browser restarts its GPU and helper processes itself; make sure the panel draws again.
            var show = _showCount;
            Dispatcher.InvokeAsync(() => CheckPageAsync(show));
        }
    }

    /// <summary>
    /// Once the panel is open, makes sure the page still answers and has drawn
    /// something. If it has not, the web view is built again, which is what
    /// quitting and reopening the app would do, instead of leaving it black.
    /// </summary>
    private async Task CheckPageAsync(int show)
    {
        var web = _web;
        if (CoreOf(web) is not { } core)
        {
            return;
        }

        if (_navigatedAt == DateTime.MinValue)
        {
            if (DateTime.UtcNow - _navigationStartedAt < TimeSpan.FromSeconds(10))
            {
                return; // still loading; checked when the load completes
            }
        }
        else
        {
            // Give a page that has only just loaded time to draw its first screen.
            var settle = _navigatedAt + TimeSpan.FromSeconds(2) - DateTime.UtcNow;
            await Task.Delay(settle > TimeSpan.FromMilliseconds(600) ? settle : TimeSpan.FromMilliseconds(600));
        }

        if (web != _web || show != _showCount || !IsVisible || _minimized)
        {
            return;
        }

        string? answer = null;
        try
        {
            var probe = core.ExecuteScriptAsync("document.getElementById('root')?.childElementCount ?? 0");
            if (await Task.WhenAny(probe, Task.Delay(TimeSpan.FromSeconds(3))) == probe)
            {
                answer = await probe;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
        }

        if (web != _web)
        {
            return;
        }

        if (answer is null or "0" or "null")
        {
            await RebuildWebAsync(answer is null ? "the page did not answer" : "the page was empty");
        }
        else if (IsVisible && !_minimized && show == _showCount && LooksBlank())
        {
            await RebuildWebAsync("the page answered but nothing was drawn");
        }
    }

    private async Task RebuildWebAsync(string reason, bool force = false)
    {
        var now = DateTime.UtcNow;
        while (_rebuilds.Count > 0 && now - _rebuilds.Peek() > TimeSpan.FromMinutes(5))
        {
            _rebuilds.Dequeue();
        }

        if (!force && _rebuilds.Count >= 3)
        {
            PanelLog.Write($"not rebuilding the web view ({reason}): it was already rebuilt 3 times in 5 minutes");
            return;
        }

        _rebuilds.Enqueue(now);
        PanelLog.Write($"rebuilding the web view: {reason}");
        SwapWebView();
        _starting = null;
        await StartWebAsync();
    }

    private void SwapWebView()
    {
        var old = _web;
        _web = CreateWebView();
        Frame.Child = _web;
        _navigationStartedAt = DateTime.UtcNow;
        _navigatedAt = DateTime.MinValue;
        old.Dispose();
    }

    /// <summary>True when the page on screen shows nothing but its own background colour.</summary>
    private bool LooksBlank()
    {
        try
        {
            // The page's own area: the title bar above it is drawn by Windows either way.
            var topLeft = Frame.PointToScreen(new Point(0, 0));
            var bottomRight = Frame.PointToScreen(new Point(Frame.ActualWidth, Frame.ActualHeight));
            var (left, top) = ((int)topLeft.X, (int)topLeft.Y);
            var width = (int)bottomRight.X - left;
            var height = (int)bottomRight.Y - top;
            if (width < 64 || height < 64)
            {
                return false;
            }

            using var bitmap = new System.Drawing.Bitmap(width, height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(left, top, 0, 0, bitmap.Size);
            }

            // Even the start-up screen has its logo, and every view has text.
            var drawn = 0;
            for (var y = 8; y < height - 8; y += 8)
            {
                for (var x = 8; x < width - 8; x += 8)
                {
                    var c = bitmap.GetPixel(x, y);
                    if (Math.Abs(c.R - Blank.R) + Math.Abs(c.G - Blank.G) + Math.Abs(c.B - Blank.B) > 12 && ++drawn >= 12)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ExternalException or ArgumentException or InvalidOperationException)
        {
            return false; // the screen cannot be read, for example while it is locked
        }
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (sender is not CoreWebView2 core)
        {
            return;
        }

        string id = "";
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var rootElement = message.RootElement;
            id = rootElement.GetProperty("id").GetString() ?? "";
            var command = rootElement.GetProperty("command").GetString() ?? "";
            var arg = rootElement.TryGetProperty("arg", out var argElement) && argElement.ValueKind == JsonValueKind.String
                ? argElement.GetString()
                : null;

            if (command == "ready")
            {
                // The page has drawn its first screen.
                PanelLog.Write("page ready");
                return;
            }

            if (command == "icon")
            {
                var dataUrl = await Task.Run(() => ExecutableIcons.GetDataUrl(arg));
                Reply(core, new { id, ok = true, data = dataUrl });
                return;
            }

            if (command == "update-check")
            {
                Reply(core, new { id, ok = true, data = await _updater.CheckAsync() });
                return;
            }

            if (command == "update-install")
            {
                Reply(core, new { id, ok = true, data = await _updater.InstallAsync() });
                return;
            }

            if (command == "shut-down")
            {
                // A normal shutdown, not a forced one: programs with unsaved work can still stop it.
                var tool = System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tool, "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
                Reply(core, new { id, ok = true, data = true });
                return;
            }

            if (command == "get-settings")
            {
                Reply(core, new { id, ok = true, data = new { settings = SettingsStore.Load(), autostart = SettingsStore.Autostart, version = Updater.CurrentVersion } });
                return;
            }

            if (command == "set-settings")
            {
                var saved = SettingsStore.Save(arg);
                TitleBar.Paint(this, SettingsStore.Theme);
                FnKeys?.SettingsChanged();
                Reply(core, new { id, ok = saved, data = saved, error = saved ? null : "settings could not be saved" });
                return;
            }

            if (command is "stop-app" or "force-stop-app")
            {
                var outcome = await AppCloser.StopAsync(_agent, arg, force: command == "force-stop-app");
                Reply(core, new { id, ok = outcome.Ok, data = outcome.Data, error = outcome.Error });
                return;
            }

            if (command == "fn-keys-status")
            {
                Reply(core, new { id, ok = true, data = FnKeys?.Status });
                return;
            }

            if (command == "fn-keys-sample")
            {
                FnKeys?.ShowSample();
                Reply(core, new { id, ok = true, data = true });
                return;
            }

            if (command == "game-mode-status")
            {
                Reply(core, new { id, ok = true, data = GameMode?.Status });
                return;
            }

            if (command == "power-source-status")
            {
                Reply(core, new { id, ok = true, data = PowerSource?.Status });
                return;
            }

            if (command == "game-info")
            {
                Reply(core, new { id, ok = true, data = await Task.Run(() => GameLibrary.Describe(arg)) });
                return;
            }

            if (command == "game-added")
            {
                // The user just picked this game by its file: note where it is, for its title and logo.
                GameLibrary.Remember(arg);
                Reply(core, new { id, ok = true, data = true });
                return;
            }

            if (command == "game-gpu-prefer")
            {
                var problem = GameMode?.PreferGpuNow(arg);
                Reply(core, new { id, ok = problem is null, data = problem is null, error = problem });
                return;
            }

            if (command == "screen-colour-status")
            {
                Reply(core, new { id, ok = ScreenColour is not null, data = ScreenColour?.Status });
                return;
            }

            if (command == "screen-colour-set")
            {
                if (ScreenColour is null || !ControlDeck.Core.Display.ScreenColour.TryParse(arg, out var mode))
                {
                    Reply(core, new { id, ok = false, error = "unknown screen colour" });
                    return;
                }

                var problem = ScreenColour.Set(mode);
                Reply(core, new { id, ok = problem is null, data = ScreenColour.Status, error = problem });
                return;
            }

            if (command == "open-night-light")
            {
                // Windows' own setting, for a schedule or a stronger warm tint.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true });
                Reply(core, new { id, ok = true, data = true });
                return;
            }

            if (command == "pick-exe")
            {
                Reply(core, new { id, ok = true, data = PickExecutable() });
                return;
            }

            if (command == AgentProtocol.DeviceInfo)
            {
                // The agent cannot see the screens or this app's version, so they are added here.
                var device = await _agent.SendAsync(command, TimeSpan.FromSeconds(30));
                var displays = await Task.Run(DisplayReader.Read);
                var trayVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
                Reply(core, new { id, ok = true, data = new { device = device.Ok ? device.Data : null, deviceError = device.Error, displays, trayVersion } });
                return;
            }

            if (!AgentProtocol.IsKnown(command))
            {
                Reply(core, new { id, ok = false, error = "unknown command" });
                return;
            }

            // Stopping a service can take up to its 15 second timeout.
            var response = await _agent.SendAsync(command, TimeSpan.FromSeconds(30), arg);
            if (command == AgentProtocol.LagGamesSet)
            {
                // Game Mode uses the same list of games.
                GameMode?.GamesChanged();
            }

            Reply(core, new { id, ok = response.Ok, data = response.Data, error = response.Error });
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Reply(core, new { id, ok = false, error = "malformed request" });
        }
    }

    /// <summary>Lets the user browse to a game. Returns its path and a display name, or null when cancelled.</summary>
    private object? PickExecutable()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a game",
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
            DereferenceLinks = true,
        };

        if (dialog.ShowDialog(this) != true || !ControlDeck.Core.GameMode.GameModeSettings.IsExecutablePath(dialog.FileName))
        {
            return null;
        }

        var path = dialog.FileName;
        string? description = null;
        try
        {
            description = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable version information: the file name is used instead.
        }

        return new { path, name = string.IsNullOrWhiteSpace(description) ? Path.GetFileNameWithoutExtension(path) : description.Trim() };
    }

    /// <summary>Pushes an event the page did not ask for, such as the temperature alert. False when the page is not loaded.</summary>
    internal bool PostEvent(string name, string message)
    {
        return CoreOf(_web) is { } core && Post(core, new { @event = name, message });
    }

    private static void Reply(CoreWebView2 core, object payload) => Post(core, payload);

    private static bool Post(CoreWebView2 core, object payload)
    {
        try
        {
            core.PostWebMessageAsJson(JsonSerializer.Serialize(payload, AgentProtocol.Json));
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // The page was rebuilt or closed while the answer was being prepared.
            return false;
        }
    }
}
