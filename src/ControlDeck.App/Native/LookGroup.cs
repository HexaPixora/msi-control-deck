using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>Settings > UI Controls: how the window looks and moves.</summary>
internal sealed class LookGroup : SettingsGroup
{
    private readonly Dictionary<string, RadioButton> _themes = [];
    private readonly Dictionary<string, RadioButton> _tints = [];
    private readonly StackPanel _dots = Ui.Line();
    private readonly Segmented _strength = new() { Width = 236 };
    private readonly Segmented _glass = new() { Width = 236 };
    private readonly Row _own;
    private readonly List<(CheckBox Box, Func<PanelSettings, bool> Value)> _switches = [];
    private bool _showing;

    public LookGroup(NativeWindow deck)
        : base(deck)
    {
        var theme = new Section("\uE790", "Theme");
        var pictures = new UniformGrid { Rows = 1, Margin = new Thickness(-5, 0, -5, 0) };
        foreach (var (value, label) in new[] { ("dark", "Dark"), ("light", "Light"), ("system", "System") })
        {
            var choice = new RadioButton
            {
                GroupName = "Theme",
                Margin = new Thickness(5, 0, 5, 0),
                Content = Ui.Stack(new ThemePicture(value).Placed(bottom: 6), new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center }),
                ToolTip = value == "system" ? "The same as Windows" : null,
            }.Styled("PictureChoice").Named($"Theme: {label}");
            choice.Checked += (_, _) => Ask(() => deck.ChangeSettings(s => SettingsEdit.Set(s, value, "theme")));
            _themes[value] = choice;
            pictures.Children.Add(choice);
        }

        theme.Body.Children.Add(pictures);

        var motion = new Section("\uE768", "Motion", flush: true);
        Switch(motion, "Moving background", "The colour drifts slowly. It rests in games, on battery and while the window is covered.", s => s.Look.Background, "look", "background");
        Switch(motion, "Moving buttons and pages", "Choices slide, cards rise and numbers count.", s => s.Look.Motion, "look", "motion");
        Switch(motion, "Light under the mouse", "Cards catch light where you point.", s => s.Look.Light, "look", "light");

        var colour = new Section("\uE771", "Colour", flush: true);
        _strength.Offer("Strength", LookSettings.Strengths);
        _strength.Chosen += value => Set(value, "look", "strength");
        colour.Body.Children.Add(new Row("Strength", null, _strength));
        Switch(colour, "Colour follows the mode", "Warm for Extreme, blue for Balanced, violet for Super Battery.", s => s.Look.FollowMode, "look", "followMode");
        foreach (var tint in LiquidTint.Choices)
        {
            var look = LiquidTint.Of(tint.Value);
            var dot = new RadioButton
            {
                GroupName = "Tint",
                ToolTip = tint.Label,
                Margin = new Thickness(_dots.Children.Count == 0 ? 0 : 5, 0, 0, 0),
                Background = new LinearGradientBrush(Palette.ColourOf(look.First), Palette.ColourOf(look.Second), 45),
            }.Styled("ColourDot").Named($"Own colour: {tint.Label}");
            dot.Checked += (_, _) => Ask(() => Set(tint.Value, "look", "tint"));
            _tints[tint.Value] = dot;
            _dots.Children.Add(dot);
        }

        _own = new Row("Own colour", "Switch off the line above to choose one.", _dots);
        colour.Body.Children.Add(_own);
        Switch(colour, "Windows accent colour", "Buttons, switches and links in the colour you chose in Windows. The graphs keep their own.", s => s.WindowsAccent, "windowsAccent");

        var glass = new Section("\uE81E", "Glass and layout", flush: true);
        _glass.Offer("Glass", LookSettings.Glasses);
        _glass.Chosen += value => Set(value, "look", "glass");
        glass.Body.Children.Add(new Row("Glass", "Solid is the easiest to read.", _glass));
        Switch(glass, "Show memory on Home", "The memory card and the Free RAM button.", s => s.ShowMemory, "showMemory");
        glass.Body.Children.Add(new Row("Start again", "Everything on this page as it was at first.", Ui.Button("Reset the look", Reset, glyph: "\uE7A7")));

