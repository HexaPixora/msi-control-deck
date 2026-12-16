using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// The profiles at the top of the window: the three the app comes with, and a
/// button that opens all of them with what each one sets.
/// </summary>
internal sealed class ProfileBar : Border
{
    private readonly NativeWindow _deck;
    private readonly ContentControl _host;
    private readonly Segmented _row = new(profiles: true);
    private readonly Button _more;
    private readonly TextBlock _moreGlyph = Ui.Glyph("").Placed(right: 7);
    private readonly TextBlock _moreText = new() { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly RotateTransform _chevron = new(0, 4.5, 4.5);
    private StatusReport? _status;
    private GameProfile? _active;
    private bool _busy;

    /// <param name="host">Where the opened list goes, over the page.</param>
    public ProfileBar(NativeWindow deck, ContentControl host)
    {
        (_deck, _host) = (deck, host);
        this.Styled("CardBox");
        CornerRadius = new CornerRadius(15);
        Height = 42;
        Padding = new Thickness(3);
        Glass.SetIsCard(this, false);
        var chevron = Ui.Glyph("", 9).Placed(left: 8);
        chevron.RenderTransform = _chevron;
        _more = new Button { Height = 34, Padding = new Thickness(11, 0, 11, 0), FontSize = 13, ToolTip = "All profiles and what they set", Content = Ui.Line(_moreGlyph, _moreText, chevron) }.Styled("PlainButton");
        _more.Click += (_, _) => Open(!IsOpen);
        _row.Chosen += Apply;
        var line = new Border { Width = 1, Margin = new Thickness(5, 7, 5, 7) };
        line.SetResourceReference(BackgroundProperty, "Line");
        Child = Ui.Line(_row, line, _more);
    }

    public bool IsOpen => _host.IsVisible;

    /// <summary>Shows which profile is set now, from the laptop's own answer.</summary>
    public void Show(StatusReport? status)
    {
        _status = status;
        _row.Offer("Profile", [.. GameProfile.BuiltIn.Select(p => new Choice(p.Id, p.Name, PanelChoices.Describe(p)))], "ProfileSegment", equal: false, glyph: c => ProfileLook.Glyph(c.Value));
        _active = status is null ? null : _deck.Settings.Profiles.FirstOrDefault(p => PanelChoices.IsActive(p, status));
        _row.Value = _active?.Id;

        // One of the user's own, or settings that are no profile: the button says so.
        var own = _active is null || GameProfile.BuiltIn.All(p => p.Id != _active.Id);
        _moreText.Text = !own ? "All" : _active?.Name ?? "Own settings";
        _moreGlyph.ShowIf(own);
        _moreGlyph.Text = _active is null ? "" : ProfileLook.Glyph(_active.Id);
        _more.Named($"All profiles. Now: {_active?.Name ?? "own settings"}");
        if (own)
        {
            _more.SetResourceReference(Control.ForegroundProperty, "Foreground");
        }
        else
        {
            _more.SetResourceReference(Control.ForegroundProperty, "MutedText");
        }

        if (IsOpen)
        {
            _host.Content = List();
        }
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _row.IsEnabled = !busy;
    }

    public void Open(bool open)
    {
        if (open == IsOpen)
        {
            return;
        }

        AutomationProperties.SetItemStatus(_more, open ? "Open" : "Closed");
        Motion.To(_chevron, RotateTransform.AngleProperty, open ? 180 : 0, 300);
        if (open)
        {
            _host.Content = List();
            Motion.Enter(_host, -10);
        }
        else
        {
            _host.ShowIf(false);
            _host.Content = null;
        }
    }

    /// <summary>A click beside the open list closes it.</summary>
    public bool Holds(DependencyObject? element)
    {
        for (; element is not null; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element == _host || element == _more)
            {
                return true;
            }
        }

        return false;
    }

