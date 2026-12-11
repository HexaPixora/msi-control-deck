using System.IO;
using System.Text.Json;
using System.Windows;
using ControlDeck.Core.Ipc;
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
    private bool _dialogOpen;

    public PanelWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) =>
        {
            if (!Pinned && !_keepOpen && !_dialogOpen)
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

    /// <summary>Watches for listed games; the panel only reads its state.</summary>
    internal GameModeService? GameMode { get; init; }

    internal FnKeyService? FnKeys { get; init; }
    /// <summary>Applies the chosen profile on a plug or unplug; the panel only reads its state.</summary>
    internal PowerSourceService? PowerSource { get; init; }
    /// <summary>The built-in screen's colour choice.</summary>
    internal ScreenColourService? ScreenColour { get; init; }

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
                FnKeys?.SettingsChanged();
                Reply(new { id, ok = saved, data = saved, error = saved ? null : "settings could not be saved" });
                return;
            }

            if (command is "stop-app" or "force-stop-app")
            {
                var outcome = await AppCloser.StopAsync(_agent, arg, force: command == "force-stop-app");
                Reply(new { id, ok = outcome.Ok, data = outcome.Data, error = outcome.Error });
                return;
            }

            if (command == "fn-keys-status")
            {
                Reply(new { id, ok = true, data = FnKeys?.Status });
                return;
            }

            if (command == "fn-keys-sample")
            {
                FnKeys?.ShowSample();
                Reply(new { id, ok = true, data = true });
                return;
            }

            if (command == "game-mode-status")
            {
                Reply(new { id, ok = true, data = GameMode?.Status });
                return;
            }

            if (command == "power-source-status")
            {
                Reply(new { id, ok = true, data = PowerSource?.Status });
                return;
            }

            if (command == "game-gpu-prefer")
            {
                var problem = GameMode?.PreferGpuNow(arg);
                Reply(new { id, ok = problem is null, data = problem is null, error = problem });
                return;
            }

            if (command == "screen-colour-status")
            {
                Reply(new { id, ok = ScreenColour is not null, data = ScreenColour?.Status });
                return;
            }

            if (command == "screen-colour-set")
            {
                if (ScreenColour is null || !ControlDeck.Core.Display.ScreenColour.TryParse(arg, out var mode))
                {
                    Reply(new { id, ok = false, error = "unknown screen colour" });
                    return;
                }

                var problem = ScreenColour.Set(mode);
                Reply(new { id, ok = problem is null, data = ScreenColour.Status, error = problem });
                return;
            }

            if (command == "open-night-light")
            {
                // Windows' own setting, for a schedule or a stronger warm tint.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true });
                Reply(new { id, ok = true, data = true });
                return;
            }

            if (command == "pick-exe")
            {
                Reply(new { id, ok = true, data = PickExecutable() });
                return;
            }

            if (command == AgentProtocol.DeviceInfo)
            {
                // The agent cannot see the screens or this app's version, so they are added here.
                var device = await _agent.SendAsync(command, TimeSpan.FromSeconds(30));
                var displays = await Task.Run(DisplayReader.Read);
                var trayVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
                Reply(new { id, ok = true, data = new { device = device.Ok ? device.Data : null, deviceError = device.Error, displays, trayVersion } });
                return;
            }

            if (!AgentProtocol.IsKnown(command))
            {
                Reply(new { id, ok = false, error = "unknown command" });
                return;
            }

            // Stopping a service can take up to its 15 second timeout.
            var response = await _agent.SendAsync(command, TimeSpan.FromSeconds(30), arg);
            if (command == AgentProtocol.LagGamesSet)
            {
                // Game Mode uses the same list of games.
                GameMode?.GamesChanged();
            }

            Reply(new { id, ok = response.Ok, data = response.Data, error = response.Error });
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Reply(new { id, ok = false, error = "malformed request" });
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

        // The panel hides when it loses focus; the file dialog must not close it.
        _dialogOpen = true;
        try
        {
            if (dialog.ShowDialog(this) != true || !ControlDeck.Core.GameMode.GameModeSettings.IsExecutablePath(dialog.FileName))
            {
                return null;
            }
        }
        finally
        {
            _dialogOpen = false;
            Activate();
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
        if (Web.CoreWebView2 is not { } core)
        {
            return false;
        }

        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = name, message }, AgentProtocol.Json));
        return true;
    }

    private void Reply(object payload) =>
        Web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload, AgentProtocol.Json));
}
