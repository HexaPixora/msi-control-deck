using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Updates;

namespace ControlDeck.App.Native;

/// <summary>
/// The app's window, drawn by Windows itself. It asks the background service
/// for what it shows and sends it the user's changes. Nothing is asked or drawn while it is hidden,
/// minimised or covered, and a page is built the first time it is opened.
/// See docs/NATIVE-WINDOW.md.
/// </summary>
public partial class NativeWindow : Window
{
    private readonly WindowPlace _place = WindowPlace.Load();
    private readonly DispatcherTimer _messageTimer = new();
    private readonly Segmented _profiles = new();
    private readonly Dictionary<string, IDeckPage> _pages = [];
    private readonly Poll _statusPoll;
    private readonly Poll _appsPoll;
    private readonly Poll _servicesPoll;
    private readonly Sight _sight;
    private StatusReport? _status;
    private string? _problem;
    private string _page = "home";
    private IReadOnlyDictionary<string, Rgb> _colours;
    private int? _powerSeen;
    private int? _gameSeen;
    private bool _busy;
    private bool _quitting;

    /// <param name="note">A badge beside the page title, for a window that is not the real one.</param>
    internal NativeWindow(DeckSource source, string? note = null)
    {
        Source = source;
        Calibration = new CalibrationService(source);
        Settings = source.Settings();
        Lag = new LagDetective(source, () =>
        {
            GameMode?.GamesChanged();
            GameOverlay?.GamesChanged();
        });
        Updates = new Updates(source);
        InitializeComponent();
        _colours = Palette.Now(Settings);
        Palette.Apply(this, _colours);
        _messageTimer.Tick += (_, _) => HideMessage();
        _statusPoll = new Poll(Settings.StatusEvery, LoadStatusAsync);
        _appsPoll = new Poll(Settings.AppsEvery, LoadAppsAsync);
        _servicesPoll = new Poll(TimeSpan.FromSeconds(3), ReadServices);
        Lag.Changed += ShowLag;
        Lag.Ticked += ShowLag;
        Lag.Said += Notify;
        TaskbarItemInfo = new TaskbarItemInfo();
        Updates.Changed += ShowUpdate;
        ShowUpdate();
        ProfileHost.Content = _profiles;
        _profiles.Chosen += ApplyProfile;
        OfferProfiles();
        NoteText.Text = note ?? "";
        NoteBadge.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;

        Root.SizeChanged += (_, e) =>
        {
            foreach (var page in _pages.Values)
            {
                page.Fit(e.NewSize);
            }
        };

        _place.ApplyTo(this);
        SourceInitialized += (_, _) => TitleBar.Paint(this, Settings.Theme);
        _sight = new Sight(this);
        _sight.Changed += UpdateLive;
        IsVisibleChanged += (_, _) => UpdateLive();
        StateChanged += (_, _) => UpdateLive();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsPreferenceChanged;
        Closing += (_, e) =>
        {
            if (_quitting || ClosesApp)
            {
                return;
            }

            // Closing the window only hides it; Exit in the tray menu quits.
            e.Cancel = true;
            HidePanel();
        };
        Closed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsPreferenceChanged;
        NavHome.IsChecked = true;
    }

    /// <summary>The first time the window is closed to the tray, so the user can be told the app is still there.</summary>
    public event Action? HiddenToTray;

    /// <summary>A window opened only to look at has no tray icon: closing it ends the app.</summary>
    internal bool ClosesApp { get; init; }

    internal GameModeService? GameMode { get; init; }

    internal FnKeyService? FnKeys { get; init; }

    internal ShortcutService? Shortcuts { get; init; }

    internal GameOverlayService? GameOverlay { get; init; }

    /// <summary>Set once the window exists: the notifications open it.</summary>
    internal Notices? Notices { get; set; }

    internal PowerSourceService? PowerSource { get; init; }

    internal ScreenColourService? ScreenColour { get; init; }

    internal DeckSource Source { get; }

    internal CalibrationService Calibration { get; }

    internal LagDetective Lag { get; }

    internal Updates Updates { get; }

    /// <summary>The running apps, largest first; null until they were read.</summary>
    internal IReadOnlyList<AppInfo>? Apps { get; private set; }

    internal string? AppsError { get; private set; }

    internal IReadOnlyList<Choice> ProfileChoices => [.. Settings.Profiles.Select(p => new Choice(p.Id, p.Name, PanelChoices.Describe(p)))];

    internal PanelSettings Settings { get; private set; }

    private bool IsOpen => IsVisible && WindowState != WindowState.Minimized;

    private bool IsLive => IsOpen && !_sight.IsHidden;

