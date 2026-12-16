using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using ControlDeck.Core.Device;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.App.Native;

/// <summary>Home: the readings with their graph, the everyday controls, and memory, battery and storage.</summary>
public partial class HomePage : UserControl, IDeckPage
{
    /// <summary>The processor's highest turbo speed, which fills the ring.</summary>
    private const double TopSpeedMhz = 4700;

    private readonly NativeWindow _deck;
    private readonly Poll _history;
    private readonly Poll _drives;
    private readonly Counter _cpu;
    private readonly Counter _gpu;
    private readonly Counter _fan;
    private readonly Counter _speed;
    private StatusReport? _status;
    private bool _cpuMore;
    private bool _wide;

    internal HomePage(NativeWindow deck)
    {
        _deck = deck;
        InitializeComponent();
        (_cpu, _gpu, _fan, _speed) = (new Counter(CpuValue), new Counter(GpuValue), new Counter(FanValue), new Counter(SpeedValue));
        _history = new Poll(TimeSpan.FromSeconds(2), LoadHistoryAsync);
        _drives = new Poll(TimeSpan.FromSeconds(60), LoadDrivesAsync);

        Mode.Offer("Performance mode", PanelChoices.Modes);
        Cooling.Offer("Cooling", PanelChoices.Coolings);
        Cpu.Offer("CPU speed", PanelChoices.CpuMain);
        CpuBelow.Offer("CPU speed below base", PanelChoices.CpuBelowBase);
        Charge.Offer("Charge limit", PanelChoices.Charges);
        Mode.Chosen += mode => Change(s => PanelChoices.SetMode(mode, s, _deck.Settings.PairWindowsPowerMode), $"Mode set to {PanelChoices.Label(PanelChoices.Modes, mode)}");
        Cooling.Chosen += cooling => Change(s => PanelChoices.SetCooling(cooling, s), $"Cooling set to {PanelChoices.Label(PanelChoices.Coolings, cooling)}");
        Cpu.Chosen += SetCpu;
        CpuBelow.Chosen += SetCpu;
        Charge.Chosen += charge => Change(s => PanelChoices.SetCharge(charge, s), $"Charge limit set to {charge}%");

        MemoryCard.ShowAction("Free RAM", "Trim process memory and clear the standby list. Nothing is closed.", FreeMemory);
        BatteryCard.ShowMore("Open Battery", () => _deck.Open("battery"));
        StorageCard.ShowMore("Open the drives", () => _deck.OpenSettings("about"));
        StorageCard.Show(HomeFigures.Storage(null, answered: false));
    }

    public bool NeedsStatus => true;

    /// <summary>Asks for readings only while the page is on screen.</summary>
    public void SetLive(bool live)
    {
        _history.Run(live);
        _drives.Run(live);
        if (live)
        {
            _ = LoadGraphicsAsync();
        }
    }

    /// <summary>Gives the graph a share of the window's height, and the controls more room in a wide window.</summary>
    public void Fit(Size window)
    {
        _wide = window.Width >= 1280;
        Chart.Height = Math.Clamp(window.Height * 0.42, 300, 520) + 48;
        if (ControlsColumn.Width.Value > 0)
        {
            ControlsColumn.Width = new GridLength(_wide ? 372 : 340);
        }
    }

    public void Show(StatusReport? report)
    {
        if (report is not { } status)
        {
            return;
        }

        _status = status;
        var settings = _deck.Settings;
        var state = status.Firmware.State;

        Unverified.Visibility = state is { IsVerifiedController: false } ? Visibility.Visible : Visibility.Collapsed;
        UnverifiedText.Text = $"Unverified firmware {state?.ControllerVersion}: changes are refused";
        Missing.Visibility = state is null ? Visibility.Visible : Visibility.Collapsed;
        MissingText.Text = status.Elevated ? status.Firmware.Error ?? "" : "The agent is running without Administrator rights, so it cannot read the firmware.";
        Controls.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        ControlsColumn.Width = new GridLength(state is null ? 0 : _wide ? 372 : 340);

        _cpu.Show(state?.CpuTemperatureC, 0);
        _gpu.Show(state?.GpuTemperatureC, 0);
        _fan.Show(state?.FanRpm, 0);
        _speed.Show(status.Cpu?.SpeedMhz / 1000d, 1);
        Temperature(CpuValue, state?.CpuTemperatureC);
        Temperature(GpuValue, state?.GpuTemperatureC);
        CpuRing.Show((state?.CpuTemperatureC ?? 0) / 100d);
        GpuRing.Show((state?.GpuTemperatureC ?? 0) / 100d);
        FanWheel.Show(state?.FanRpm);
        SpeedRing.Show((status.Cpu?.SpeedMhz ?? 0) / TopSpeedMhz);
        FanLabel.Text = state?.CoolerBoost == true ? "Fan, boosting" : "Fan";

        Mode.Value = PanelChoices.CurrentMode(status);
        ModeNote.Text = settings.PairWindowsPowerMode ? "Windows power mode too" : "Firmware only";
        Cooling.Value = PanelChoices.CurrentCooling(status);
        var (note, tone) = HomeFigures.CoolingNote(status);
        CoolingNote.Text = note;
        CoolingNote.SetResourceReference(TextBlock.ForegroundProperty, tone == Tone.Ok ? "Ok" : "MutedText");
        CpuBlock.Visibility = status.Cpu is null ? Visibility.Collapsed : Visibility.Visible;
        Charge.Value = PanelChoices.CurrentCharge(status);
        ChargeNote.Text = state is { ChargeLimitPercent: null } ? "Off in the firmware" : "";
        ShowCpu();

        PowerText.Text = HomeFigures.PowerSource(status, settings.PowerSource, _deck.GameMode?.Status.Active ?? false);

        MemoryCard.Visibility = settings.ShowMemory ? Visibility.Visible : Visibility.Collapsed;
        MemoryCard.Show(HomeFigures.Memory(status.Memory));
        BatteryCard.Show(HomeFigures.Battery(status.Battery));
    }

