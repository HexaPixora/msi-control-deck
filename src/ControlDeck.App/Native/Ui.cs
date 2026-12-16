using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>The window's building blocks in code: text, buttons, rows and badges in its own styles.</summary>
internal static class Ui
{
    public static T Styled<T>(this T element, string style)
        where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, style);
        return element;
    }

    public static T Placed<T>(this T element, double left = 0, double top = 0, double right = 0, double bottom = 0)
        where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }

    public static T Docked<T>(this T element, Dock side)
        where T : UIElement
    {
        DockPanel.SetDock(element, side);
        return element;
    }

    public static T InColumn<T>(this T element, int column)
        where T : UIElement
    {
        Grid.SetColumn(element, column);
        return element;
    }

    public static T Named<T>(this T element, string name)
        where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    /// <summary>A plain part filled with one of the window's colours.</summary>
    public static Border In(this Border part, string colour, double opacity = 1)
    {
        part.SetResourceReference(Border.BackgroundProperty, colour);
        part.Opacity = opacity;
        return part;
    }

    /// <summary>A part that is there or not from the start.</summary>
    public static T ShownIf<T>(this T element, bool shown)
        where T : UIElement
    {
        element.ShowIf(shown);
        return element;
    }

    public static void ShowIf(this UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    public static void Colour(this TextBlock text, string key) => text.SetResourceReference(TextBlock.ForegroundProperty, key);

    public static string Key(this Tone tone, string normal) => tone switch { Tone.Ok => "Ok", Tone.Warn => "Warn", Tone.Bad => "Bad", _ => normal };

    /// <summary>The main text of a row.</summary>
    public static TextBlock Title(string text = "") => new() { Text = text, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>Small muted text that wraps.</summary>
    public static TextBlock Note(string text = "", string? colour = null)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }.Styled("Small");
        if (colour is not null)
        {
            note.Colour(colour);
        }

        return note;
    }

    /// <summary>Text that shows only while it says something.</summary>
    public static void Say(this TextBlock note, string? text)
    {
        note.Text = text ?? "";
        note.ShowIf(!string.IsNullOrEmpty(text));
    }

    public static TextBlock Glyph(string glyph, double size = 13, string? colour = null)
    {
        var icon = new TextBlock { Text = glyph }.Styled("Icon");
        icon.FontSize = size;
        if (colour is not null)
        {
            icon.Colour(colour);
        }

        return icon;
    }

    public static Button Button(string text, Action click, string style = "OutlineButton", string? hint = null, string? glyph = null)
    {
        var button = new Button { ToolTip = hint }.Styled(style).Named(text);
        button.Click += (_, _) => click();
        button.Content = glyph is null
            ? text
            : new StackPanel { Orientation = Orientation.Horizontal, Children = { Glyph(glyph, 11).Placed(right: 6), new TextBlock { Text = text } } };
        return button;
    }

    /// <summary>
    /// Runs something a button starts: it turns and says so, then shows for a
    /// moment how it ended. The button keeps its width, so nothing jumps.
    /// </summary>
    /// <param name="work">Null when it did not work: the button is as before at once, and whoever runs it says why.</param>
    public static async Task RunAsync(this Button button, string busy, Func<Task<string?>> work)
    {
        var (content, width) = (button.Content, button.MinWidth);
        button.MinWidth = button.ActualWidth;
        button.IsHitTestVisible = false;
        button.Content = Line(new Spinner().Placed(right: 8), new TextBlock { Text = busy });
        try
        {
            if (await work() is { } done)
            {
                button.Content = Line(Glyph("\uE73E", 12).Placed(right: 7), new TextBlock { Text = done });
                await Task.Delay(1300);
            }
        }
        finally
        {
            (button.Content, button.MinWidth) = (content, width);
            button.IsHitTestVisible = true;
        }
    }

    /// <summary>A square button with only an icon; its name is read out and shown on hover.</summary>
    public static Button IconButton(string glyph, string name, Action click, double size = 32, string style = "PlainButton")
    {
        var button = new Button
        {
            Width = size,
            Height = size,
            Padding = default,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            ToolTip = name,
            Content = Glyph(glyph, 12, style == "PlainButton" ? "MutedText" : null),
        }.Styled(style).Named(name);
        button.Click += (_, _) => click();
        return button;
    }

    public static Switch Switch(string name, Action<bool> asked)
    {
        var box = new Switch().Styled("Switch").Named(name);
        box.Asked += asked;
        return box;
    }

    public static Border Badge(string text, Tone tone)
    {
        var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.Medium };
        label.Colour(tone.Key("MutedText"));
        var badge = new Border { Child = label }.Styled("BadgeBox");
        var back = tone == Tone.Normal ? "Muted" : tone.Key("") + "Soft";
        badge.SetResourceReference(Border.BackgroundProperty, back);
        badge.SetResourceReference(Border.BorderBrushProperty, tone == Tone.Normal ? "Line" : tone.Key("") + "Line");
        return badge;
    }

    /// <summary>A block across a card, with a line above it.</summary>
    public static Border Block(UIElement child, double vertical = 10)
    {
        var block = new Border { Child = child, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, vertical, 16, vertical) };
        block.SetResourceReference(Border.BorderBrushProperty, "Line");
        return block;
    }

    /// <summary>Two columns of cards with the window's usual gap.</summary>
    public static Grid Columns(UIElement left, UIElement right, GridLength? leftWidth = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = leftWidth ?? new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(left);
        grid.Children.Add(right.InColumn(2));
        return grid;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children)
        {
            stack.Children.Add(child);
        }

        return stack;
    }

    /// <summary>A list of sentences with a dot before each.</summary>
    public static StackPanel Bullets(IEnumerable<string> lines, double gap = 5)
    {
        var list = Stack();
        foreach (var line in lines)
        {
            var row = new DockPanel { Margin = new Thickness(0, list.Children.Count == 0 ? 0 : gap, 0, 0) };
            row.Children.Add(new TextBlock { Text = "•", Width = 14 }.Docked(Dock.Left));
            row.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
            list.Children.Add(row);
        }

        return list;
    }

    public static StackPanel Line(params UIElement[] children)
    {
        var line = Stack(children);
        line.Orientation = Orientation.Horizontal;
        return line;
    }

    /// <summary>Small text that starts with a stressed part.</summary>
    public static TextBlock Stressed(string stressed, string rest)
    {
        var text = Note();
        var first = new Run(stressed) { FontWeight = FontWeights.Medium };
        first.SetResourceReference(TextElement.ForegroundProperty, "Foreground");
        text.Inlines.Add(first);
        text.Inlines.Add(new Run(rest));
        return text;
    }

    /// <summary>The first lines of a page while the firmware cannot be used.</summary>
    public static StackPanel FirmwareNotice(Core.Models.StatusReport status)
    {
        var state = status.Firmware.State;
        if (state is null)
        {
            var why = status.Elevated ? status.Firmware.Error ?? "" : "The agent is running without Administrator rights, so it cannot read the firmware.";
            return Stack(new Border { Padding = new Thickness(16, 10, 16, 10), Child = Stack(Title("Temperatures and fan are unavailable"), Note(why).Placed(top: 2)) }.Styled("CardBox").Placed(bottom: 12));
        }

        if (state.IsVerifiedController)
        {
            return Stack();
        }

        var badge = Badge($"Unverified firmware {state.ControllerVersion}: changes are refused", Tone.Bad).Placed(bottom: 12);
        badge.HorizontalAlignment = HorizontalAlignment.Left;
        return Stack(badge);
    }
}

