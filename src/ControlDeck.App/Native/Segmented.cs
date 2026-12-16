using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// One choice out of a few, as a row of buttons with a mark that slides behind the chosen one.
/// A click only asks: the mark moves when <see cref="Value"/> is set from what the laptop reports,
/// so it never shows a setting that did not take.
/// </summary>
internal sealed class Segmented : Border
{
    private readonly string _group = Guid.NewGuid().ToString("N");
    private readonly List<RadioButton> _buttons = [];
    private readonly SlidingPill _pill;
    private IReadOnlyList<Choice> _offered = [];
    private string? _value;
    private bool _setting;

    public Segmented()
        : this(false)
    {
    }

    /// <param name="profiles">The row of the profiles: without a field behind it, the mark in the window's colour.</param>
    public Segmented(bool profiles)
    {
        _pill = new SlidingPill();
        if (profiles)
        {
            _pill.Coloured().Radius = 11;
            Height = 34;
            return;
        }

        CornerRadius = new CornerRadius(13);
        Height = 36; // The buttons fill it: with a height of their own, rounding could cut off their lower edge.
        Padding = new Thickness(3);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "Muted");
        SetResourceReference(BorderBrushProperty, "Line");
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
            _pill.MoveTo(_buttons.FirstOrDefault(b => b.IsChecked == true));
        }
    }

    /// <param name="style">How each button looks.</param>
    /// <param name="equal">Equal widths that fill the row, or each as wide as its text.</param>
    /// <param name="glyph">An icon before the text.</param>
    public void Offer(string label, IReadOnlyList<Choice> choices, string style = "Segment", bool equal = true, Func<Choice, string>? glyph = null)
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
            var button = new RadioButton { Content = choice.Label, ToolTip = choice.Hint.Length > 0 ? choice.Hint : null, Tag = choice.Value, GroupName = _group };
            if (glyph is not null)
            {
                button.Content = Ui.Line(Ui.Glyph(glyph(choice)).Placed(right: 7), new TextBlock { Text = choice.Label, VerticalAlignment = VerticalAlignment.Center });
            }

            button.SetResourceReference(StyleProperty, style);
            if (!equal)
            {
                button.Padding = new Thickness(13, 0, 13, 0);
            }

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

        row.SizeChanged += (_, _) => _pill.Settle();
        row.IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(_pill.Settle, System.Windows.Threading.DispatcherPriority.Loaded);
        if (_pill.Parent is Panel before)
        {
            before.Children.Clear();
        }

        Child = new Grid { Children = { _pill, row } };
        Value = _value;
    }
}
