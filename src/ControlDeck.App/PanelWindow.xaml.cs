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
    private bool _webReady;
    private DateTime _hiddenAt = DateTime.MinValue;

    public PanelWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) =>
        {
            if (!Pinned)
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

            if (!AgentProtocol.Commands.Contains(command))
            {
                Reply(new { id, ok = false, error = "unknown command" });
                return;
            }

            var response = await _agent.SendAsync(command, TimeSpan.FromSeconds(10));
            Reply(new { id, ok = response.Ok, data = response.Data, error = response.Error });
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Reply(new { id, ok = false, error = "malformed request" });
        }
    }

    private void Reply(object payload) =>
        Web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload, AgentProtocol.Json));
}