    private Border List()
    {
        var list = Ui.Stack(new TextBlock { Text = "Profiles", FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 7, 10, 5) });
        ((TextBlock)list.Children[0]).Colour("MutedText");
        foreach (var profile in _deck.Settings.Profiles)
        {
            list.Children.Add(Entry(profile));
        }

        var now = Now();
        var save = Ui.Button("Save as profile", () => Leave(() => _deck.NewProfile(now)), _active is null ? "PrimaryButton" : "OutlineButton", "Keep the settings of now under a name", "");
        save.IsEnabled = _active is null && now is not null && _deck.Settings.CustomProfiles.Count() < PanelSettings.MaxCustomProfiles;
        save.Height = 34;
        var edit = Ui.Button("Edit profiles", () => Leave(() => _deck.OpenSettings("profiles")), glyph: "").Placed(left: 8);
        edit.Height = 34;
        var foot = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(-6, 6, -6, 0),
            Padding = new Thickness(16, 11, 16, 8),
            Child = Ui.Stack(Ui.Note(_active is { } active ? $"{active.Name} is active" : now is null ? "" : $"Now: {PanelChoices.Describe(now)}"), Ui.Line(save, edit).Placed(top: 9)),
        };
        foot.SetResourceReference(BorderBrushProperty, "Line");
        list.Children.Add(foot);
        return new Border { Width = 352, Padding = new Thickness(6), Child = list }.Styled("PanelBox").Named("All profiles");
    }

    private Button Entry(GameProfile profile)
    {
        var active = profile.Id == _active?.Id;
        var content = new DockPanel();
        content.Children.Add(ProfileLook.Tile(profile.Id).Docked(Dock.Left).Placed(right: 12));
        if (active)
        {
            content.Children.Add(Ui.Glyph("", 14, "Brand").Docked(Dock.Right).Placed(left: 8));
        }

        var about = Ui.Note(PanelChoices.Describe(profile));
        about.FontSize = 11;
        content.Children.Add(Ui.Stack(Ui.Title(profile.Name), about));
        var entry = new Button { Content = content, Padding = new Thickness(9, 8, 12, 8), Tag = new CornerRadius(13) }.Styled("StripButton").Named(profile.Name);
        if (active)
        {
            entry.SetResourceReference(Control.BackgroundProperty, "BrandSoft");
        }

        entry.Click += (_, _) =>
        {
            if (!_busy)
            {
                Leave(() => Apply(profile.Id));
            }
        };
        return entry;
    }

    /// <summary>The settings of now, as a profile without a name; null while they are not known.</summary>
    private GameProfile? Now() =>
        _status is { } status && PanelChoices.CurrentMode(status) is { } mode && PanelChoices.CurrentCooling(status) is { } cooling
            ? new GameProfile("", "", mode, cooling, PanelChoices.CurrentCpu(status))
            : null;

    private void Leave(Action then)
    {
        Open(false);
        then();
    }

    private void Apply(string id) => _deck.ApplyProfile(id);
}

/// <summary>The icon and the colour of a profile, the same everywhere.</summary>
internal static class ProfileLook
{
    public static string Glyph(string id) => id switch { "performance" => "", "balanced" => "", "quiet" => "", _ => "" };

    public static Border Tile(string id)
    {
        var colour = Palette.Contrast is not null ? (Color?)null : id switch
        {
            "performance" => Color.FromRgb(255, 138, 84),
            "balanced" => Color.FromRgb(57, 201, 234),
            "quiet" => Color.FromRgb(168, 146, 255),
            _ => Color.FromRgb(120, 214, 160),
        };
        var icon = Ui.Glyph(Glyph(id), 15, "Foreground");
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(11), Child = icon };
        if (colour is { } own)
        {
            tile.Background = new SolidColorBrush(own) { Opacity = 0.26 };
        }
        else
        {
            tile.SetResourceReference(Border.BackgroundProperty, "Muted");
        }

        return tile;
    }
}
