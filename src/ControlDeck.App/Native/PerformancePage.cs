using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.App.Native;

/// <summary>Mode, cooling, CPU speed and the fan curve; below them the graphs, the lag detective and the cooling check.</summary>
internal sealed class PerformancePage : UserControl, IDeckPage
{
    private static readonly (string Key, string Label, HistoryGraph Graph)[] Graphs =
    [
        ("temp", "Temp", HistoryGraph.Temperature),
        ("speed", "Speed", HistoryGraph.Speed),
        ("fan", "Fan", HistoryGraph.Fan),
        ("gpu", "GPU W", HistoryGraph.GraphicsPower),
        ("load", "Load", HistoryGraph.Load),
    ];

    private readonly NativeWindow _deck;
    private readonly Poll _history;
    private readonly StackPanel _notice = Ui.Stack();
    private readonly Grid _controls;
    private readonly Section _mode = new("\uEC4A", "Mode");
    private readonly Section _cooling = new("\uE9CA", "Cooling");
    private readonly Section _cpu = new("\uE950", "CPU speed");
    private readonly Section _graphs = new("\uE9D2", "History");
    private readonly Segmented _modes = new();
    private readonly Segmented _coolings = new();
    private readonly CpuChoice _speeds = new("CPU speed");
    private readonly TextBlock _cpuProblem = Ui.Note(colour: "Warn").Placed(top: 8);
    private readonly Thresholds _thresholds;
    private readonly FanCurveCard _fan;
    private readonly CheckBox _alert;
    private readonly Segmented _alertLimit = new Segmented().Placed(top: 8);
    private readonly Segmented _graphChoice = new();
    private readonly HistoryChart _chart = new();
    private readonly LagCard _lag;
    private HistoryGraph _graph = HistoryGraph.Temperature;
    private StatusReport? _status;

    public PerformancePage(NativeWindow deck)
    {
        _deck = deck;
        _history = new Poll(TimeSpan.FromSeconds(2), LoadHistoryAsync);
        _fan = new FanCurveCard(deck);
        _lag = new LagCard(deck);

        _modes.Offer("Performance mode", PanelChoices.Modes);
        _modes.Chosen += mode => Change(s => PanelChoices.SetMode(mode, s, deck.Settings.PairWindowsPowerMode), $"Mode set to {PanelChoices.Label(PanelChoices.Modes, mode)}");
        _mode.Body.Children.Add(_modes);

        _coolings.Offer("Cooling", PanelChoices.Coolings);
        _coolings.Chosen += cooling => Change(s => PanelChoices.SetCooling(cooling, s), $"Cooling set to {PanelChoices.Label(PanelChoices.Coolings, cooling)}");
        _thresholds = new Thresholds(deck);
        _cooling.Body.Children.Add(_coolings);
        _cooling.Body.Children.Add(_thresholds.Placed(-16, 14, -16, -14));

        _speeds.Chosen += cpu => Change(s => PanelChoices.SetCpu(cpu, s), PanelChoices.CpuMessage(cpu));
        _cpu.Body.Children.Add(_speeds);
        _cpu.Body.Children.Add(_cpuProblem);

        _alert = Ui.Switch("Warn when the CPU runs hot", on => deck.ChangeSettings(s => SettingsEdit.Set(s, on, "tempAlert", "enabled")));
        _alertLimit.Offer("CPU limit", PanelSettings.TempAlertLimits);
        _alertLimit.Chosen += limit => deck.ChangeSettings(s => SettingsEdit.Set(s, int.Parse(limit, System.Globalization.CultureInfo.InvariantCulture), "tempAlert", "limitC"));
        var warn = new Row(
            "Warn when the CPU runs hot",
            "After a minute above the limit. At most once every 10 minutes. While you use another window it is a Windows notification with a button for full fan speed.",
            _alert)
        { BorderThickness = default, Padding = new Thickness(0) };
        var alertCard = new Border { Child = Ui.Stack(warn, _alertLimit), Padding = new Thickness(16, 10, 16, 12) }.Styled("CardBox");

        var left = Ui.Stack(_mode, _cooling.Placed(top: 12), _cpu.Placed(top: 12), alertCard.Placed(top: 12));
        _controls = Ui.Columns(left, _fan, new GridLength(340)).Placed(bottom: 12);

        _graphChoice.Offer("Graph", [.. Graphs.Select(g => new Choice(g.Key, g.Label, ""))]);
        _graphChoice.Value = "temp";
        _graphChoice.Chosen += ShowGraph;
        _chart.Height = 300;
        _graphs.Say("Last 10 min");
        _graphs.Body.Children.Add(_graphChoice);
        _graphs.Body.Children.Add(_chart.Placed(top: 12));

        var diagnostics = Ui.Columns(_graphs, Ui.Stack(_lag, new CoolingCard(deck).Placed(top: 12)));
        _graphs.VerticalAlignment = VerticalAlignment.Top;
        Content = Ui.Stack(_notice, _controls, diagnostics);
    }

