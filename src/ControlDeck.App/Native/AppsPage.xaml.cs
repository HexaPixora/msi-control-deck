using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>Running apps and services, largest first, each with a stop button.</summary>
public partial class AppsPage : UserControl, IDeckPage
{
    private readonly NativeWindow _deck;
    private readonly Poll _services;
    private readonly ObservableCollection<ListRow> _rows = [];
    private readonly Dictionary<string, ListRow> _known = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ServiceInfo>? _serviceList;
    private string? _serviceError;
    private bool _live;
    private bool _showServices;

    internal AppsPage(NativeWindow deck)
    {
        _deck = deck;
        InitializeComponent();
        _services = new Poll(deck.Settings.ServicesEvery, LoadServicesAsync);
        List.ItemsSource = _rows;
        Tabs.Chosen += tab =>
        {
            _showServices = tab == "services";
            SetLive(_live);
            ShowList();
        };
        ShowList();
    }

    public bool FillsWindow => true;

    public void SetLive(bool live)
    {
        _live = live;
        _services.Run(live && _showServices);
    }

    public void Show(StatusReport? status)
    {
        _services.Every = _deck.Settings.ServicesEvery;
        ShowList();
    }

    /// <summary>Called by the window when its list of apps was read again.</summary>
    internal void ShowList()
    {
        var apps = _deck.Apps;
        Tabs.Offer("List", [new Choice("apps", Count("Apps", apps?.Count), ""), new Choice("services", Count("Services", _serviceList?.Count), "")]);
        Tabs.Value = _showServices ? "services" : "apps";
        Search.Tag = _showServices ? "Search services" : "Search apps";
        AppHeadings.ShowIf(!_showServices);
        ServiceHeadings.ShowIf(_showServices);
        List.ItemTemplate = (DataTemplate)Resources[_showServices ? "ServiceTemplate" : "AppTemplate"];

        var needle = Search.Text.Trim();
        bool Matches(params string?[] texts) => needle.Length == 0 || texts.Any(t => t?.Contains(needle, StringComparison.CurrentCultureIgnoreCase) == true);

        var wanted = new List<ListRow>();
        if (_showServices)
        {
            foreach (var service in (_serviceList ?? []).Where(s => Matches(s.DisplayName, s.Name)))
            {
                wanted.Add(RowFor("service|" + service.Name).Show(service));
            }
        }
        else
        {
            var largest = Math.Max(1, apps is [var first, ..] ? first.PrivateBytes : 1);
            foreach (var app in (apps ?? []).Where(a => (_deck.Settings.ShowProtected || !a.IsProtected) && Matches(a.Name, a.Publisher)))
            {
                wanted.Add(RowFor("app|" + app.Key).Show(app, largest));
            }
        }

        Arrange(wanted);
        var loaded = _showServices ? _serviceList is not null : apps is not null;
        var error = _showServices ? _serviceError : _deck.AppsError;
        Empty.Say(wanted.Count > 0 ? null
            : loaded ? needle.Length > 0 ? $"Nothing matches \"{Search.Text}\"." : "Nothing to show."
            : error is null ? "Loading…" : $"Cannot reach the background service: {error}");
    }

    private static string Count(string name, int? count) => count is { } n ? $"{name}  {n}" : name;

    private ListRow RowFor(string key) => _known.TryGetValue(key, out var row) ? row : _known[key] = new ListRow(key);

    /// <summary>Moves the rows into the new order one by one, so the list keeps its place and its open rows.</summary>
    private void Arrange(List<ListRow> wanted)
    {
        var keep = wanted.ToHashSet();
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(_rows[i]))
            {
                _rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < _rows.Count && _rows[i] == wanted[i])
            {
                continue;
            }

