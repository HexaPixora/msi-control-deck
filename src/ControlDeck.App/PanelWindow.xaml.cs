using System.IO;
using System.Text.Json;
using System.Windows;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using Microsoft.Web.WebView2.Core;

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

    private readonly AgentClient _agent = new();
    private readonly Updater _updater = new();
    private bool _webReady;
    private bool _keepOpen = SettingsStore.KeepOpen;
    private DateTime _hiddenAt = DateTime.MinValue;

    public PanelWindow()
    {
        InitializeComponent();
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

        if (!_webReady)
        {
            _webReady = true;
            try
            {
                await InitializeWebAsync();
            }
            catch (Exception ex)
            {
                _webReady = false;
                MessageBox.Show(this, $"The panel could not start its web view.\n\n{ex.Message}", "Control Deck");
            }
        }
    }

    private void HidePanel()
    {
        if (IsVisible)
        {
            _hiddenAt = DateTime.UtcNow;
            Hide();
        }
    }

    private async Task InitializeWebAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            throw new FileNotFoundException("UI files are missing. Run \"pnpm build\" in the ui folder, then rebuild.", root);
        }

        // Browser profile data stays beside the app instead of in the user profile on C:.
        var dataFolder = Path.Combine(AppContext.BaseDirectory, "webview-data");
        var environment = await CoreWebView2Environment.CreateAsync(null, dataFolder);
        await Web.EnsureCoreWebView2Async(environment);

        var core = Web.CoreWebView2;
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
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessage;

        core.Navigate($"https://{VirtualHost}/index.html");
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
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

            if (command == "icon")
            {
                var dataUrl = await Task.Run(() => ExecutableIcons.GetDataUrl(arg));
                Reply(new { id, ok = true, data = dataUrl });
                return;
            }

            if (command == "update-check")
            {
                Reply(new { id, ok = true, data = await _updater.CheckAsync() });
                return;
            }

            if (command == "update-install")
            {
                Reply(new { id, ok = true, data = await _updater.InstallAsync() });
                return;
            }

            if (command == "shut-down")
            {
                // A normal shutdown, not a forced one: programs with unsaved work can still stop it.
                var tool = System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tool, "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
                Reply(new { id, ok = true, data = true });
                return;
            }

            if (command == "get-settings")
            {
                Reply(new { id, ok = true, data = new { settings = SettingsStore.Load(), autostart = SettingsStore.Autostart } });
                return;
            }

            if (command == "set-settings")
            {
                var saved = SettingsStore.Save(arg);
                _keepOpen = SettingsStore.KeepOpen;
                Reply(new { id, ok = saved, data = saved, error = saved ? null : "settings could not be saved" });
                return;
            }

            if (command is "stop-app" or "force-stop-app")
            {
                Reply(await StopAppAsync(id, arg, force: command == "force-stop-app"));
                return;
            }

            if (!AgentProtocol.IsKnown(command))
            {
                Reply(new { id, ok = false, error = "unknown command" });
                return;
            }

            // Stopping a service can take up to its 15 second timeout.
            var response = await _agent.SendAsync(command, TimeSpan.FromSeconds(30), arg);
            Reply(new { id, ok = response.Ok, data = response.Data, error = response.Error });
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Reply(new { id, ok = false, error = "malformed request" });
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

    private void Reply(object payload) =>
        Web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload, AgentProtocol.Json));
}