    public bool NeedsStatus => true;

    public void SetLive(bool live) => _history.Run(live);

    public void SetBusy(bool busy)
    {
        _modes.IsEnabled = _coolings.IsEnabled = _speeds.IsEnabled = _thresholds.IsEnabled = !busy;
        _fan.SetBusy(busy);
    }

    public void Fit(Size window) => _controls.ColumnDefinitions[0].Width = new GridLength(window.Width >= 1280 ? 400 : 340);

    /// <summary>Opens the lag detective and brings it into sight, for the recording badge.</summary>
    public void OpenLag()
    {
        _lag.Open();
        Dispatcher.BeginInvoke(() => _lag.BringIntoView(), System.Windows.Threading.DispatcherPriority.Background);
    }

    public void Show(StatusReport? report)
    {
        if (report is not { } status)
        {
            return;
        }

        _status = status;
        _notice.Children.Clear();
        _notice.Children.Add(Ui.FirmwareNotice(status));

        // The lag detective reads Windows and the graphics card, so it stays usable without the firmware.
        _controls.ShowIf(status.Firmware.State is not null);
        _alert.IsChecked = _deck.Settings.TempAlertOn;
        _alertLimit.ShowIf(_deck.Settings.TempAlertOn);
        _alertLimit.Value = _deck.Settings.TempAlertLimitC.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (status.Firmware.State is not { } state)
        {
            return;
        }

        _mode.Say(_deck.Settings.PairWindowsPowerMode ? "Windows power mode too" : "Firmware only");
        _modes.Value = PanelChoices.CurrentMode(status);

        var cooling = PanelChoices.CurrentCooling(status);
        var rule = status.AutoBoost;
        _coolings.Value = cooling;
        var (note, tone) = state.CoolerBoost ? ($"Cooler Boost on{(rule?.Active == true ? " · auto" : "")}", Tone.Ok)
            : cooling == "auto" && rule is not null ? ($"Boost at {rule.Settings.OnAtC} °C", Tone.Normal)
            : (state.FanMode == FanMode.Advanced ? "Fan follows a curve" : "Fans follow the firmware", Tone.Normal);
        _cooling.Say(note, tone);
        _thresholds.ShowIf(cooling == "auto" && rule is not null);
        if (rule is not null)
        {
            _thresholds.Show(rule);
        }

        _cpu.ShowIf(status.Cpu is not null);
        if (status.Cpu is { } cpu)
        {
            ShowCpuNote(cpu);
            _speeds.Show(PanelChoices.CurrentCpu(status), cpu.BaseMhz);
            _cpuProblem.Say(cpu.Error);
        }

        _fan.Show(state);
    }

    /// <summary>Speed now against the base clock, or what is holding the CPU back.</summary>
    private void ShowCpuNote(CpuStatus cpu)
    {
        if (cpu.Error is not null)
        {
            _cpu.Say("");
        }
        else if (cpu.MaxStateAcPercent != cpu.MaxStateDcPercent)
        {
            _cpu.Say($"Plugged in {cpu.MaxStateAcPercent}%, battery {cpu.MaxStateDcPercent}%");
        }
        else if (cpu.LimitPercent is < 100)
        {
            _cpu.Say($"Held back to {PanelText.Number(cpu.LimitPercent, 0)}%", Tone.Warn);
            _cpu.AsideText.ToolTip = "Windows reports the CPU cannot run at full speed: heat, power or the cap is limiting it.";
        }
        else
        {
            var now = cpu.SpeedMhz is { } mhz ? $"{PanelText.Number(mhz / 1000d, 1)} GHz now" : "Speed unknown";
            _cpu.Say(cpu.BaseMhz is { } basis ? $"{now} · base {PanelText.Number(basis / 1000d, 1)}" : now);
            _cpu.AsideText.ToolTip = null;
        }
    }

    private void Change(Func<StatusReport, IReadOnlyList<AgentStep>> steps, string done)
    {
        if (_status is { } status)
        {
            _ = _deck.ChangeAsync(steps(status), done);
        }
    }

    private void ShowGraph(string key)
    {
        _graphChoice.Value = key;
        _graph = Graphs.First(g => g.Key == key).Graph;
        _chart.Graph = _graph;
        _ = _history.NowAsync();
    }

    private async Task LoadHistoryAsync()
    {
        var (report, error) = await _deck.Source.AskAsync<HistoryReport>(AgentProtocol.History, _graph.ReadsGraphicsCard ? null : "no-gpu");
        _chart.Show(report, error);
    }