/// <summary>On or off. Like <see cref="Segmented"/>, a click only asks; the knob moves when <see cref="ToggleButton.IsChecked"/> is set.</summary>
internal sealed class Switch : CheckBox
{
    private FrameworkElement? _lit;
    private TranslateTransform? _knob;

    public event Action<bool>? Asked;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _lit = GetTemplateChild("Lit") as FrameworkElement;

        // The template's own one may be shared between switches.
        if (GetTemplateChild("Knob") is FrameworkElement knob)
        {
            knob.RenderTransform = _knob = new TranslateTransform();
        }

        Place(slides: false);
    }

    protected override void OnToggle() => Asked?.Invoke(IsChecked != true);

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        Place(slides: IsLoaded);
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        base.OnUnchecked(e);
        Place(slides: IsLoaded);
    }

    private void Place(bool slides)
    {
        if (_lit is null || _knob is null)
        {
            return;
        }

        var on = IsChecked == true;
        Motion.To(_knob, TranslateTransform.XProperty, on ? 17 : 0, slides ? 380 : 1, spring: slides);
        Motion.To(_lit, OpacityProperty, on ? 1 : 0, slides ? 300 : 1);
    }
}

/// <summary>A titled card: an icon, a title, something at the right, and its body.</summary>
internal sealed class Section : Border
{
    private readonly ContentControl _aside = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center };

    /// <param name="flush">The body reaches the card's edges, for rows with lines between them.</param>
    public Section(string glyph, string title, bool flush = false)
    {
        this.Styled("CardBox");
        this.Named(title);
        AsideText = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Small");
        _aside.Content = AsideText;
        var header = new DockPanel { Height = 32, Margin = new Thickness(16, 11, 16, 9) };
        header.Children.Add(Tile(glyph).Docked(Dock.Left));
        header.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }.Docked(Dock.Left).Placed(right: 12));
        _aside.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(_aside);
        Body = new StackPanel { Margin = flush ? default : new Thickness(16, 0, 16, 15) };
        var all = new DockPanel();
        all.Children.Add(header.Docked(Dock.Top));
        all.Children.Add(Body);
        Child = all;
    }

    public StackPanel Body { get; }

    public TextBlock AsideText { get; }

    public UIElement Aside
    {
        set => _aside.Content = value;
    }

    public void Say(string text, Tone tone = Tone.Normal)
    {
        AsideText.Text = text;
        AsideText.Colour(tone.Key("MutedText"));
    }

    internal static Border Tile(string glyph)
    {
        var icon = Ui.Glyph(glyph);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 9, 0), Child = icon };
        tile.SetResourceReference(Border.BackgroundProperty, "Muted");
        return tile;
    }
}