    public void SetBusy(bool busy)
    {
        foreach (var control in new UIElement[] { Mode, Cooling, Cpu, CpuBelow, Charge })
        {
            control.IsEnabled = !busy;
        }
    }

    private static void Temperature(Run run, int? celsius) =>
        run.SetResourceReference(TextElement.ForegroundProperty, (celsius is { } c ? HomeFigures.Temperature(c) : Tone.Normal).Key("Foreground"));

    private void ShowCpu()
    {
        if (_status is not { } status)
        {
            return;
        }

        // One value over both rows: a choice below base keeps its row open, so the chosen button stays in sight.
        var cpu = PanelChoices.CurrentCpu(status);
        var below = PanelChoices.CpuBelowBase.Any(c => c.Value == cpu);
        Cpu.Value = below ? null : cpu;
        CpuBelow.Value = below ? cpu : null;
        CpuBelowRow.Visibility = below || _cpuMore ? Visibility.Visible : Visibility.Collapsed;
        CpuMore.Content = below || _cpuMore ? "Less" : "More";
        CpuMore.IsEnabled = !below;
        CpuHint.Text = PanelChoices.CpuHint(cpu, status.Cpu?.BaseMhz);
    }

    private void Change(Func<StatusReport, IReadOnlyList<AgentStep>> steps, string done)
    {
        if (_status is { } status)
        {
            _ = _deck.ChangeAsync(steps(status), done);
        }
    }

    private void SetCpu(string cpu) => Change(s => PanelChoices.SetCpu(cpu, s), PanelChoices.CpuMessage(cpu));

    private async void FreeMemory()
    {
        MemoryCard.ActionEnabled = false;
        var (result, error) = await _deck.Source.AskAsync<FreeMemoryResult>(AgentProtocol.FreeMemory, seconds: 30);
        _deck.Notify(result?.Message ?? error ?? "", warn: result is not { Freed: true });
        MemoryCard.ActionEnabled = true;
        await _deck.RefreshAsync();
    }

    private async Task LoadHistoryAsync()
    {
        // "no-gpu": the graphics card is not woken for a page that does not show its power.
        var (report, error) = await _deck.Source.AskAsync<HistoryReport>(AgentProtocol.History, "no-gpu");
        Chart.Show(report, error);
    }

    private async Task LoadDrivesAsync()
    {
        var (report, _) = await _deck.Source.AskAsync<DeviceInfoReport>(AgentProtocol.DeviceInfo, seconds: 40);
        StorageCard.Show(HomeFigures.Storage(report, answered: true));
        StorageCard.ShowBadge(HomeFigures.DriveBadge(report));
    }

    private async Task LoadGraphicsAsync()
    {
        var (mode, _) = await _deck.Source.AskAsync<GraphicsMode>(AgentProtocol.GpuSwitch);
        GraphicsText.Text = mode?.Text ?? "Not available";
        GraphicsText.SetResourceReference(TextBlock.ForegroundProperty, mode?.Pending == true ? "Warn" : "MutedText");
    }

    private void OnTile(object sender, RoutedEventArgs e)
    {
        // The first tile is checked while the page is still being built.
        if (Chart is not null)
        {
            Chart.Graph = sender == FanTile ? HistoryGraph.Fan : sender == SpeedTile ? HistoryGraph.Speed : HistoryGraph.Temperature;
        }
    }

    private void OnCpuMore(object sender, RoutedEventArgs e)
    {
        _cpuMore = !_cpuMore;
        ShowCpu();
    }

    private void OnOpenBattery(object sender, RoutedEventArgs e) => _deck.Open("battery");
}