    public void ShowPanel()
    {
        ReadSettings();
        Show();
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this);
        }

        Activate();
        Updates.Start(opened: true);
        if (Updates.TakeUnseen() is { Count: > 0 } unseen)
        {
            ShowWhatsNew(unseen);
        }
    }

    /// <summary>Nothing can be left blank here; the menu entry reads everything again.</summary>
    public void ReloadPanel()
    {
        ShowPanel();
        _ = RefreshAsync();
    }

    public void PrepareToQuit()
    {
        _quitting = true;
        if (IsVisible)
        {
            _place.TakeFrom(this);
            _place.Save();
        }
    }

    public bool ShowWarning(string message)
    {
        Notify(message, warn: true);
        return true;
    }

    internal void Open(string page)
    {
        var item = page switch
        {
            "performance" => NavPerformance,
            "battery" => NavBattery,
            "games" => NavGames,
            "apps" => NavApps,
            "settings" => NavSettings,
            _ => NavHome,
        };
        item.IsChecked = true;
    }

    internal void OpenSettings(string group)
    {
        Open("settings");
        ((SettingsPage)_pages["settings"]).Open(group);
    }

    internal void OpenLag()
    {
        Open("performance");
        ((PerformancePage)_pages["performance"]).OpenLag();
    }

    /// <summary>What an update changed, over the page until the user closes it.</summary>
    internal void ShowWhatsNew(IReadOnlyList<VersionNotes> versions)
    {
        var card = new WhatsNewCard(versions);
        card.Closed += all =>
        {
            Overlay.Content = null;
            Overlay.ShowIf(false);
            if (all)
            {
                OpenSettings("updates");
            }
        };
        Overlay.Content = card;
        Overlay.ShowIf(true);
    }

    internal Task RefreshAsync() => _statusPoll.NowAsync();

    /// <summary>Changes the saved settings and shows them everywhere at once.</summary>
    internal bool ChangeSettings(Func<JsonElement, string> edit)
    {
        var saved = Source.Change(edit);
        if (saved)
        {
            FnKeys?.SettingsChanged();
            Shortcuts?.SettingsChanged();
            GameOverlay?.SettingsChanged();
        }
        else
        {
            Notify("The settings could not be saved.", warn: true);
        }

        ReadSettings();
        return saved;
    }

    internal async Task LoadAppsAsync()
    {
        var (apps, error) = await Source.AskAsync<IReadOnlyList<AppInfo>>(AgentProtocol.Apps);
        Apps = apps ?? Apps;
        AppsError = error;
        AppsCount.Text = Apps is { } list ? $"{list.Count}" : "";
        if (_page == "apps" && _pages.TryGetValue(_page, out var page))
        {
            ((AppsPage)page).ShowList();
        }
    }

    /// <summary>Runs one change at a time, says what happened, and reads the numbers again. True when every step took.</summary>
    internal async Task<bool> ChangeAsync(IReadOnlyList<AgentStep> steps, string done)
    {
        if (_busy)
        {
            return false;
        }

        SetBusy(true);
        try
        {
            var problem = await Source.RunAsync(steps);
            Notify(problem ?? done, warn: problem is not null);
            return problem is null;
        }
        finally
        {
            // Read before the buttons come back, so the next change starts from what is set now.
            await LoadStatusAsync();
            SetBusy(false);
        }
    }

    internal void Notify(string text, bool warn)
    {
        MessageText.Text = text;
        MessageIcon.Text = warn ? "\uE7BA" : "\uE73E";
        MessageIcon.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Warn" : "Ok");
        Message.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(MessageText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        _messageTimer.Stop();
        _messageTimer.Interval = TimeSpan.FromSeconds(warn ? 7 : 2.8);
        _messageTimer.Start();
    }

    private void HideMessage()
    {
        _messageTimer.Stop();
        Message.Visibility = Visibility.Collapsed;
    }

    private void HidePanel()
    {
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

    private void UpdateLive()
    {
        _sight.Run(IsOpen);
        var live = IsLive;
        _statusPoll.Run(live);
        _servicesPoll.Run(live);
        Lag.Run(live);

        // Away from the Apps page only its count in the sidebar needs the list.
        _appsPoll.Every = _page == "apps" ? Settings.AppsEvery : TimeSpan.FromSeconds(60);
        _appsPoll.Run(live);
        foreach (var (name, page) in _pages)
        {
            page.SetLive(live && name == _page);
        }
    }

    /// <summary>What Game Mode and the power source switch did, from inside this app. Each change is said once.</summary>
    private Task ReadServices()
    {
        var power = PowerSource?.Status;
        if (_powerSeen is not null && power?.Seq > _powerSeen && power.Message is { } said)
        {
            Notify(said, power.Warn);
        }

        var game = GameMode?.Status;
        if (_gameSeen is not null && game?.Seq > _gameSeen && game.Message is { } message)
        {
            Notify(message, game.Warn);
        }

        (_powerSeen, _gameSeen) = (power?.Seq, game?.Seq);
        GameBadge.ShowIf(game is { Active: true });
        GameText.Text = $"Game Mode on: {game?.Game}";
        GameBadge.ToolTip = string.Join(Environment.NewLine, (game?.Notes ?? []).Prepend($"Game Mode is on for {game?.Game}. Open its settings."));
        return Task.CompletedTask;
    }

    private void ShowLag()
    {
        var status = Lag.Status;
        GamesCount.Text = Lag.Games.Count > 0 ? $"{Lag.Games.Count}" : "";
        RecordingBadge.ShowIf(status is { Recording: true });
        if (status is { Recording: true })
        {
            RecordingText.Text = $"Recording {LagText.Clock(Lag.Elapsed)} · {(status is { Mode: "auto", Game: { } game } ? Lag.TitleOf(game) : "until you stop it")}";
        }
    }

    /// <summary>The word in the sidebar, and how far the download is on the taskbar button.</summary>
    private void ShowUpdate()
    {
        UpdateNote.ShowIf(Updates.Available);
        TaskbarItemInfo.ProgressValue = Updates.Progress ?? 0;
        TaskbarItemInfo.ProgressState = !Updates.IsInstalling ? TaskbarItemProgressState.None
            : Updates.Progress is null ? TaskbarItemProgressState.Indeterminate
            : TaskbarItemProgressState.Normal;
    }

    internal void ReadSettings()
    {
        Settings = Source.Settings();
        _statusPoll.Every = Settings.StatusEvery;
        PaintTheme();
        OfferProfiles();
        ShowPage();
        UpdateLive();
    }

    private void PaintTheme()
    {
        var colours = Palette.Now(Settings);
        if (!colours.All(c => _colours[c.Key] == c.Value))
        {
            _colours = colours;
            Palette.Apply(this, colours);
            TitleBar.Paint(this, Settings.Theme);
        }
    }

    private void OfferProfiles() => _profiles.Offer("Profile", ProfileChoices, "ProfileSegment", equal: false);

    private void ApplyProfile(string id)
    {
        if (_status is { } status && Settings.Profiles.FirstOrDefault(p => p.Id == id) is { } profile)
        {
            _ = ChangeAsync(PanelChoices.SetProfile(profile, status, Settings.PairWindowsPowerMode), $"{profile.Name} profile applied");
        }
    }

    private async Task LoadStatusAsync()
    {
        var (status, problem) = await Source.AskAsync<StatusReport>(AgentProtocol.Status);
        _status = status ?? _status;
        _problem = problem;
        ServiceText.Text = problem is null ? "Running" : "Not answering";
        ServiceDot.SetResourceReference(Shape.FillProperty, problem is null ? "Ok" : "Bad");
        ShowPage();
    }

    private IDeckPage PageNow()
    {
        if (!_pages.TryGetValue(_page, out var page))
        {
            _pages[_page] = page = _page switch
            {
                "performance" => new PerformancePage(this),
                "battery" => new BatteryPage(this),
                "games" => new GamesPage(this),
                "apps" => new AppsPage(this),
                "settings" => new SettingsPage(this),
                _ => new HomePage(this),
            };
            page.SetBusy(_busy);
            page.Fit(Root.RenderSize);
        }

        return page;
    }

    private void ShowPage()
    {
        var page = PageNow();
        var ready = _status is not null || !page.NeedsStatus;
        PageHost.Content = ready ? page : null;
        Waiting.ShowIf(!ready);
        WaitingText.Text = _problem is null ? "Reading…" : $"Cannot reach the background service: {_problem}";
        Scroller.VerticalScrollBarVisibility = page.FillsWindow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ProfileBlock.Visibility = _status?.Firmware.State is null ? Visibility.Hidden : Visibility.Visible;
        _profiles.Value = _status is { } status ? Settings.Profiles.FirstOrDefault(p => PanelChoices.IsActive(p, status))?.Id : null;
        page.Show(_status);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _profiles.IsEnabled = !busy;
        foreach (var page in _pages.Values)
        {
            page.SetBusy(busy);
        }
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        var item = (RadioButton)sender;
        _page = item.Name["Nav".Length..].ToLowerInvariant();
        PageTitle.Text = item == NavBattery ? "Battery and graphics" : item.Name["Nav".Length..];
        Scroller.ScrollToTop();
        ShowPage();
        UpdateLive();
        if (_page == "apps" && IsLive)
        {
            _ = _appsPoll.NowAsync();
        }
    }

    private void OnEditProfiles(object sender, RoutedEventArgs e) => OpenSettings("profiles");

    private void OnOpenGames(object sender, RoutedEventArgs e) => Open("games");

    private void OnOpenLag(object sender, RoutedEventArgs e) => OpenLag();

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        await Task.WhenAll(RefreshAsync(), _appsPoll.NowAsync(), Task.Delay(400));
        RefreshButton.IsEnabled = true;
    }

    private void OnDismiss(object sender, RoutedEventArgs e) => HideMessage();

    private void OnWindowsPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        // Dark or light, the accent colour, and a contrast theme switched on, off or changed.
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color
            or Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
        {
            Dispatcher.BeginInvoke(PaintTheme);
        }
    }
}
