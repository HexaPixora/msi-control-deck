using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// The custom fan curve. Dragging changes only the drawing; nothing is written
/// until Apply is clicked. The agent checks every speed again and has the final say.
/// </summary>
internal sealed class FanCurveCard : Border
{
    private const string About = "Your own fan speed for each CPU temperature. Drag a step up for a cooler, louder laptop; none can go below the factory speed. "
        + "Your curve stays after a restart, sleep or a mode change. Cooler Boost still runs the fan at full speed.";

    private readonly NativeWindow _deck;
    private readonly Section _section = new("", "Fan curve");
    private readonly TextBlock _failed = Ui.Note(colour: "Warn");
    private readonly TextBlock _problem = Ui.Note(colour: "Warn");
    private readonly TextBlock _now = Fact();
    private readonly TextBlock _speed = Fact();
    private readonly TextBlock _more = Fact();
    private readonly CurveChart _chart = new();
    private readonly DockPanel _all = new();
    private readonly Segmented _presets = new();
    private readonly Button _reset;
    private readonly Button _undo;
    private readonly Button _apply;
    private FanCurveStatus? _curve;
    private IReadOnlyList<int>? _draft;
    private IReadOnlyList<int>? _dragFrom;
    private (FanMode, PerformanceMode)? _readFor;
    private int? _cpu;
    private (string, Tone)? _chip;
    private bool _busy;
    private bool _writing;

    public FanCurveCard(NativeWindow deck)
    {
        _deck = deck;
        _reset = Ui.Button("Back to automatic", () => Send(_reset!, null), glyph: "");
        _undo = Ui.Button("Undo", () => Draft(null), "PlainButton");
        _apply = Ui.Button("Apply curve", () => Send(_apply!, Shown), "PrimaryButton", glyph: "").Placed(left: 6);
        ToolTipService.SetShowOnDisabled(_apply, true);
        _presets.Offer("Start from", [.. FanCurveDraft.Presets.Select(p => new Choice(p.Label, p.Label, string.Join(", ", p.Speeds) + "%"))]);
        _presets.Chosen += label => Draft(FanCurveDraft.Presets.First(p => p.Label == label).Speeds);

        var facts = new DockPanel { LastChildFill = false, ToolTip = About };
        facts.Children.Add(Ui.Stack(Ui.Note("CPU now"), _now).Docked(Dock.Left).Placed(right: 26));
        facts.Children.Add(Ui.Stack(Ui.Note("Fan on this curve"), _speed).Docked(Dock.Left).Placed(right: 26));
        facts.Children.Add(Ui.Stack(Ui.Note("Against factory"), _more).Docked(Dock.Left));
        var legend = Ui.Stack(
            Key("Your curve", new HeatLine()),
            Key("Factory, the lowest allowed", new Border { Height = 4, CornerRadius = new CornerRadius(2) }.In("MutedText", 0.6)).Placed(top: 4));
        legend.VerticalAlignment = VerticalAlignment.Center;
        facts.Children.Add(legend.Docked(Dock.Right));

        // In the smallest window the figures need the room.
        facts.SizeChanged += (_, e) => legend.ShowIf(e.NewSize.Width >= 470);

        var start = new DockPanel();
        var label = Ui.Note("Start from");
        label.VerticalAlignment = VerticalAlignment.Center;
        start.Children.Add(label.Docked(Dock.Left).Placed(right: 10));
        start.Children.Add(_presets);
        var buttons = new DockPanel { LastChildFill = false };
        buttons.Children.Add(_reset.Docked(Dock.Left));
        buttons.Children.Add(_apply.Docked(Dock.Right));
        buttons.Children.Add(_undo.Docked(Dock.Right));

        _all.Children.Add(Ui.Stack(facts, _problem.Placed(top: 8)).Docked(Dock.Top));
        _all.Children.Add(Ui.Stack(start, buttons.Placed(top: 12)).Docked(Dock.Bottom));
        _all.Children.Add(_chart.Placed(top: 6, bottom: 12));
        _section.Body.Children.Add(_failed);

        // The chart takes the height that is left beside the controls.
        var fill = (DockPanel)_section.Child;
        fill.Children.Remove(_section.Body);
        fill.Children.Add(_section.Body.Docked(Dock.Top).Placed(16, 0, 16));
        fill.Children.Add(_all.Placed(16, 0, 16, 15));
        Child = _section;

        _chart.Held += held => _dragFrom = held ? Shown : null;
        _chart.Moved += (step, speed) =>
        {
            // From where the drag began, so a neighbour it pushed comes back when the drag does.
            if (_curve is { } curve)
            {
                Draft(FanCurveDraft.Move(_dragFrom ?? Shown, step, speed, curve.Factory, curve.MaxSpeed));
            }
        };
        Redraw();
    }

