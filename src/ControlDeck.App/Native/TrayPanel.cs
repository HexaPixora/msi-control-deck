using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Panel;
using Forms = System.Windows.Forms;

namespace ControlDeck.App.Native;

/// <summary>
/// What a right-click on the tray icon opens: profile, mode and cooling with a
/// mark at what is set now, Free RAM, and the way to the window and out. The
/// settings are read each time it opens and never while it is closed. It goes
/// away with a click elsewhere or Esc.
/// </summary>
internal sealed class TrayPanel : GlassWindow
{
    private const double Wide = 324;

    private readonly QuickControls _quick;
    private readonly Run _cpu = new("—");
    private readonly Run _gpu = new("—");
    private readonly Run _fan = new("—");
    private readonly TextBlock _problem = Ui.Note(colour: "Warn");
    private readonly StackPanel _choices;
    private readonly Segmented _profile = new();
    private readonly StackPanel _own = Ui.Stack();
    private readonly Segmented _mode = new();
    private readonly Segmented _cooling = new();
    private readonly Button _open;
    private long _hiddenAt;

    public TrayPanel(QuickControls quick, Action open, Action reload, Action exit)
        : base(quiet: false)
    {
        _quick = quick;
        Title = Updater.AppName;
        _open = Ui.Button("Open", () => Leave(open), "PrimaryButton", "Opens the window");
        _open.VerticalAlignment = VerticalAlignment.Center;

        var readings = new TextBlock { FontSize = 12 };
        readings.Colour("MutedText");
        readings.Inlines.Add(_cpu);
        readings.Inlines.Add(new Run("  ·  "));
        readings.Inlines.Add(_gpu);
        readings.Inlines.Add(new Run("  ·  "));
        readings.Inlines.Add(_fan);
        var name = Ui.Stack(new TextBlock { Text = Updater.AppName, FontSize = 14, FontWeight = FontWeights.SemiBold }, readings);
        name.VerticalAlignment = VerticalAlignment.Center;
        var head = new DockPanel();
        head.Children.Add(new DeckMark { Width = 34, Height = 34, HasDisc = true }.Docked(Dock.Left).Placed(right: 11));
        head.Children.Add(_open.Docked(Dock.Right).Placed(left: 10));
        head.Children.Add(name);

        _mode.Offer("Mode", PanelChoices.Modes);
        _cooling.Offer("Cooling", PanelChoices.Coolings);
        _profile.Chosen += quick.SetProfile;
        _mode.Chosen += quick.SetMode;
        _cooling.Chosen += quick.SetCooling;
        _choices = Ui.Stack(
            Label("Profile"), _profile, _own,
            Label("Mode").Placed(top: 12, bottom: 6), _mode,
            Label("Cooling").Placed(top: 12, bottom: 6), _cooling);

        var line = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 7) }.In("Line");
        Pane.Children.Add(new StackPanel
        {
            Width = Wide,
            Margin = new Thickness(0, 15, 0, 8),
            Children =
            {
                head.Placed(16, 0, 16, 14),
                _problem.Placed(16, 0, 16, 10),
                _choices.Placed(16, 0, 16),
                line,
                Entry("", "Free RAM", "Trim process memory and clear the standby list. Nothing is closed.", quick.FreeMemory),

                // If the window ever stays blank, this starts its page again without quitting.
                Entry("", "Reload window", null, reload),
                Entry("", "Exit", "Closes the app. The fan, the charge limit and the mode stay as they are.", exit),
            },
        });

        quick.Read += Show;
        quick.Changed += () =>
        {
            if (IsVisible)
            {
                _ = quick.ReadAsync();
            }
        };
        Deactivated += (_, _) => Leave(null);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Leave(null);
            }
        };
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    /// <summary>Opens beside the tray icon, or closes when it is open.</summary>
    public void Toggle()
    {
        // The click on the icon has already closed it by taking the focus.
        if (IsVisible || Environment.TickCount64 - _hiddenAt < 250)
        {
            Leave(null);
            return;
        }

        OpenAt(Forms.Control.MousePosition);
        Activate();
        _open.Focus();
    }

    internal void OpenAt(System.Drawing.Point pointer)
    {
        _ = _quick.ReadAsync();
        Show();
        Opacity = 0;
        base.Show();
        UpdateLayout();
        Place(pointer);
        Motion.Panel = Moves;
        Enter(0, 14);
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        return label;
    }

    private Button Entry(string glyph, string text, string? hint, Action run)
    {
        var entry = new Button
        {
            Content = Ui.Line(Ui.Glyph(glyph, 14, "MutedText").Placed(right: 12), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(8, 0, 8, 0),
            Tag = new CornerRadius(10),
            ToolTip = hint,
        }.Styled("StripButton").Named(text);
        entry.Click += (_, _) => Leave(run);
        return entry;
    }

    /// <summary>Above the pointer where there is room, and always whole on the screen the tray is on.</summary>
    private void Place(System.Drawing.Point pointer)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var area = Forms.Screen.FromPoint(pointer).WorkingArea;
        var (x, y) = (pointer.X / dpi.DpiScaleX, pointer.Y / dpi.DpiScaleY);
        var (left, top, right, bottom) = (area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY, area.Right / dpi.DpiScaleX, area.Bottom / dpi.DpiScaleY);
        const double gap = 12 - Room;
        Left = Math.Clamp(x - (ActualWidth / 2), left + gap, Math.Max(left + gap, right - ActualWidth - gap));
        Top = Math.Clamp(y - ActualHeight + Room, top + gap, Math.Max(top + gap, bottom - ActualHeight - gap));
    }

    private void Leave(Action? run)
    {
        if (IsVisible)
        {
            _hiddenAt = Environment.TickCount64;
            Motion.Panel = false;
            Hide();
        }

        run?.Invoke();
    }

    private new void Show()
    {
        var settings = _quick.Settings;
        var status = _quick.Problem is null ? _quick.Status : null;
        var state = status?.Firmware.State;
        Dress(settings, _quick.Status is { } last ? PanelChoices.CurrentMode(last) : null);
        _cpu.Text = $"CPU {PanelText.Number(state?.CpuTemperatureC, 0)}°";
        _gpu.Text = $"GPU {PanelText.Number(state?.GpuTemperatureC, 0)}°";
        _fan.Text = $"{PanelText.Number(state?.FanRpm, 0)} rpm";
        _problem.Say(_quick.Problem is not null ? "The background service is not answering."
            : status is not null && state is null ? "The laptop's settings could not be read." : null);

        var keys = settings.Shortcuts.Where(a => a.Keys is not null).ToDictionary(a => a.Id, a => a.Keys!.ToString());
        string Hint(string hint, string? shortcut) => shortcut is null ? hint : $"{hint}\n{shortcut}";
        _profile.Offer("Profile", [.. GameProfile.BuiltIn.Select(p => new Choice(p.Id, p.Name, Hint(PanelChoices.Describe(p), keys.GetValueOrDefault(ShortcutAction.ForProfile(p.Id)))))]);
        _cooling.Offer("Cooling", [.. PanelChoices.Coolings.Select(c => c.Value == "max" ? c with { Hint = Hint(c.Hint, keys.GetValueOrDefault(ShortcutAction.FullFan)) } : c)]);
        var active = status is null ? null : settings.Profiles.FirstOrDefault(p => PanelChoices.IsActive(p, status))?.Id;
        _profile.Value = active;
        _mode.Value = status is null ? null : PanelChoices.CurrentMode(status);
        _cooling.Value = status is null ? null : PanelChoices.CurrentCooling(status);
        _choices.IsEnabled = state is not null;
        _choices.Opacity = state is null ? 0.5 : 1;

        _own.Children.Clear();
        foreach (var profile in settings.CustomProfiles)
        {
            _own.Children.Add(Own(profile, profile.Id == active, keys.GetValueOrDefault(ShortcutAction.ForProfile(profile.Id))));
        }
    }

    /// <summary>One of the user's own profiles, under the three built in.</summary>
    private Button Own(GameProfile profile, bool active, string? keys)
    {
        var content = new DockPanel();
        content.Children.Add(Ui.Glyph(ProfileLook.Glyph(profile.Id), 13, active ? "Brand" : "MutedText").Docked(Dock.Left).Placed(right: 11));
        if (active)
        {
            content.Children.Add(Ui.Glyph("", 12, "Brand").Docked(Dock.Right));
        }
        else if (keys is not null)
        {
            var shortcut = Ui.Note(keys).Docked(Dock.Right);
            shortcut.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(shortcut);
        }

        content.Children.Add(new TextBlock { Text = profile.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal });
        var entry = new Button { Content = content, Padding = new Thickness(11, 7, 11, 7), Margin = new Thickness(0, 3, 0, 0), Tag = new CornerRadius(10), ToolTip = PanelChoices.Describe(profile) }
            .Styled("StripButton").Named(profile.Name);
        AutomationProperties.SetItemStatus(entry, active ? "Active" : "");
        entry.Click += (_, _) => _quick.SetProfile(profile.Id);
        return entry;
    }
}
