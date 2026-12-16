using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Power;

namespace ControlDeck.App.Native;

/// <summary>What the battery held over the months, from Windows' own record.</summary>
internal sealed class CapacityCard : Border
{
    private static readonly TimeSpan ReadAgainAfter = TimeSpan.FromHours(6);

    private readonly DeckSource _source;
    private readonly CapacityChart _chart = new();
    private readonly TextBlock _note = Ui.Note("Reading…");
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    public CapacityCard(DeckSource source)
    {
        _source = source;
        var section = new Section("", "Battery history");
        section.Body.Children.Add(_chart);
        section.Body.Children.Add(_note.Placed(top: 10));
        _chart.ShowIf(false);
        Child = section;
    }

    public async Task LoadAsync()
    {
        if (DateTimeOffset.Now - _readAt < ReadAgainAfter)
        {
            return;
        }

        _readAt = DateTimeOffset.Now;
        var (history, error) = _source.IsSample
            ? (SampleAgent.Capacity(DateOnly.FromDateTime(DateTime.Now)), null)
            : await BatteryHistoryReader.ReadAsync();
        if (history is null)
        {
            // Asked again the next time the page opens.
            _readAt = DateTimeOffset.MinValue;
            _note.Say(error);
            return;
        }

        var any = history.Readings.Count > 0;
        _chart.ShowIf(any);
        if (any)
        {
            _chart.Show(history);
        }

        _note.Say(history.Summary() + (any ? " Small ups and downs are normal." : ""));
    }
}

/// <summary>Starts a calibration and says what to do at each step.</summary>
internal sealed class CalibrationCard : Border
{
    private readonly NativeWindow _deck;
    private readonly Section _section = new("", "Battery calibration");
    private BatteryReport? _battery;
    private bool _asking;

    public CalibrationCard(NativeWindow deck)
    {
        _deck = deck;
        Child = _section;
        deck.Calibration.Changed += Redraw;
        Redraw();
    }

    public void Show(BatteryReport? battery)
    {
        var changed = _battery != battery;
        _battery = battery;

        // Only a running calibration shows the battery. Redrawing the rest would take the focus off its buttons.
        if (changed && _deck.Calibration.Run is not null)
        {
            Redraw();
        }
    }

    private void Redraw()
    {
        var body = _section.Body.Children;
        var hadFocus = IsKeyboardFocusWithin;
        body.Clear();
        if (_deck.Calibration.Run is { } run)
        {
            _asking = false;
            var (title, text, waits) = CalibrationText.Now(run, _battery);
            _section.Say(CalibrationText.StepName(run.Step), waits ? Tone.Warn : Tone.Ok);
            body.Add(Ui.Title(title));
            body.Add(Ui.Note(text).Placed(top: 2));
            var stop = LeftButton("Stop", () => _ = _deck.Calibration.StopAsync());
            body.Add(stop);
            if (hadFocus)
            {
                stop.Focus();
            }

            return;
        }

        _section.Say("");
        body.Add(Ui.Note(CalibrationText.What));
        if (_asking)
        {
            body.Add(Ui.Bullets(CalibrationText.Before).Placed(top: 8));
            body.Add(Ui.Line(
                Ui.Button("Start", () => _ = StartAsync()),
                Ui.Button("Cancel", () => Ask(false)).Placed(left: 8)).Placed(top: 12));
            return;
        }

        if (_deck.Calibration.Last is { } last)
        {
            body.Add(Ui.Note(CalibrationText.Last(last)).Placed(top: 8));
        }

        body.Add(LeftButton("Calibrate…", () => Ask(true)));
    }

    private void Ask(bool asking)
    {
        _asking = asking;
        Redraw();
    }

    private async Task StartAsync()
    {
        Ask(false);
        var problem = await _deck.Calibration.StartAsync();
        _deck.Notify(problem ?? "Calibration started", warn: problem is not null);
        await _deck.RefreshAsync();
    }

    private static Button LeftButton(string text, Action click)
    {
        var button = Ui.Button(text, click).Placed(top: 12);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return button;
    }
}

/// <summary>The keyboard light's level, and whether it goes off on battery.</summary>
internal sealed class KeyboardLightCard : Border
{
    private static readonly Choice[] Levels =
    [
        new("0", "Off", "No light"),
        new("1", "Low", "The lowest level"),
        new("2", "Medium", "The middle level"),
        new("3", "High", "The brightest level"),
    ];

    private readonly NativeWindow _deck;
    private readonly Segmented _levels = new();
    private readonly Switch _offOnBattery;
    private readonly TextBlock _problem = Ui.Note();
    private readonly Poll _poll;

    public KeyboardLightCard(NativeWindow deck)
    {
        _deck = deck;

        // Fn+F8 changes the light in the firmware without telling anyone.
        _poll = new Poll(TimeSpan.FromSeconds(10), LoadAsync);
        _levels.Offer("Keyboard light", Levels);
        _levels.Chosen += level => _ = SetAsync(level);
        _offOnBattery = Ui.Switch("Off on battery", on => deck.ChangeSettings(s => SettingsEdit.Set(s, on, "keyboardLight", "offOnBattery")));
        var section = new Section("", "Keyboard light", flush: true);
        section.Body.Children.Add(new Border { Child = Ui.Stack(_levels, _problem), Padding = new Thickness(16, 0, 16, 12) });
        section.Body.Children.Add(new Row("Off on battery", "Goes off when you unplug and comes back when you plug in. Fn+F8 still works.", _offOnBattery));
        Child = section;
        _problem.Say(null);
    }

    public void Run(bool live) => _poll.Run(live);

    public void SetBusy(bool busy) => _levels.IsEnabled = !busy;

    public void ShowSettings() => _offOnBattery.IsChecked = _deck.Settings.KeyboardLightOffOnBattery;

    private async Task LoadAsync()
    {
        var (light, error) = await _deck.Source.AskAsync<KeyboardLightReport>(AgentProtocol.KeyboardLight);
        var known = light is { Available: true };
        _levels.ShowIf(known);
        _levels.Value = light?.Level?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _problem.Say(known ? null : light?.Error ?? error);
    }

    private async Task SetAsync(string level)
    {
        var name = Levels.First(l => l.Value == level).Label.ToLowerInvariant();
        await _deck.ChangeAsync([new AgentStep(AgentProtocol.KeyboardLightSet, level)], $"Keyboard light: {name}");
        await _poll.NowAsync();
    }
}