/// <summary>One setting: its name, what it does, and its control at the right.</summary>
internal sealed class Row : Border
{
    public Row(string title, string? hint, FrameworkElement? control = null, FrameworkElement? before = null)
    {
        BorderThickness = new Thickness(0, 1, 0, 0);
        Padding = new Thickness(16, 10, 16, 10);
        SetResourceReference(BorderBrushProperty, "Line");
        Heading = Ui.Title(title);
        Hint = Ui.Note().Placed(top: 2);
        Hint.Say(hint);
        Extra = Ui.Stack();
        var panel = new DockPanel();
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(control.Docked(Dock.Right).Placed(left: 12));
        }

        if (before is not null)
        {
            before.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(before.Docked(Dock.Left).Placed(right: 12));
        }

        var text = Ui.Stack(Heading, Hint, Extra);
        text.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(text);
        Child = panel;
    }

    public TextBlock Heading { get; }

    public TextBlock Hint { get; }

    /// <summary>More lines under the hint.</summary>
    public StackPanel Extra { get; }
}

/// <summary>A small figure with its name above and a detail below.</summary>
internal sealed class Figure : StackPanel
{
    private readonly TextBlock _label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Small");
    private readonly TextBlock _value = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Small");

    public Figure()
    {
        Margin = new Thickness(0, 0, 8, 0);
        Children.Add(_label);
        Children.Add(_value);
        Children.Add(_detail);
        _label.FontSize = _detail.FontSize = 11;
    }

    /// <summary>Every word in the main colour, for a card that is itself coloured.</summary>
    public Figure Plain()
    {
        _label.Colour("Foreground");
        _detail.Colour("Foreground");
        return this;
    }