            var at = _rows.IndexOf(wanted[i]);
            if (at >= 0)
            {
                _rows.Move(at, i);
            }
            else
            {
                _rows.Insert(i, wanted[i]);
            }
        }

        // Rows of apps that ended are forgotten once nothing on them is open.
        var running = (_deck.Apps ?? []).Select(a => "app|" + a.Key).Concat((_serviceList ?? []).Select(s => "service|" + s.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in _known.Keys.Where(k => !running.Contains(k) && _known[k].IsIdle).ToArray())
        {
            _known.Remove(key);
        }
    }

    private async Task LoadServicesAsync()
    {
        var (services, error) = await _deck.Source.AskAsync<IReadOnlyList<ServiceInfo>>(AgentProtocol.Services);
        _serviceList = services ?? _serviceList;
        _serviceError = error;
        ShowList();
    }

    private static ListRow RowOf(object sender) => (ListRow)((FrameworkElement)sender).DataContext;

    private void OnSearch(object sender, TextChangedEventArgs e) => ShowList();

    private void OnOpen(object sender, RoutedEventArgs e) => RowOf(sender).IsOpen ^= true;

    private void OnStop(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender);
        if (_deck.Settings.ConfirmStop)
        {
            row.IsAsking = true;
            return;
        }

        _ = StopAsync(row, force: false);
    }

    private void OnStopSure(object sender, RoutedEventArgs e) => _ = StopAsync(RowOf(sender), force: false);

    private void OnStopCancel(object sender, RoutedEventArgs e) => RowOf(sender).IsAsking = false;

    private void OnForce(object sender, RoutedEventArgs e) => _ = StopAsync(RowOf(sender), force: true);

    private void OnDismiss(object sender, RoutedEventArgs e) => RowOf(sender).Answer = null;

    private async Task StopAsync(ListRow row, bool force)
    {
        row.IsAsking = false;
        row.Answer = null;
        row.IsIdle = false;
        try
        {
            row.Answer = row.IsService ? await _deck.Source.StopServiceAsync(row.Target) : await _deck.Source.StopAppAsync(row.Target, force);

            // Its row leaves the list with the app, so the window says it too.
            if (row.Answer.Stopped)
            {
                _deck.Notify(row.Answer.Message, warn: false);
            }
        }
        finally
        {
            row.IsIdle = true;
        }

        await Task.WhenAll(_deck.LoadAppsAsync(), _showServices ? _services.NowAsync() : Task.CompletedTask, _deck.RefreshAsync());
    }
}

/// <summary>One app or service in the list, with what is open or going on in its row.</summary>
public sealed class ListRow(string id) : INotifyPropertyChanged
{
    private bool _isOpen;
    private bool _isAsking;
    private bool _isIdle = true;
    private StopAnswer? _answer;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsService { get; } = id.StartsWith("service|", StringComparison.Ordinal);

    /// <summary>What the stop command is told.</summary>
    public string Target { get; } = id[(id.IndexOf('|') + 1)..];

    public string Name { get; private set; } = "";

    public string Middle { get; private set; } = "";

    public string Last { get; private set; } = "";

    public string Memory { get; private set; } = "";

    public double Share { get; private set; }

    public string? Path { get; private set; }

    public string PathText => Path ?? "Path not readable";

    public string Details { get; private set; } = "";

    public bool IsProtected { get; private set; }

    public string StopName => $"Stop {Name}";

    public string StopGlyph => IsIdle ? "\uE73B" : "\uE895";

    public bool CanStop => !IsProtected && !IsAsking;

    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    public bool IsAsking
    {
        get => _isAsking;
        set => Set(ref _isAsking, value);
    }

    public bool IsIdle
    {
        get => _isIdle;
        set => Set(ref _isIdle, value);
    }

    internal StopAnswer? Answer
    {
        get => _answer;
        set => Set(ref _answer, value);
    }

    public bool HasNote => Answer is not null;

    public string Note => Answer is { } a ? string.Join(Environment.NewLine, a.Failures.Where(f => f != a.Message).Prepend(a.Message)) : "";

    public bool Stopped => Answer is { Stopped: true };

    public bool CanForce => Answer is { NeedsForce: true } && !IsService;

    public string DismissText => Answer is { NeedsForce: true } ? "Leave it running" : "Dismiss";

    internal ListRow Show(AppInfo app, long largest)
    {
        var details = $"Working set {PanelText.Bytes(app.WorkingSetBytes)}{(app.Services.Count > 0 ? $"\nServices: {string.Join(", ", app.Services)}" : "")}";
        var next = (app.Name, app.Publisher ?? "Unknown publisher", $"{app.ProcessCount}", PanelText.Bytes(app.PrivateBytes), Math.Max(2, app.PrivateBytes * 100d / largest), app.ExePath, details, app.IsProtected);
        if (next != (Name, Middle, Last, Memory, Share, Path, Details, IsProtected))
        {
            (Name, Middle, Last, Memory, Share, Path, Details, IsProtected) = next;
            Changed();
        }

        return this;
    }

    internal ListRow Show(ServiceInfo service)
    {
        var next = (service.DisplayName, service.Name, service.StartMode, service.IsProtected);
        if (next != (Name, Middle, Last, IsProtected))
        {
            (Name, Middle, Last, IsProtected) = next;
            Changed();
        }

        return this;
    }

    private void Set<T>(ref T field, T value)
    {
        field = value;
        Changed();
    }

    // An empty name means every property: a row has few, and only rows in sight listen.
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
