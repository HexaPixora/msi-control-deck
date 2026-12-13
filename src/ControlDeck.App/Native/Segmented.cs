using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// One choice out of a few, as a row of buttons. A click only asks: the marked
/// button changes when <see cref="Value"/> is set from what the laptop reports,
/// so it never shows a setting that did not take.
/// </summary>
internal sealed class Segmented : Border
{
    private readonly string _group = Guid.NewGuid().ToString("N");
    private readonly List<RadioButton> _buttons = [];
    private IReadOnlyList<Choice> _offered = [];
    private string? _value;
    private bool _setting;

    public Segmented()
    {
        CornerRadius = new CornerRadius(10);
        Height = 34; // The buttons fill it: with a height of their own, rounding could cut off their lower edge.
        Padding = new Thickness(2, 3, 2, 3);
        SetResourceReference(BackgroundProperty, "Muted");
    }

    /// <summary>The user picked another choice.</summary>
    public event Action<string>? Chosen;

    /// <summary>The choice set now; null marks none.</summary>
    public string? Value
    {
        get => _value;
        set
        {
            _value = value;
            _setting = true;
            foreach (var button in _buttons)
            {
                button.IsChecked = (string)button.Tag == value;
            }

            _setting = false;
        }
    }

    /// <param name="equal">Equal widths that fill the row, or each as wide as its text.</param>
    public void Offer(string label, IReadOnlyList<Choice> choices, string style = "Segment", bool equal = true)
    {
        // The same choices again: leave the buttons, so the focus stays on them.
        if (_offered.SequenceEqual(choices))
        {
            return;
        }

        _offered = choices;
        AutomationProperties.SetName(this, label);
        Panel row = equal ? new UniformGrid { Rows = 1 } : new StackPanel { Orientation = Orientation.Horizontal };
        _buttons.Clear();
        foreach (var choice in choices)
        {
            var button = new RadioButton { Content = choice.Label, ToolTip = choice.Hint, Tag = choice.Value, GroupName = _group };
            button.SetResourceReference(StyleProperty, style);
            AutomationProperties.SetName(button, $"{label}: {choice.Label}");
            AutomationProperties.SetHelpText(button, choice.Hint);

            // Not Click: a screen reader picks a choice without one.
            button.Checked += (_, _) =>
            {
                if (_setting)
                {
                    return;
                }

                Value = _value;
                Chosen?.Invoke((string)button.Tag);
            };
            _buttons.Add(button);
            row.Children.Add(button);
        }

        Child = row;
        Value = _value;
    }
}
