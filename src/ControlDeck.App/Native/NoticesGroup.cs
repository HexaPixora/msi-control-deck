using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>A switch for each kind of Windows notification, and an example of each.</summary>
internal sealed class NoticesGroup : SettingsGroup
{
    private readonly List<(CheckBox Box, Func<PanelSettings, bool> Value)> _switches = [];
    private readonly Segmented _limit = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };

    public NoticesGroup(NativeWindow deck)
        : base(deck)
    {
        var section = new Section("", "Notifications", flush: true);
        _limit.Offer("CPU limit", PanelSettings.TempAlertLimits);
        _limit.Chosen += limit => deck.ChangeSettings(s => SettingsEdit.Set(s, int.Parse(limit, CultureInfo.InvariantCulture), "tempAlert", "limitC"));

        var heat = Add("heat", "CPU running hot", "After a minute above the limit, with a button for full fan speed. At most once every 10 minutes.", s => s.TempAlertOn, "tempAlert", "enabled");
        heat.Extra.Children.Insert(0, _limit.Placed(top: 8, bottom: 4));
        Add("game", "After a game", "How long it ran and whether it slowed down, for the games on your list. Not for games under 5 minutes.", s => s.Notices.Game, "notifications", "game");
        Add("drive", "Drive needs attention", "When Windows reports a problem with a drive, or one is running out of space.", s => s.Notices.Drive, "notifications", "drive");
        Add("battery", "Battery is worn", "Once when it has lost 40% of its capacity, and once at 60%.", s => s.Notices.Battery, "notifications", "battery");
        Add("update", "New version", "Looked for every hour. Told once, and again a day later while it is not installed.", s => s.Notices.Update, "notifications", "update");
        section.Body.Children.Add(Ui.Block(Ui.Note("They wait until a game or film that fills the screen is over. Only the heat warning comes at once, but Windows may hide it during a game and keep it in the notification centre.")));
        Content = section;

        Row Add(string kind, string title, string hint, Func<PanelSettings, bool> value, params string[] path)
        {
            var box = Ui.Switch(title, on => deck.ChangeSettings(s => SettingsEdit.Set(s, on, path)));
            _switches.Add((box, value));
            var example = Ui.Button("Show an example", () => ShowExample(kind), "PlainButton").Named($"Show an example: {title}");
            example.HorizontalAlignment = HorizontalAlignment.Left;
            example.Height = 22;
            example.Padding = new Thickness(6, 0, 6, 0);
            example.SetResourceReference(ForegroundProperty, "Brand");
            var row = new Row(title, hint, box);
            row.Extra.Children.Add(example.Placed(-6, 2));
            section.Body.Children.Add(row);
            return row;
        }
    }

    public override void Show(StatusReport? status)
    {
        var settings = Deck.Settings;
        foreach (var (box, value) in _switches)
        {
            box.IsChecked = value(settings);
        }

        _limit.ShowIf(settings.TempAlertOn);
        _limit.Value = settings.TempAlertLimitC.ToString(CultureInfo.InvariantCulture);
    }

    private void ShowExample(string kind)
    {
        if (Deck.Notices is { } notices && !notices.Example(kind) && !Deck.Source.IsSample)
        {
            Deck.Notify("Windows did not take the notification. Look for Control Deck in Windows Settings > System > Notifications.", warn: true);
        }
    }
}
