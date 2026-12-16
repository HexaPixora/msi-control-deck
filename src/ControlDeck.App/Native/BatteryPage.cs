using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>Battery level, health and history, the charge limit, calibration, what a plug or unplug applies, the keyboard light and the graphics mode.</summary>
internal sealed class BatteryPage : UserControl, IDeckPage
{
    private readonly NativeWindow _deck;
    private readonly StackPanel _notice = Ui.Stack();
    private readonly Section _battery = new("\uEBAA", "Battery");
    private readonly TextBlock _level = new() { FontSize = 26, FontWeight = FontWeights.SemiBold };
    private readonly ProgressBar _bar = new ProgressBar().Named("Battery level");
    private readonly Grid _meter = new();
    private readonly Border _mark = new() { Width = 2, Height = 12, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _markGrid = new() { IsHitTestVisible = false };
    private readonly TextBlock _unknown = Ui.Note();
    private readonly UniformGrid _figures = new() { Rows = 1 };
    private readonly Section _limit = new("\uE83E", "Charge limit");
    private readonly Segmented _limits = new();
    private readonly TextBlock _limitNote = Ui.Note().Placed(top: 8);
    private readonly Segmented _sourceMode = new() { Width = 208 };
    private readonly Row _sourceRow;
    private readonly StackPanel _sources = Ui.Stack();
    private readonly Picker _plugged = new("Profile when plugged in");
    private readonly Picker _unplugged = new("Profile on battery");
    private readonly Row _pluggedRow;
    private readonly Row _unpluggedRow;
    private readonly GraphicsCard _graphics;
    private readonly CapacityCard _history;
    private readonly CalibrationCard _calibration;
    private readonly KeyboardLightCard _light;
    private StatusReport? _status;

    public BatteryPage(NativeWindow deck)
    {
        _deck = deck;
        _mark.SetResourceReference(Border.BackgroundProperty, "Foreground");
        _markGrid.ColumnDefinitions.Add(new ColumnDefinition());
        _markGrid.ColumnDefinitions.Add(new ColumnDefinition());
        _markGrid.Children.Add(_mark.InColumn(1));
        _bar.VerticalAlignment = VerticalAlignment.Center;
        _meter.Children.Add(_bar);
        _meter.Children.Add(_markGrid);
        for (var i = 0; i < 4; i++)
        {
            _figures.Children.Add(new Figure());
        }

        _battery.Body.Children.Add(_level);
        _battery.Body.Children.Add(_meter.Placed(top: 6));
        _battery.Body.Children.Add(_unknown);
        _battery.Body.Children.Add(_figures.Placed(top: 12));

        _limits.Offer("Charge limit", PanelChoices.Charges);
        _limits.Chosen += charge =>
        {
            if (_status is { } status)
            {
                _ = deck.ChangeAsync(PanelChoices.SetCharge(charge, status), $"Charge limit set to {charge}%");
            }
        };
        _limit.Body.Children.Add(_limits);
        _limit.Body.Children.Add(_limitNote);

        _sourceMode.Offer("When I plug in or unplug", [new Choice("same", "Same on both", ""), new Choice("switch", "Switch", "")]);
        _sourceMode.Chosen += mode => Save("mode", mode);
        _plugged.Chosen += id => Save("pluggedIn", id);
        _unplugged.Chosen += id => Save("battery", id);
        _sourceRow = new Row("When I plug in or unplug", "", _sourceMode);
        _pluggedRow = new Row("Plugged in", "", _plugged);
        _unpluggedRow = new Row("On battery", "", _unplugged);
        _sources.Children.Add(_pluggedRow);
        _sources.Children.Add(_unpluggedRow);
        _sources.Children.Add(Ui.Block(Ui.Note("While Game Mode runs it stays in charge; the profile for the new source applies when the game ends."), 8));
        var source = new Section("\uE945", "Power source", flush: true);
        source.Body.Children.Add(_sourceRow);
        source.Body.Children.Add(_sources);

        _graphics = new GraphicsCard(deck);
        _graphics.VerticalAlignment = source.VerticalAlignment = VerticalAlignment.Top;
        _history = new CapacityCard(deck.Source);
        _calibration = new CalibrationCard(deck);
        _light = new KeyboardLightCard(deck);
        Content = Ui.Stack(
            _notice,
            Ui.Columns(_battery, _limit),
            Ui.Columns(_history, Ui.Stack(_calibration, _light.Placed(top: 12))).Placed(top: 12),
            Ui.Columns(source, _graphics).Placed(top: 12));
    }

    public bool NeedsStatus => true;

    public void SetLive(bool live)
    {
        _light.Run(live);
        if (live)
        {
            _ = _graphics.LoadAsync();
            _ = _history.LoadAsync();
        }
    }

    public void SetBusy(bool busy)
    {
        _limits.IsEnabled = !busy;
        _light.SetBusy(busy);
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
        var state = status.Firmware.State;
        ShowLevel(status.Battery, state?.ChargeLimitPercent);
        _calibration.Show(status.Battery);
        _light.ShowIf(state is not null);
        _light.ShowSettings();

        // Level and health come from Windows, so they show even when the firmware cannot be read.
        _limit.Visibility = state is null ? Visibility.Hidden : Visibility.Visible;
        _graphics.ShowIf(state is not null);
        _limits.Value = PanelChoices.CurrentCharge(status);
        _limitNote.Text = SmallFigures.ChargeLimit(state?.ChargeLimitPercent);

        var power = _deck.Settings.PowerSource;
        var profiles = _deck.ProfileChoices;
        _sourceMode.Value = power.Switch ? "switch" : "same";
        _sourceRow.Hint.Say(power.Switch
            ? "Applies at the next plug or unplug. A change you make by hand stays until then."
            : "Nothing changes when the charger goes in or out.");
        _sources.ShowIf(power.Switch);
        _plugged.Show(profiles, power.PluggedIn.Id);
        _unplugged.Show(profiles, power.Battery.Id);
        _pluggedRow.Hint.Say(PanelChoices.Describe(power.PluggedIn));
        _unpluggedRow.Hint.Say(PanelChoices.Describe(power.Battery));
    }

    private void Save(string name, string value) => _deck.ChangeSettings(s => SettingsEdit.Set(s, value, "powerSource", name));

    private void ShowLevel(Core.Power.BatteryReport? battery, int? limit)
    {
        var level = SmallFigures.Level(battery);
        _level.ShowIf(level is not null);
        _meter.ShowIf(level is not null);
        _level.Text = $"{level}%";
        _bar.Value = level ?? 0;
        _bar.SetResourceReference(ForegroundProperty, level <= 15 && battery is { PluggedIn: false } ? "Warn" : "Ok");
        _markGrid.ShowIf(limit is < 100);
        _markGrid.ColumnDefinitions[0].Width = new GridLength(limit ?? 0, GridUnitType.Star);
        _markGrid.ColumnDefinitions[1].Width = new GridLength(100 - (limit ?? 0), GridUnitType.Star);
        _meter.ToolTip = limit is < 100 ? $"Charging stops at {limit}%" : null;
        if (battery is not { Present: true } present)
        {
            _battery.Say("Unknown");
            _unknown.Say(battery is null ? "Windows does not report the battery level here." : battery.Error ?? "Windows reports no battery.");
            _figures.ShowIf(false);
            return;
        }

        _battery.Say(present.Charging ? "Charging" : present.PluggedIn ? "Plugged in, not charging" : "On battery", present.Charging ? Tone.Ok : Tone.Normal);
        _unknown.Say(null);
        _figures.ShowIf(true);
        foreach (var (figure, view) in SmallFigures.Battery(present, limit).Zip(_figures.Children.OfType<Figure>()))
        {
            view.Show(figure);
        }
    }

    /// <summary>The BIOS graphics setting. A click asks first; the agent writes and checks each step.</summary>
    private sealed class GraphicsCard : Border
    {
        private readonly NativeWindow _deck;
        private readonly Section _section = new("\uF211", "Graphics", flush: true);
        private GraphicsMode? _mode;
        private int? _asking;
        private bool _busy;
        private GpuSwitchResult? _result;

        public GraphicsCard(NativeWindow deck)
        {
            _deck = deck;
            Child = _section;
            _section.Body.Children.Add(Ui.Block(Ui.Note("Reading…")));
        }

        public async Task LoadAsync()
        {
            (_mode, _) = await _deck.Source.AskAsync<GraphicsMode>(AgentProtocol.GpuSwitch);
            Redraw();
        }

        private void Redraw()
        {
            var body = _section.Body.Children;
            body.Clear();
            if (_mode is not { Usable: true } mode)
            {
                _section.Say("");
                body.Add(Ui.Block(Ui.Note(_mode is null ? "Graphics mode is not available." : _mode.Error ?? "The BIOS reports that the graphics switch is not supported.")));
                return;
            }

            _section.Say(mode.Pending ? $"{GraphicsMode.Name(mode.RequestedMode)} after next shutdown" : $"{GraphicsMode.Name(mode.CurrentMode)} active", mode.Pending ? Tone.Warn : Tone.Normal);
            foreach (var offer in GraphicsMode.Offered.Where(o => o.Id != 2 || mode.IntegratedSupported))
            {
                body.Add(Choice(mode, offer.Id, offer.Name, offer.Hint));
            }

            if (_asking is { } asked)
            {
                body.Add(Confirm(mode, GraphicsMode.Offered.First(o => o.Id == asked)));
            }

            if (_busy)
            {
                body.Add(Ui.Block(Ui.Note("Writing and checking each step. This takes about 10 seconds.")));
            }

            if (_result is { } result)
            {
                var said = Ui.Stack(Ui.Note(result.Message, result.Applied ? "Foreground" : "Warn"));
                if (result.ShutdownNeeded)
                {
                    said.Children.Add(Left(Ui.Button("Shut down now", ShutDown)).Placed(top: 8));
                }

                body.Add(Ui.Block(said));
            }

            body.Add(Ui.Block(Ui.Note($"Read from the BIOS: {GraphicsMode.Name(mode.CurrentMode)} active. Discrete only: {(mode.DiscreteSupported ? "supported, not offered" : "not supported by this BIOS")}."), 8));
        }

        private RadioButton Choice(GraphicsMode mode, int id, string name, string hint)
        {
            var active = mode.CurrentMode == id;
            var title = new TextBlock();
            title.Inlines.Add(new Run(name) { FontWeight = FontWeights.Medium });
            var note = active ? "Active" : mode.Pending && mode.RequestedMode == id ? "After next shutdown" : null;
            if (note is not null)
            {
                var run = new Run("   " + note) { FontSize = 12 };
                run.SetResourceReference(TextElement.ForegroundProperty, active ? "MutedText" : "Warn");
                title.Inlines.Add(run);
            }

            var row = new RadioButton { Content = Ui.Stack(title, Ui.Note(hint).Placed(top: 2)), IsChecked = active, IsEnabled = !_busy, GroupName = "GraphicsMode" }.Styled("MarkedRow").Named($"{name}. {note}");

            // The mark stays on the mode the BIOS reports; picking a row only asks. The
            // active row is already marked, so only a click on it can withdraw a waiting switch.
            row.Checked += (_, _) => Ask();
            row.Click += (_, _) =>
            {
                if (active)
                {
                    Ask();
                }
            };
            return row;

            void Ask()
            {
                _result = null;
                _asking = active && !mode.Pending ? null : id;
                Redraw();
            }
        }

        private Border Confirm(GraphicsMode mode, (int Id, string Arg, string Name, string Hint) asked)
        {
            var withdraw = asked.Id == mode.CurrentMode;
            string[] lines = withdraw
                ? ["Withdraws the switch that is waiting for the next shutdown. Changes the BIOS graphics setting."]
                :
                [
                    "Changes the BIOS graphics setting and two firmware values.",
                    "Takes effect after a full shutdown. The laptop turns itself back on.",
                    "If drive C: uses BitLocker, have the recovery key at hand.",
                ];
            var block = Ui.Stack(Ui.Title(withdraw ? $"Stay on {asked.Name}?" : $"Switch to {asked.Name}?"));
            foreach (var line in lines)
            {
                block.Children.Add(Ui.Note("•  " + line).Placed(top: 3));
            }

            block.Children.Add(Ui.Line(
                Ui.Button(withdraw ? "Withdraw" : "Switch", () => _ = ApplyAsync(asked.Arg)),
                Ui.Button("Cancel", () => { _asking = null; Redraw(); }).Placed(left: 8)).Placed(top: 8));
            return Ui.Block(block).Named("Confirm graphics switch");
        }

        private async Task ApplyAsync(string mode)
        {
            (_asking, _result, _busy) = (null, null, true);
            Redraw();
            var (result, error) = await _deck.Source.AskAsync<GpuSwitchResult>(AgentProtocol.GpuSwitchSet, mode, 40);
            _result = result ?? new GpuSwitchResult(false, false, error ?? "The change was refused.");
            _busy = false;
            await LoadAsync();
        }

        private void ShutDown()
        {
            if (!_deck.Source.Keeps)
            {
                _deck.Notify("This window is only for looking. Nothing was shut down.", warn: true);
                return;
            }

            // A normal shutdown, not a forced one: programs with unsaved work can still stop it.
            using var _ = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
        }

        private static Button Left(Button button)
        {
            button.HorizontalAlignment = HorizontalAlignment.Left;
            return button;
        }
    }
}