    /// <summary>The two temperatures of the automatic Cooler Boost rule.</summary>
    private sealed class Thresholds : StackPanel
    {
        // The same limits the agent enforces; it has the final say.
        private const int OnMin = 70;
        private const int OnMax = 95;
        private const int OffMin = 50;
        private const int Gap = 5;

        private readonly NativeWindow _deck;
        private readonly Stepper _on = new("Fans to full at");
        private readonly Stepper _off = new("Back to normal below");
        private readonly TextBlock _note = Ui.Note();
        private readonly Border _noteBlock;
        private AutoBoostSettings _rule = new(false, 88, 75);
        private string? _problem;

        public Thresholds(NativeWindow deck)
        {
            _deck = deck;
            _on.Chosen += c => _ = SaveAsync(_rule with { OnAtC = c });
            _off.Chosen += c => _ = SaveAsync(_rule with { OffBelowC = c });
            _noteBlock = Ui.Block(_note, 8);
            Children.Add(new Row("Fans to full at", "After about 10 seconds at or above this.", _on));
            Children.Add(new Row("Back to normal below", "When the last minute averages under this.", _off));
            Children.Add(_noteBlock);
        }

        public void Show(AutoBoostStatus status)
        {
            _rule = status.Settings;
            _on.Show(_rule.OnAtC, Math.Max(OnMin, _rule.OffBelowC + Gap), OnMax);
            _off.Show(_rule.OffBelowC, OffMin, _rule.OnAtC - Gap);
            _note.Text = _problem
                ?? (status.Active ? "Cooler Boost is on because of this rule."
                : status.Paused ? "Paused: you switched Cooler Boost off. It resumes once the laptop is cool."
                : "");
            _note.Colour(_problem is null ? "MutedText" : "Warn");
            _noteBlock.ShowIf(_note.Text.Length > 0);
        }

        private async Task SaveAsync(AutoBoostSettings next)
        {
            var (answer, error) = await _deck.Source.AskAsync<ActionResult>(AgentProtocol.AutoBoostSet, JsonSerializer.Serialize(next, AgentProtocol.Json));
            _problem = answer is { Applied: true } ? null : answer?.Message ?? error;
            if (_problem is null)
            {
                _deck.Notify($"Saved: fans to full at {next.OnAtC} °C, back to normal below {next.OffBelowC} °C", warn: false);
            }

            await _deck.RefreshAsync();
        }
    }
}

/// <summary>Turbo down to the base clock, with the choices below base behind More, and what the choice means.</summary>
internal sealed class CpuChoice : StackPanel
{
    private readonly Segmented _main = new();
    private readonly Segmented _below = new();
    private readonly DockPanel _belowRow = new();
    private readonly Button _more;
    private readonly TextBlock _hint = Ui.Note();
    private string? _value;
    private int? _baseMhz;
    private bool _open;

    public CpuChoice(string name)
    {
        _main.Offer(name, PanelChoices.CpuMain);
        _below.Offer($"{name} below base", PanelChoices.CpuBelowBase);
        _main.Chosen += cpu => Chosen?.Invoke(cpu);
        _below.Chosen += cpu => Chosen?.Invoke(cpu);
        var label = Ui.Note("Below base").Placed(right: 8);
        label.VerticalAlignment = VerticalAlignment.Center;
        _belowRow.Children.Add(label.Docked(Dock.Left));
        _belowRow.Children.Add(_below);
        _more = Ui.Button("More", () => { _open = !_open; Redraw(); }, "PlainButton");
        _more.SetResourceReference(Control.ForegroundProperty, "Brand");
        _more.Height = 22;
        _more.Padding = new Thickness(6, 0, 6, 0);
        _more.VerticalAlignment = VerticalAlignment.Top;
        var foot = new DockPanel();
        foot.Children.Add(_more.Docked(Dock.Right).Placed(6, -2, -6));
        foot.Children.Add(_hint);
        Children.Add(_main);
        Children.Add(_belowRow.Placed(top: 6));
        Children.Add(foot.Placed(top: 6));
        Redraw();
    }

    public event Action<string>? Chosen;

    public void Show(string? cpu, int? baseMhz)
    {
        (_value, _baseMhz) = (cpu, baseMhz);
        Redraw();
    }

    private void Redraw()
    {
        // A choice below base keeps its row open, so the chosen button stays in sight.
        var below = PanelChoices.CpuBelowBase.Any(c => c.Value == _value);
        _main.Value = below ? null : _value;
        _below.Value = below ? _value : null;
        _belowRow.ShowIf(below || _open);
        _more.Content = below || _open ? "Less" : "More";
        _more.IsEnabled = !below;
        _hint.Text = PanelChoices.CpuHint(_value, _baseMhz);
    }
}