    private IReadOnlyList<int> Shown => _curve is { } curve ? FanCurveDraft.Shown(curve, _draft) : [];

    public void Show(FirmwareState state)
    {
        _cpu = state.CpuTemperatureC;

        // Read again whenever the firmware's fan mode or performance mode moves.
        if (_readFor != (state.FanMode, state.PerformanceMode) && !_busy)
        {
            _readFor = (state.FanMode, state.PerformanceMode);
            _ = LoadAsync();
        }

        Redraw();
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        if (!busy)
        {
            _ = LoadAsync();
        }

        Redraw();
    }

    private static TextBlock Fact() => new() { FontSize = 19, FontWeight = FontWeights.SemiBold, Text = "—" };

    private static StackPanel Key(string text, FrameworkElement line)
    {
        line.Width = 16;
        line.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Line(line.Placed(right: 7), Ui.Note(text));
    }

    private void Draft(IReadOnlyList<int>? speeds)
    {
        _draft = speeds;
        Redraw();
    }

    private async Task LoadAsync()
    {
        var (curve, error) = await _deck.Source.AskAsync<FanCurveStatus>(AgentProtocol.FanCurve, seconds: 30);
        _curve = curve ?? _curve;
        _failed.Say(curve is null ? error : curve.Error);
        Redraw();
    }

    /// <summary>Sends the six speeds, or null for automatic. The agent writes and reads each back.</summary>
    private async void Send(Button button, IReadOnlyList<int>? speeds)
    {
        _writing = true;
        Redraw();
        await button.RunAsync("Writing and checking", async () =>
        {
            var applied = await _deck.ChangeAsync(
                [new AgentStep(AgentProtocol.FanCurveSet, speeds is null ? "off" : FanCurve.Format(speeds))],
                speeds is null ? "The fan is back on automatic" : "The fan follows your curve");
            if (applied)
            {
                _draft = null;
                Redraw();
            }

            return applied ? speeds is null ? "Automatic" : "Applied" : null;
        });
        _writing = false;
        Redraw();
    }

    private void Redraw()
    {
        _all.ShowIf(_curve is not null);
        if (_curve is not { } curve)
        {
            _section.Say(_failed.Text.Length > 0 ? "Not available" : "…");
            return;
        }

        var state = FanCurveDraft.State(curve);
        var problem = FanCurveDraft.Problem(curve);
        var applied = FanCurveDraft.Shown(curve, null);
        var changed = !FanCurveDraft.Same(Shown, applied);
        var chip = changed ? ("Changed, not applied yet", Tone.Warn)
            : (FanCurveDraft.Summary(state), problem is not null ? Tone.Warn : state == FanCurveState.On ? Tone.Ok : Tone.Normal);
        if (chip != _chip)
        {
            _chip = chip;
            _section.Aside = Ui.Badge(chip.Item1, chip.Item2);
        }

        _problem.Say(problem);
        _chart.IsEnabled = !_busy;
        _chart.Opacity = _busy ? 0.6 : 1;
        _chart.Show(curve, Shown, applied, _cpu);

        var step = FanCurveDraft.StepAt(curve.Temperatures, _cpu ?? 0);
        var more = Shown[step] - curve.Factory[step];
        _now.Text = _cpu is { } cpu ? $"{cpu} °C" : "—";
        _speed.Text = $"{Shown[step]}%";
        _more.Text = more > 0 ? $"+{more}%" : "The same";

        _presets.Value = FanCurveDraft.Presets.FirstOrDefault(p => FanCurveDraft.Same(Shown, p.Speeds)).Label;
        _presets.IsEnabled = !_busy;
        _undo.IsEnabled = !_busy && changed;

        // A button at work keeps its full colour.
        _reset.IsEnabled = _writing || (!_busy && FanCurveDraft.CanReset(curve));
        _apply.IsEnabled = _writing || (!_busy && FanCurveDraft.CanApply(curve, Shown));
        _apply.ToolTip = FanCurveDraft.Same(Shown, curve.Factory) ? "Raise a speed above factory first" : null;
    }

    /// <summary>A short line in the colours of the curve.</summary>
    private sealed class HeatLine : FrameworkElement
    {
        public HeatLine() => Height = 4;

        protected override void OnRender(DrawingContext dc)
        {
            Color Of(string key) => (TryFindResource(key) as SolidColorBrush)?.Color ?? Colors.Gray;
            var heat = new LinearGradientBrush([new GradientStop(Of("Chart"), 0), new GradientStop(Of("Warn"), 0.6), new GradientStop(Of("Bad"), 1)], 0);
            dc.DrawRoundedRectangle(heat, null, new Rect(0, 0, ActualWidth, ActualHeight), 2, 2);
        }
    }
}
