using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>What is shown on top of a listed game, and in which corner.</summary>
internal sealed class OverlayCard : ContentControl
{
    private readonly NativeWindow _deck;
    private readonly CheckBox _enabled;
    private readonly StackPanel _rows = Ui.Stack();
    private readonly Segmented _corner = new();
    private readonly List<(CheckBox Box, Func<OverlaySettings, bool> Value)> _switches = [];
    private readonly Button _example;
    private readonly TextBlock _keys = Ui.Note();

    public OverlayCard(NativeWindow deck)
    {
        _deck = deck;
        Focusable = false;
        _enabled = Ui.Switch("Figures on top of a game", on => Save(on, "enabled"));
        var section = new Section("", "On top of a game", flush: true) { Aside = _enabled };
        section.Body.Children.Add(Ui.Block(Ui.Note("Small figures in a corner, only over the games on your list and only while the game is in front.")));
        Add("FPS", "Counted from Windows' own record of each frame. Nothing is added to the game.", "fps", s => s.Fps);
        Add("Temperatures", "CPU and graphics.", "temperatures", s => s.Temperatures);
        Add("Fan speed", null, "fan", s => s.Fan);
        _corner.Offer("Corner", OverlaySettings.Corners);
        _corner.Chosen += corner => Save(corner, "corner");
        _rows.Children.Add(Ui.Block(_corner));
        section.Body.Children.Add(_rows);

        _example = Ui.Button("Show an example", () => _deck.GameOverlay?.Example(), hint: "Shows it in the corner of the screen for a few seconds");
        _example.VerticalAlignment = VerticalAlignment.Center;
        var foot = new DockPanel();
        foot.Children.Add(_example.Docked(Dock.Right).Placed(left: 12));
        foot.Children.Add(Ui.Stack(Ui.Note("Not visible in a game? Set the game to Borderless or Windowed full screen."), _keys.Placed(top: 2)));
        section.Body.Children.Add(Ui.Block(foot));
        Content = section;
    }

    public void Show()
    {
        var settings = _deck.Settings.Overlay;
        _enabled.IsChecked = settings.Enabled;
        _rows.Opacity = settings.Enabled ? 1 : 0.6;
        _corner.Value = settings.Corner;
        foreach (var (box, value) in _switches)
        {
            box.IsChecked = value(settings);
        }

        _example.IsEnabled = settings.ShowsAnything && _deck.GameOverlay is not null;
        var keys = _deck.Settings.Shortcuts.FirstOrDefault(a => a.Id == ShortcutAction.GameOverlay)?.Keys;
        _keys.Text = keys is null ? "A shortcut to switch it can be set in Settings > Shortcuts." : $"{keys} switches it on and off.";
    }

    private void Add(string title, string? hint, string name, Func<OverlaySettings, bool> value)
    {
        var box = Ui.Switch(title, on => Save(on, name));
        _switches.Add((box, value));
        _rows.Children.Add(new Row(title, hint, box));
    }

    private void Save(JsonNode value, string name) => _deck.ChangeSettings(s => SettingsEdit.Set(s, value, "overlay", name));
}
