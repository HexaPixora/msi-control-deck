using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ControlDeck.App;

/// <summary>
/// The panel above the taskbar. It hosts the React UI in WebView2 and relays
/// its requests to the agent. Only commands on the agent's fixed list, plus
/// the local "icon" lookup, are accepted from the page.
/// </summary>
public partial class PanelWindow : Window
{
    private const string VirtualHost = "app.controldeck";
    private const double EdgeMargin = 12;

    // Chromium stops drawing a window it believes is covered by others. A panel
    // that is hidden and shown again can be left marked as covered and stay
    // black, so that check is off: this window is only shown to be looked at.
    private const string BrowserArguments = "--disable-features=CalculateNativeWinOcclusion";

    // The window's own background. A panel that is nothing but this colour has drawn nothing.
    private static readonly System.Drawing.Color Blank = System.Drawing.Color.FromArgb(9, 9, 11);

    private readonly AgentClient _agent = new();
    private readonly Updater _updater = new();
    private readonly Queue<DateTime> _rebuilds = new();
    private WebView2 _web;
    private Task? _starting;
    private DateTime _navigationStartedAt = DateTime.MinValue;
    private DateTime _navigatedAt = DateTime.MinValue;
    private int _showCount;
    private bool _keepOpen = SettingsStore.KeepOpen;
    private DateTime _hiddenAt = DateTime.MinValue;

    public PanelWindow()
    {
        InitializeComponent();
        _web = CreateWebView();
        Frame.Child = _web;
        Deactivated += (_, _) =>
        {
            if (!Pinned && !_keepOpen)
            {
                HidePanel();
            }
        };
        Closing += (_, e) =>
        {
            // Closing the window only hides it; Exit in the tray menu quits.
            e.Cancel = true;
            HidePanel();
        };
    }

    /// <summary>When set, the panel stays open after losing focus (development aid, "--pin").</summary>
    public bool Pinned { get; init; }

    public void TogglePanel()
    {
        // A tray click while the panel is open first deactivates (and hides) it;
        // without this check the same click would immediately reopen it.
        if (IsVisible || DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(250))
        {
            HidePanel();
            return;
        }

        ShowPanel();
    }

    public async void ShowPanel()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - EdgeMargin;
        Top = area.Bottom - Height - EdgeMargin;

        Show();
        Activate();

        var show = ++_showCount;
        if (_web.CoreWebView2 is null)
        {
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
        if (IsVisible)
        {
            _hiddenAt = DateTime.UtcNow;
            Hide();
        }
    }

    private static WebView2 CreateWebView() => new() { DefaultBackgroundColor = Blank };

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
                    MessageBox.Show(this, $"The panel could not start its web view.\n\n{ex.Message}", "Control Deck");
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
        if (web.CoreWebView2 is not { } core)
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

        if (web != _web || show != _showCount || !IsVisible)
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
        else if (IsVisible && show == _showCount && LooksBlank())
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

    /// <summary>True when the panel on screen shows nothing but its own background colour.</summary>
    private bool LooksBlank()
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out var r))
            {
                return false;
            }

            var width = r.Right - r.Left;
            var height = r.Bottom - r.Top;
            if (width < 64 || height < 64)
            {
                return false;
            }

            using var bitmap = new System.Drawing.Bitmap(width, height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(r.Left, r.Top, 0, 0, bitmap.Size);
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
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            return false; // the screen cannot be read, for example while it is locked
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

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
                Reply(core, new { id, ok = true, data = new { settings = SettingsStore.Load(), autostart = SettingsStore.Autostart } });
                return;
            }

            if (command == "set-settings")
            {
                var saved = SettingsStore.Save(arg);
                _keepOpen = SettingsStore.KeepOpen;
                Reply(core, new { id, ok = saved, data = saved, error = saved ? null : "settings could not be saved" });
                return;
            }

            if (command is "stop-app" or "force-stop-app")
            {
                Reply(core, await StopAppAsync(id, arg, force: command == "force-stop-app"));
                return;
            }

            if (!AgentProtocol.IsKnown(command))
            {
                Reply(core, new { id, ok = false, error = "unknown command" });
                return;
            }

            // Stopping a service can take up to its 15 second timeout.
            var response = await _agent.SendAsync(command, TimeSpan.FromSeconds(30), arg);
            Reply(core, new { id, ok = response.Ok, data = response.Data, error = response.Error });
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Reply(core, new { id, ok = false, error = "malformed request" });
        }
    }

    /// <summary>
    /// Stops an app in two stages. First its windows are asked to close, the
    /// same as clicking X, which has to happen here because the agent may run
    /// as a service with no access to the desktop. If a window is still open
    /// afterwards (a save prompt, or an app that hides to the tray) nothing is
    /// ended unless the user chose Force stop. Then the agent stops the app's
    /// services and ends whatever is left.
    /// </summary>
    private async Task<object> StopAppAsync(string id, string? key, bool force)
    {
        var list = await _agent.SendAsync(AgentProtocol.Apps, TimeSpan.FromSeconds(10));
        if (!list.Ok || list.Data is null)
        {
            return new { id, ok = false, error = list.Error ?? "agent did not return the app list" };
        }

        var app = list.Data.Value.Deserialize<List<AppInfo>>(AgentProtocol.Json)!
            .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (app is null)
        {
            return new { id, ok = true, data = new { stopped = true, message = "That app is no longer running." } };
        }

        if (!force && !app.IsProtected)
        {
            var stillOpen = await Task.Run(() => CloseWindows(app.Pids, TimeSpan.FromSeconds(5)));
            if (stillOpen)
            {
                return new
                {
                    id,
                    ok = true,
                    data = new
                    {
                        stopped = false,
                        needsForce = true,
                        message = $"{app.Name} was asked to close but is still running. It may be waiting for you to save, or it keeps running in the background.",
                    },
                };
            }
        }

        var response = await _agent.SendAsync(AgentProtocol.StopApp, TimeSpan.FromSeconds(60), app.Key);
        return new { id, ok = response.Ok, data = response.Data, error = response.Error };
    }

    /// <summary>Asks every window of these processes to close; returns true if any windowed process is still alive after the wait.</summary>
    private static bool CloseWindows(IReadOnlyList<int> pids, TimeSpan wait)
    {
        var windowed = new List<System.Diagnostics.Process>();
        var refused = false;
        foreach (var pid in pids)
        {
            try
            {
                var process = System.Diagnostics.Process.GetProcessById(pid);
                if (process.MainWindowHandle == IntPtr.Zero)
                {
                    process.Dispose();
                }
                else if (process.CloseMainWindow())
                {
                    windowed.Add(process);
                }
                else
                {
                    // A dialog is open in front of the window, or the app runs
                    // elevated and ignores us. Either way it was not closed politely.
                    refused = true;
                    process.Dispose();
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Gone already, or not ours to inspect.
            }
        }

        var deadline = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < deadline && windowed.Any(p => !p.HasExited))
        {
            Thread.Sleep(200);
        }

        var stillOpen = refused || windowed.Any(p => !p.HasExited);
        windowed.ForEach(p => p.Dispose());
        return stillOpen;
    }

    private static void Reply(CoreWebView2 core, object payload)
    {
        try
        {
            core.PostWebMessageAsJson(JsonSerializer.Serialize(payload, AgentProtocol.Json));
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // The page was rebuilt or closed while the answer was being prepared.
        }
    }
}