    public Figure Show(SmallFigure figure)
    {
        _label.Text = figure.Label;
        _value.Text = figure.Value;
        _value.Colour(figure.Tone.Key("Foreground"));
        _detail.Say(figure.Detail);
        ToolTip = figure.Hint;
        return this;
    }
}

/// <summary>A section that folds away. Its header says what is inside, so it can stay closed.</summary>
internal sealed class Fold : Border
{
    private readonly TextBlock _chevron = Ui.Glyph("\uE70D", 10, "MutedText");
    private readonly TextBlock _summary = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Small");
    private readonly Button _header;

    public Fold(string glyph, string title)
    {
        this.Styled("CardBox");
        var content = new DockPanel();
        content.Children.Add(_chevron.Docked(Dock.Right).Placed(left: 10));
        content.Children.Add(Section.Tile(glyph).Docked(Dock.Left));
        content.Children.Add(Ui.Stack(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold }, _summary));
        _header = new Button { Content = content }.Styled("StripButton").Named(title);
        _header.Click += (_, _) => IsOpen = !IsOpen;
        Body = Ui.Stack();
        Child = Ui.Stack(_header, Body);
        IsOpen = false;
    }

    public event Action? Opened;

    public StackPanel Body { get; }

    public bool IsOpen
    {
        get => Body.Visibility == Visibility.Visible;
        set
        {
            Body.ShowIf(value);
            _chevron.Text = value ? "\uE70E" : "\uE70D";
            _header.Tag = value ? new CornerRadius(17, 17, 0, 0) : new CornerRadius(17);
            AutomationProperties.SetItemStatus(_header, value ? "Open" : "Closed");
            if (value)
            {
                Opened?.Invoke();
            }
        }
    }

    public void Say(string summary, Tone tone = Tone.Normal)
    {
        _summary.Text = summary;
        _summary.Colour(tone.Key("MutedText"));
        AutomationProperties.SetHelpText(_header, summary);
    }
}

/// <summary>One choice out of a list that can be long, such as the profiles. Like <see cref="Segmented"/>, setting the value says nothing.</summary>
internal sealed class Picker : ComboBox
{
    private bool _setting;

    public Picker(string name)
    {
        this.Styled("Picker");
        this.Named(name);
        TextSearch.SetTextPath(this, nameof(Choice.Label));
        SelectedValuePath = nameof(Choice.Value);
        SelectionChanged += (_, _) =>
        {
            if (!_setting && SelectedValue is string value)
            {
                Chosen?.Invoke(value);
            }
        };
    }

    public event Action<string>? Chosen;

    public void Show(IReadOnlyList<Choice> choices, string value)
    {
        _setting = true;
        if (ItemsSource is not IReadOnlyList<Choice> now || !now.SequenceEqual(choices))
        {
            ItemsSource = choices;
        }

        SelectedValue = value;
        _setting = false;
    }
}

/// <summary>A temperature with a button each way.</summary>
internal sealed class Stepper : Border
{
    private readonly TextBlock _text = new() { Width = 48, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium };
    private readonly Button _lower;
    private readonly Button _higher;
    private int _value;

    public Stepper(string name)
    {
        CornerRadius = new CornerRadius(13);
        Padding = new Thickness(4);
        SetResourceReference(BackgroundProperty, "Muted");
        this.Named(name);
        _lower = Ui.IconButton("\uE738", $"{name}: lower", () => Chosen?.Invoke(_value - 1), 24);
        _higher = Ui.IconButton("\uE710", $"{name}: higher", () => Chosen?.Invoke(_value + 1), 24);
        Child = Ui.Line(_lower, _text, _higher);
    }

    public event Action<int>? Chosen;

    public void Show(int value, int min, int max)
    {
        _value = value;
        _text.Text = $"{value} °C";
        _lower.IsEnabled = value > min;
        _higher.IsEnabled = value < max;
    }
}
