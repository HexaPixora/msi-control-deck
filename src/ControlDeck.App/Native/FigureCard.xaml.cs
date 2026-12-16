using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>A small card with one large figure, a bar and a line under it.</summary>
public partial class FigureCard : UserControl
{
    private Action? _action;
    private Action? _more;
    private Waves? _waves;

    public FigureCard() => InitializeComponent();

    public string Glyph
    {
        get => Symbol.Text;
        set => Symbol.Text = value;
    }

    public string Heading
    {
        get => Title.Text;
        set
        {
            Title.Text = value;
            AutomationProperties.SetName(Bar, value);
        }
    }

    /// <summary>The card itself fills up like a glass, in place of the bar.</summary>
    public bool IsGlass
    {
        set
        {
            if (value && _waves is null)
            {
                _waves = new Waves { Radius = 16 };
                var content = (UIElement)Box.Child;
                Box.Child = null;
                Box.Child = new Grid { Children = { _waves, content } };
                Bar.Visibility = Visibility.Hidden;

                // Grey words would drown in the colour.
                Rest.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Foreground");
                Detail.SetResourceReference(TextBlock.ForegroundProperty, "Foreground");
            }
        }
    }

    internal bool ActionEnabled
    {
        set => ActionButton.IsEnabled = value;
    }

    internal void Show(CardFigures figures)
    {
        Value.Text = figures.Value;
        Rest.Text = " " + figures.Rest;
        Bar.Value = Math.Clamp(figures.Percent, 0, 100);
        Bar.SetResourceReference(ForegroundProperty, Key(figures.Tone, "Brand"));
        if (_waves is not null)
        {
            _waves.Key = Key(figures.Tone, "Ok");
            _waves.Show(figures.Percent);
        }

        Detail.Text = figures.Detail;
        Detail.ToolTip = figures.Detail;
    }

    internal void ShowBadge((string Label, Tone Tone)? badge)
    {
        Badge.Visibility = badge is null ? Visibility.Collapsed : Visibility.Visible;
        if (badge is not { } shown)
        {
            return;
        }

        var key = Key(shown.Tone, "Ok");
        BadgeText.Text = shown.Label;
        BadgeText.SetResourceReference(TextBlock.ForegroundProperty, key);
        Badge.SetResourceReference(Border.BackgroundProperty, key + "Soft");
        Badge.SetResourceReference(Border.BorderBrushProperty, key + "Line");
    }

    internal void ShowAction(string text, string hint, Action run)
    {
        ActionButton.Content = text;
        ActionButton.ToolTip = hint;
        ActionButton.Visibility = Visibility.Visible;
        _action = run;
    }

    internal void ShowMore(string label, Action open)
    {
        MoreButton.ToolTip = label;
        MoreButton.Visibility = Visibility.Visible;
        AutomationProperties.SetName(MoreButton, label);
        _more = open;
    }

    private static string Key(Tone tone, string normal) => tone switch { Tone.Ok => "Ok", Tone.Warn => "Warn", Tone.Bad => "Bad", _ => normal };

    private void OnAction(object sender, RoutedEventArgs e) => _action?.Invoke();

    private void OnMore(object sender, RoutedEventArgs e) => _more?.Invoke();
}
