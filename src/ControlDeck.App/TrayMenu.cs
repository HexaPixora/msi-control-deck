using ControlDeck.Core.Panel;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>
/// The tray icon's menu: profile, mode and cooling, with a mark at what is set
/// now, and Free RAM. The settings are read each time it opens and never while it is closed.
/// </summary>
internal sealed class TrayMenu
{
    private readonly QuickControls _quick;
    private readonly Forms.ToolStripMenuItem _problem = new() { Enabled = false, Visible = false };
    private readonly Group _profile;
    private readonly Group _mode;
    private readonly Group _cooling;

    public TrayMenu(QuickControls quick, Action open, Action reload, Action exit)
    {
        _quick = quick;
        _profile = new Group("Profile", quick.SetProfile);
        _mode = new Group("Mode", quick.SetMode);
        _cooling = new Group("Cooling", quick.SetCooling);
        var first = new Forms.ToolStripMenuItem("Open Control Deck", null, (_, _) => open());
        first.Font = new System.Drawing.Font(first.Font, System.Drawing.FontStyle.Bold);
        Strip.Items.AddRange(
        [
            first,
            new Forms.ToolStripSeparator(),
            _problem, _profile.Item, _mode.Item, _cooling.Item,
            new Forms.ToolStripMenuItem("Free RAM", null, (_, _) => quick.FreeMemory()) { ToolTipText = "Trim process memory and clear the standby list. Nothing is closed." },
            new Forms.ToolStripSeparator(),

            // If the window ever stays blank, this starts its page again without quitting.
            new Forms.ToolStripMenuItem("Reload window", null, (_, _) => reload()),
            new Forms.ToolStripMenuItem("Exit", null, (_, _) => exit()),
        ]);
        Strip.Opening += (_, _) =>
        {
            Strip.Renderer = new MenuLook(TitleBar.IsDark(quick.Settings.Theme));
            Show();
            _ = quick.ReadAsync();
        };
        quick.Read += Show;
        Show();
    }

    public Forms.ContextMenuStrip Strip { get; } = new();

    private void Show()
    {
        var settings = _quick.Settings;
        var status = _quick.Problem is null ? _quick.Status : null;
        var keys = settings.Shortcuts.Where(a => a.Keys is not null).ToDictionary(a => a.Id, a => a.Keys!.ToString());
        _profile.Show(
            [.. settings.Profiles.Select(p => (new Choice(p.Id, p.Name, PanelChoices.Describe(p)), keys.GetValueOrDefault(ShortcutAction.ForProfile(p.Id))))],
            status is null ? null : settings.Profiles.FirstOrDefault(p => PanelChoices.IsActive(p, status))?.Id);
        _mode.Show([.. PanelChoices.Modes.Select(m => (m, (string?)null))], status is null ? null : PanelChoices.CurrentMode(status));
        _cooling.Show(
            [.. PanelChoices.Coolings.Select(c => (c, c.Value == "max" ? keys.GetValueOrDefault(ShortcutAction.FullFan) : null))],
            status is null ? null : PanelChoices.CurrentCooling(status));

        var ready = status?.Firmware.State is not null;
        _profile.Item.Enabled = _mode.Item.Enabled = _cooling.Item.Enabled = ready;
        _problem.Visible = _quick.Problem is not null || (status is not null && !ready);
        _problem.Text = _quick.Problem is not null ? "The background service is not answering" : "The laptop's settings could not be read";
    }

    /// <summary>One line of the menu with its choices beside it, such as "Mode: Balanced".</summary>
    private sealed class Group(string name, Action<string> chosen)
    {
        private IReadOnlyList<(Choice, string?)> _shown = [];

        public Forms.ToolStripMenuItem Item { get; } = new(name);

        public void Show(IReadOnlyList<(Choice Choice, string? Keys)> choices, string? now)
        {
            if (!_shown.SequenceEqual(choices))
            {
                _shown = choices;
                Item.DropDownItems.Clear();
                foreach (var (choice, keys) in choices)
                {
                    // A single & would underline the next letter of a profile's name.
                    Item.DropDownItems.Add(new Forms.ToolStripMenuItem(choice.Label.Replace("&", "&&"), null, (_, _) => chosen(choice.Value))
                    {
                        Tag = choice.Value,
                        ToolTipText = choice.Hint,
                        ShortcutKeyDisplayString = keys,
                    });
                }
            }

            foreach (Forms.ToolStripMenuItem item in Item.DropDownItems)
            {
                item.Checked = now is not null && (string?)item.Tag == now;
            }

            var label = choices.FirstOrDefault(c => c.Choice.Value == now).Choice?.Label;
            Item.Text = label is null ? name : $"{name}: {label.Replace("&", "&&")}";
        }
    }
}
