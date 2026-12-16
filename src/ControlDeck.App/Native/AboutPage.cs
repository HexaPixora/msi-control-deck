using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>What the app is, which version, and who made it.</summary>
internal sealed class AboutPage : UserControl, IDeckPage
{
    private const string Company = "https://hexapixora.com";

    private readonly NativeWindow _deck;
    private readonly ContentControl _state = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _check;
    private readonly TextBlock _service = Value();
    private readonly TextBlock _laptop = Value();

    public AboutPage(NativeWindow deck)
    {
        _deck = deck;
        var name = new TextBlock { Text = Updater.AppName, FontSize = 25, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var version = Ui.Badge(Updater.CurrentVersion, Tone.Normal).Placed(left: 12);
        var what = Ui.Note("One small app for the MSI Cyborg 15: modes, cooling, battery, games and running apps, without MSI Center.");
        what.FontSize = 13.5;
        what.MaxWidth = 540;
        what.HorizontalAlignment = HorizontalAlignment.Left;
        var news = Ui.Button("What's new", () => deck.ShowWhatsNew(Core.Updates.WhatsNew.Until(Updater.CurrentVersion).Take(5).ToList()), "PrimaryButton", glyph: "\uE789");
        _check = Tall(Ui.Button("Check for updates", Check, glyph: "\uE895"));
        var source = Tall(Ui.Button("Source code", () => Open(Updater.ProjectPage), hint: "Opens the project page on GitHub", glyph: "\uE943"));
        var hero = new DockPanel { Margin = new Thickness(26, 24, 26, 24) };
        hero.Children.Add(new DeckMark { Width = 92, Height = 92, HasDisc = true }.Docked(Dock.Left).Placed(right: 24));
        hero.Children.Add(Ui.Stack(Ui.Line(name, version, _state.Placed(left: 8)), what.Placed(top: 6, bottom: 15), Ui.Line(news, _check.Placed(left: 9), source.Placed(left: 9))));

        var facts = new Border { Padding = new Thickness(0, 4, 0, 4) }.Styled("CardBox");
        facts.Child = Ui.Stack(Fact("App", Value(Updater.CurrentVersion), first: true), Fact("Background service", _service), Fact("Runs on", _laptop), Fact("License", Value("MIT, open source")));

        var free = new TextBlock { Text = "Independent project", FontWeight = FontWeights.SemiBold };
        var note = new Border
        {
            Padding = new Thickness(16, 13, 16, 15),
            Child = Ui.Stack(
                free,
                Ui.Note($"{Updater.AppName} is not made, supported or endorsed by Micro-Star International. MSI is their trademark.").Placed(top: 6),
                Ui.Note("© 2026 HexaPixora").Placed(top: 12)),
        }.Styled("CardBox");

        Content = Ui.Stack(
            new Border { Child = hero }.Styled("CardBox"),
            Makers().Placed(top: 12),
            Ui.Columns(facts, note).Placed(top: 12));
        deck.Updates.Changed += ShowState;
        ShowState();
    }

    public void Show(StatusReport? status)
    {
        _service.Text = status is null ? "Not answering" : $"{Updater.CurrentVersion}, running";
        _laptop.Text = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", null) as string ?? "MSI Cyborg 15";
    }

    private static TextBlock Value(string text = "") => new() { Text = text, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };

    private static Button Tall(Button button)
    {
        button.Height = 36;
        button.FontSize = 13;
        return button;
    }

    private static Border Fact(string name, TextBlock value, bool first = false)
    {
        var row = new DockPanel();
        row.Children.Add(value.Docked(Dock.Right).Placed(left: 12));
        row.Children.Add(Ui.Note(name));
        var block = Ui.Block(row);
        if (first)
        {
            block.BorderThickness = default;
        }

        return block;
    }

    /// <summary>The company and the developer on one wide card.</summary>
    private static Border Makers()
    {
        var disc = new Border { Width = 128, Height = 128, CornerRadius = new CornerRadius(64), BorderThickness = new Thickness(1), Child = new HexaPixoraMark { Width = 88, Height = 88 } };
        disc.SetResourceReference(Border.BackgroundProperty, "ButtonFill");
        disc.SetResourceReference(Border.BorderBrushProperty, "CardEdge");
        var site = Tall(Ui.Button("hexapixora.com", () => Open(Company), hint: "Opens hexapixora.com in your browser", glyph: "\uE774"));
        site.VerticalAlignment = VerticalAlignment.Center;
        var line = new Border { Width = 1, Margin = new Thickness(0, 22, 0, 22) };
        line.SetResourceReference(Border.BackgroundProperty, "Line");

        var grid = new Grid { Margin = new Thickness(14, 12, 22, 12) };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1.05, GridUnitType.Star), GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        }

        grid.Children.Add(disc);
        grid.Children.Add(Maker("Built by", "HEXAPIXORA", "Where Pixels Meet Logic").InColumn(1).Placed(left: 26));
        grid.Children.Add(line.InColumn(2));
        grid.Children.Add(Maker("Developed by", "Umair Breet", "Software Engineer").InColumn(3).Placed(left: 30));
        grid.Children.Add(site.InColumn(4));
        return new Border { Child = grid }.Styled("CardBox");
    }

    private static StackPanel Maker(string what, string name, string about)
    {
        var line = Ui.Note(about);
        line.FontSize = 13;
        var maker = Ui.Stack(Ui.Note(what), new TextBlock { Text = name, FontSize = 23, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, line);
        maker.VerticalAlignment = VerticalAlignment.Center;
        return maker;
    }

    private static void Open(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No browser to open it with.
        }
    }

    private async void Check() => await _check.RunAsync("Checking", async () =>
    {
        await _deck.Updates.CheckAsync(byHand: true);
        if (_deck.Updates.Available)
        {
            _deck.OpenSettings("updates");
            return null;
        }

        return _deck.Updates.Error is null ? "Up to date" : "Not reached";
    });

    private void ShowState() => _state.Content = _deck.Updates.Available ? Ui.Badge("Update ready", Tone.Warn) : _deck.Updates.IsNewest ? Ui.Badge("Up to date", Tone.Ok) : null;
}
