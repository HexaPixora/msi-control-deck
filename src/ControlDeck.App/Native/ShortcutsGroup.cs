using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>The user's own keyboard shortcuts for the profiles and full fan speed.</summary>
internal sealed class ShortcutsGroup : SettingsGroup
{
    private readonly StackPanel _rows = Ui.Stack();
    private readonly Dictionary<string, (TextBlock Problem, ShortcutBox Box)> _lines = [];
    private IReadOnlyList<(string, string, string)>? _shown;

    public ShortcutsGroup(NativeWindow deck)
        : base(deck)
    {
        var section = new Section("\uE945", "Shortcuts", flush: true);
        section.Body.Children.Add(_rows);
        section.Body.Children.Add(Ui.Block(Ui.Note("They work in other apps and most games, also while this window is closed. Hold two of Ctrl, Alt and Shift, and press a letter, a number or an F key.")));
        Content = section;
    }

    public override void SetLive(bool live)
    {
        if (live)
        {
            // A combination another program held may be free by now.
            Deck.Shortcuts?.SettingsChanged();
            Show(null);
        }
        else
        {
            foreach (var (_, box) in _lines.Values)
            {
                box.Stop();
            }
        }
    }

    public override void Show(StatusReport? status)
    {
        var actions = Deck.Settings.Shortcuts;
        var rows = actions.Select(a => (a.Id, a.Name, a.Hint)).ToList();
        if (_shown is null || !_shown.SequenceEqual(rows))
        {
            _shown = rows;
            Build(actions);
        }

        foreach (var action in actions)
        {
            var (problem, box) = _lines[action.Id];
            box.Keys = action.Keys;
            problem.Colour(box.IsListening && box.Problem is null ? "MutedText" : "Warn");
            problem.Say(box.Problem ?? (box.IsListening ? "Esc cancels. If nothing happens, another program already uses those keys." : null) ?? (Deck.Shortcuts?.IsTaken(action.Id) == true ? $"Another program already uses {action.Keys}. Choose other keys." : null));
        }
    }

    private void Build(IReadOnlyList<ShortcutAction> actions)
    {
        _lines.Clear();
        _rows.Children.Clear();
        foreach (var action in actions)
        {
            var problem = Ui.Note(colour: "Warn").Placed(top: 2);
            var box = new ShortcutBox(action.Name);
            box.Listening += on =>
            {
                Deck.Shortcuts?.Pause(on);
                Show(null);
            };
            box.Pressed += keys =>
            {
                var now = Deck.Settings.Shortcuts;
                box.Problem = keys is null ? null : now.First(a => a.Id == action.Id).Problem(keys, now);
                if (box.Problem is null)
                {
                    box.Stop();
                    Deck.ChangeSettings(s => SettingsEdit.SetShortcut(s, action.Id, keys));
                }

                Show(null);
            };
            var row = new Row(action.Name, action.Hint, box);
            row.Extra.Children.Add(problem);
            _rows.Children.Add(row);
            _lines[action.Id] = (problem, box);
        }
    }
}

/// <summary>Shows a combination and takes a new one: click it, then press the keys. Esc keeps the old one.</summary>
internal sealed class ShortcutBox : StackPanel
{
    private readonly Button _button;
    private readonly Button _clear;
    private readonly string _name;
    private Shortcut? _keys;
    private bool _listening;

    public ShortcutBox(string name)
    {
        _name = name;
        Orientation = Orientation.Horizontal;
        _clear = Ui.IconButton("", $"Remove the shortcut for {name}", () => Pressed?.Invoke(null));
        _clear.VerticalAlignment = VerticalAlignment.Center;
        _button = Ui.Button("", () => Listen(!_listening));
        _button.MinWidth = 132;
        _button.PreviewKeyDown += OnKey;
        _button.LostKeyboardFocus += (_, _) => Stop();
        Children.Add(_clear.Placed(right: 4));
        Children.Add(_button);
        Write();
    }

    /// <summary>True while it waits for keys.</summary>
    public event Action<bool>? Listening;

    /// <summary>A combination was pressed, or null when it was taken away.</summary>
    public event Action<Shortcut?>? Pressed;

    /// <summary>What was wrong with the last keys pressed, until it listens again.</summary>
    public string? Problem { get; set; }

    public bool IsListening => _listening;

    public Shortcut? Keys
    {
        set
        {
            _keys = value;
            Write();
        }
    }

    public void Stop() => Listen(false);

    private void Listen(bool on)
    {
        if (_listening == on)
        {
            return;
        }

        _listening = on;
        Problem = null;
        Write();
        Listening?.Invoke(on);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_listening)
        {
            return;
        }

        // With Alt held Windows names every key "System".
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            return;
        }

        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        if (key == Key.Escape)
        {
            Stop();
            return;
        }

        Pressed?.Invoke(ShortcutService.Held(key));
    }

    private void Write()
    {
        _button.Content = _listening ? "Press the keys…" : _keys?.ToString() ?? "Choose keys";
        _button.Named($"Shortcut for {_name}: {(_listening ? "press the keys" : _keys?.ToString() ?? "not set")}");
        _clear.Visibility = _keys is null ? Visibility.Hidden : Visibility.Visible;
    }
}