        Content = Ui.Columns(Ui.Stack(theme, motion.Placed(top: 12)), Ui.Stack(colour, glass.Placed(top: 12)));
    }

    public override void Show(StatusReport? status)
    {
        var settings = Deck.Settings;
        var look = settings.Look;
        _showing = true;
        foreach (var (value, choice) in _themes)
        {
            choice.IsChecked = value == settings.Theme;
        }

        foreach (var (value, dot) in _tints)
        {
            dot.IsChecked = !look.FollowMode && value == look.Tint;
        }

        _showing = false;
        _strength.Value = look.Strength;
        _glass.Value = look.Glass;
        _dots.IsEnabled = !look.FollowMode;
        _dots.Opacity = look.FollowMode ? 0.4 : 1;
        _own.Hint.Text = look.FollowMode ? "Switch off the line above to choose one." : PanelChoices.Label(LiquidTint.Choices, look.Tint);
        foreach (var (box, value) in _switches)
        {
            box.IsChecked = value(settings);
        }
    }

    private void Switch(Section section, string title, string hint, Func<PanelSettings, bool> value, params string[] path)
    {
        var box = Ui.Switch(title, on => Set(on, path));
        _switches.Add((box, value));
        section.Body.Children.Add(new Row(title, hint, box));
    }

    private void Set(JsonNode? value, params string[] path) => Deck.ChangeSettings(s => SettingsEdit.Set(s, value, path));

    /// <summary>The user chose, not <see cref="Show"/>.</summary>
    private void Ask(Action change)
    {
        if (!_showing)
        {
            change();
        }
    }

    private void Reset()
    {
        if (Deck.ChangeSettings(SettingsEdit.ResetLook))
        {
            Deck.Notify("The look is back to how it was at first", warn: false);
        }
    }
}

/// <summary>The window in small, in one theme or in both.</summary>
internal sealed class ThemePicture(string theme) : FrameworkElement
{
    private const double Wide = 150;
    private const double High = 84;

    private static readonly DependencyProperty LineProperty =
        DependencyProperty.Register("Line", typeof(Brush), typeof(ThemePicture), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override Size MeasureOverride(Size space)
    {
        SetResourceReference(LineProperty, "Brand");
        var width = double.IsInfinity(space.Width) ? Wide : space.Width;
        return new Size(width, width * High / Wide);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(ActualWidth / Wide, ActualHeight / High));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, Wide, High), 10, 10));
        Draw(dc, dark: theme != "light");
        if (theme == "system")
        {
            dc.PushClip(Geometry.Parse("M88 0H150V84H62Z"));
            Draw(dc, dark: false);
            dc.Pop();
        }

        dc.Pop();
        dc.Pop();
    }

    private void Draw(DrawingContext dc, bool dark)
    {
        var colours = DeckColours.For(dark);
        var tint = LiquidTint.Of("blue");
        dc.DrawRectangle(Brush(colours["Background"]), null, new Rect(0, 0, Wide, High));
        dc.PushOpacity(0.45);
        dc.DrawEllipse(Brush(tint.First), null, new Point(34, 10), 46, 46);
        dc.DrawEllipse(Brush(tint.Second), null, new Point(128, 74), 44, 44);
        dc.Pop();
        var card = Brush(dark ? new Rgb(255, 255, 255, 0x21) : new Rgb(255, 255, 255, 0xBF));
        foreach (var (x, y, w, h, r) in new[] { (8d, 10d, 28d, 64d, 6d), (42, 10, 100, 18, 5), (42, 33, 62, 41, 5), (109, 33, 33, 41, 5) })
        {
            dc.DrawRoundedRectangle(card, null, new Rect(x, y, w, h), r, r);
        }

        var text = new Pen(Brush(dark ? new Rgb(255, 255, 255, 0x80) : new Rgb(20, 30, 60, 0x73)), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        foreach (var (x, y, w) in new[] { (14d, 20d, 16d), (14, 29, 12), (14, 38, 14), (48, 19, 26) })
        {
            dc.DrawLine(text, new Point(x, y), new Point(x + w, y));
        }

        dc.DrawGeometry(null, new Pen((Brush?)GetValue(LineProperty), 2.5) { LineJoin = PenLineJoin.Round }, Geometry.Parse("M48 64l12-14 10 7 14-16 14 12"));
    }

    private static SolidColorBrush Brush(Rgb colour) => new(Palette.ColourOf(colour));
}
