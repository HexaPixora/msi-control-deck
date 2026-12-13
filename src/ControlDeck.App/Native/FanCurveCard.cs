using System.Windows;
using System.Windows.Controls;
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
    private readonly NativeWindow _deck;
    private readonly Section _section = new("\uE9CA", "Fan curve");
    private readonly TextBlock _failed = Ui.Note(colour: "Warn");
    private readonly TextBlock _problem = Ui.Note(colour: "Warn");
    private readonly TextBlock _note = Ui.Note();
    private readonly CurveChart _chart = new();
    private readonly DockPanel _all = new();
    private readonly List<(Button Button, int[] Speeds)> _presets = [];
    private readonly Button _reset;
    private readonly Button _apply;
    private FanCurveStatus? _curve;
    private IReadOnlyList<int>? _draft;
    private IReadOnlyList<int>? _dragFrom;
    private (FanMode, PerformanceMode)? _readFor;
    private int? _cpu;
    private bool _busy;
    private bool _writing;

    public FanCurveCard(NativeWindow deck)
    {
        _deck = deck;
        _reset = Ui.Button("Back to automatic", () => _ = SendAsync(null), glyph: "\uE7A7");
        _apply = Ui.Button("Apply", () => _ = SendAsync(Shown), "PrimaryButton").Placed(left: 8);
        var starts = new StackPanel { Orientation = Orientation.Horizontal };
        starts.Children.Add(Ui.Note("Start from").Placed(right: 8));
        ((TextBlock)starts.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        foreach (var (label, speeds) in FanCurveDraft.Presets)
        {
            var button = Ui.Button(label, () => Draft(speeds)).Placed(right: 6);
            _presets.Add((button, speeds));
            starts.Children.Add(button);
        }

        // The two groups share a line where there is room, and stack where there is not.
        var buttons = new WrapPanel();
        buttons.Children.Add(starts.Placed(right: 12, top: 8));
        buttons.Children.Add(Ui.Line(_reset, _apply).Placed(top: 8));

        _all.Children.Add(Ui.Stack(
            Ui.Note("Your own fan speed for each CPU temperature. Drag a step up for a cooler, louder laptop. Grey is the factory speed, and no step can go below it."),
            _problem.Placed(top: 8)).Docked(Dock.Top));
        _all.Children.Add(Ui.Stack(_note, buttons).Docked(Dock.Bottom));
        _all.Children.Add(_chart.Placed(top: 12, bottom: 10));
        _section.Body.Children.Add(_failed);

        // The chart takes the height that is left beside the controls.
        var fill = (DockPanel)_section.Child;
        fill.Children.Remove(_section.Body);
        fill.Children.Add(_section.Body.Docked(Dock.Top).Placed(16, 0, 16));
        fill.Children.Add(_all.Placed(16, 0, 16, 14));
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

    private void Draft(IReadOnlyList<int> speeds)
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
    private async Task SendAsync(IReadOnlyList<int>? speeds)
    {
        _writing = true;
        Redraw();
        var applied = await _deck.ChangeAsync(
            [new AgentStep(AgentProtocol.FanCurveSet, speeds is null ? "off" : FanCurve.Format(speeds))],
            speeds is null ? "The fan is back on automatic" : "The fan follows your curve");
        _writing = false;
        if (applied)
        {
            _draft = null;
        }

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
        _section.Say(FanCurveDraft.Summary(state), problem is not null ? Tone.Warn : state == FanCurveState.On ? Tone.Ok : Tone.Normal);
        _problem.Say(problem);
        _chart.IsEnabled = !_busy;
        _chart.Opacity = _busy ? 0.6 : 1;
        _chart.Show(curve, Shown);
        _note.Text = _writing
            ? "Writing and checking. This takes up to 10 seconds."
            : $"Each speed applies from its temperature up. The CPU is at {_cpu} °C now. Kept after a restart, sleep or a mode change; Cooler Boost still runs the fan at full speed.";
        foreach (var (button, speeds) in _presets)
        {
            var chosen = FanCurveDraft.Same(Shown, speeds);
            button.SetResourceReference(Control.ForegroundProperty, chosen ? "Brand" : "Foreground");
            button.SetResourceReference(Control.BorderBrushProperty, chosen ? "Brand" : "Line");
            button.IsEnabled = !_busy;
        }

        _reset.IsEnabled = !_busy && FanCurveDraft.CanReset(curve);
        _apply.IsEnabled = !_busy && FanCurveDraft.CanApply(curve, Shown);
        _apply.ToolTip = FanCurveDraft.Same(Shown, curve.Factory) ? "Raise a speed above factory first" : null;
        ToolTipService.SetShowOnDisabled(_apply, true);
    }
}
