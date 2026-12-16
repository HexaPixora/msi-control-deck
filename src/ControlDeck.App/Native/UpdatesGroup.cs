using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ControlDeck.Core.Models;
using ControlDeck.Core.Updates;

namespace ControlDeck.App.Native;

/// <summary>The newest version and what it changes, what is planned, and what earlier versions changed.</summary>
internal sealed class UpdatesGroup : SettingsGroup
{
    private readonly Row _row;
    private readonly Button _button;
    private readonly ProgressBar _bar = new ProgressBar { Maximum = 1 }.Named("Download").Placed(top: 8);
    private readonly Border _changes = Ui.Block(Ui.Stack(), 12);
    private readonly TextBlock _note = Ui.Note();
    private readonly Border _noteBlock;
    private string? _shown;

    public UpdatesGroup(NativeWindow deck)
        : base(deck)
    {
        var updates = deck.Updates;
        _button = Ui.Button("Check", () => _ = updates.Available ? updates.InstallAsync() : updates.CheckAsync(byHand: true));
        _row = new Row($"Version {Updates.Current}", "", _button);
        _row.Extra.Children.Add(_bar);
        AutomationProperties.SetLiveSetting(_row.Hint, AutomationLiveSetting.Polite);
        _noteBlock = Ui.Block(_note, 8);
        var section = new Section("", "Updates", flush: true);
        section.Body.Children.Add(_row);
        section.Body.Children.Add(_changes);
        section.Body.Children.Add(_noteBlock);
        Content = WhatsNew.Next.Count > 0 ? Ui.Stack(section, Planned().Placed(top: 12), History().Placed(top: 12)) : Ui.Stack(section, History().Placed(top: 12));
        updates.Changed += () => Show(null);
        Show(null);
    }

    public override void Show(StatusReport? status)
    {
        var updates = Deck.Updates;
        _row.Hint.Say(updates.Line);
        _bar.ShowIf(updates.Progress is not null);
        _bar.Value = updates.Progress ?? 0;
        _button.Content = updates.Available ? "Update now" : "Check";
        _button.Named((string)_button.Content);
        _button.IsEnabled = !updates.IsBusy && updates.CanAsk;
        _note.Text = updates.Note ?? (updates.Available ? "Windows will ask for approval once. The window closes during the update and reopens by itself." : "");
        _noteBlock.ShowIf(_note.Text.Length > 0);

        if (updates.Newer != _shown)
        {
            _shown = updates.Newer;
            _changes.Child = Ui.Stack(Ui.Title($"What's new in {_shown}").Placed(bottom: 6), Ui.Bullets(updates.NewerChanges));
        }

        _changes.ShowIf(updates.NewerChanges.Count > 0);
    }

    private static Section Planned()
    {
        var planned = new Section("", "Coming next");
        planned.Say("Planned, and can still change");
        planned.Body.Children.Add(Ui.Bullets(WhatsNew.Next));
        return planned;
    }

    private static Fold History()
    {
        var history = new Fold("", "Version history");
        var versions = WhatsNew.Until(Updates.Current);
        history.Say(versions.Count > 0 ? $"What each version changed, back to {versions[^1].Version}" : "Nothing to show");
        history.Opened += () =>
        {
            if (history.Body.Children.Count == 0)
            {
                foreach (var version in versions)
                {
                    history.Body.Children.Add(Ui.Block(WhatsNewCard.Notes(version, version.Version == Updates.Current), 12));
                }
            }
        };
        return history;
    }
}

/// <summary>What an update changed, over the window the first time the new version is opened.</summary>
internal sealed class WhatsNewCard : Border
{
    public WhatsNewCard(IReadOnlyList<VersionNotes> versions)
    {
        SetResourceReference(BackgroundProperty, "Veil");
        var close = Ui.Button("Got it", () => Closed?.Invoke(false), "PrimaryButton");
        close.IsDefault = true;
        close.MinWidth = 84;
        var all = Ui.Button("All versions", () => Closed?.Invoke(true), "PlainButton");
        var buttons = Ui.Line(all, close.Placed(left: 8));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;

        var title = new TextBlock { Text = versions.Count == 1 ? $"What's new in {versions[0].Version}" : "What's new", FontSize = 18, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var changes = Ui.Stack();
        foreach (var version in versions)
        {
            changes.Children.Add(versions.Count == 1 ? Ui.Bullets(version.Changes, 8) : Notes(version, false).Placed(bottom: 16));
        }

        var content = new DockPanel();
        content.Children.Add(Ui.Stack(title, Ui.Note($"{Updater.AppName} was updated.").Placed(top: 2, bottom: 16)).Docked(Dock.Top));
        content.Children.Add(buttons.Docked(Dock.Bottom).Placed(top: 20));
        content.Children.Add(new ScrollViewer { Content = changes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var card = new Border
        {
            Child = content,
            Width = 480,
            MaxHeight = 520,
            Padding = new Thickness(24, 20, 24, 20),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        }.Styled("PanelBox").Named("What's new");
        Child = card;
        Loaded += (_, _) => close.Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Closed?.Invoke(false);
            }
        };
    }

    /// <summary>The user is done; true when they want to see every version.</summary>
    public event Action<bool>? Closed;

    /// <summary>One version: its number, its day and its changes.</summary>
    internal static StackPanel Notes(VersionNotes version, bool installed)
    {
        var head = new DockPanel { LastChildFill = false };
        head.Children.Add(Ui.Title(version.Version));
        head.Children.Add(Ui.Note(string.Join(" · ", new[] { version.Day, installed ? "installed" : null }.OfType<string>())).Docked(Dock.Right));
        return Ui.Stack(head, Ui.Bullets(version.Changes).Placed(top: 6));
    }
}
