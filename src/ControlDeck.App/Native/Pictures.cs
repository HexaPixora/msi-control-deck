using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// Saves pictures of the native window from sample data ("--pictures folder"),
/// at its usual and its smallest size, dark and light, and with an accent colour and contrast themes. The window stays off the
/// screen, so a change can be checked without getting in anyone's way.
/// </summary>
internal static class Pictures
{
    private static readonly (string Name, double Width, double Height)[] Sizes = [("usual", 1140, 780), ("small", 1056, 600), ("wide", 1920, 1040)];

    // The last three stand for what Windows may be set to: an accent colour, and a dark and a light contrast theme.
    private static readonly (string Name, IReadOnlyDictionary<string, Rgb> Colours)[] Looks =
    [
        ("dark", DeckColours.For(dark: true)),
        ("light", DeckColours.For(dark: false)),
        ("accent", DeckColours.For(dark: true, Rgb.Parse("#D20355"))),
        ("aquatic", DeckColours.For(dark: true, contrast: new ContrastTheme(Rgb.Parse("#202020"), Rgb.Parse("#FFFFFF"), Rgb.Parse("#8EE3F0"), Rgb.Parse("#263B50")))),
        ("desert", DeckColours.For(dark: false, contrast: new ContrastTheme(Rgb.Parse("#FFFAEF"), Rgb.Parse("#3D3D3D"), Rgb.Parse("#903909"), Rgb.Parse("#FFF5E3")))),
    ];

    private static readonly (string Name, Action<NativeWindow> Open)[] Views =
    [
        ("home", w => w.Open("home")),
        ("performance", w => w.Open("performance")),
        ("performance-end", w => ScrollToEnd(w, "performance")),
        ("battery", w => w.Open("battery")),
        ("games", w => w.Open("games")),
        ("games-end", w => ScrollToEnd(w, "games")),
        ("history", w => w.OpenGames("history")),
        ("history-temperature", w => Pick(w, SessionPlot.Temperature, "sample-1")),
        ("history-pointed", w => Point(w, 40)),
        ("history-hot", w => Pick(w, SessionPlot.Fps, "sample-3")),
        ("history-no-fps", w => Pick(w, SessionPlot.Fps, "sample-4")),
        ("history-pick", w => Pick(w, SessionPlot.Fps, "sample-3").Compare()),
        ("history-compare", w => Compare(w, SessionPlot.Fps)),
        ("history-compare-end", w =>
        {
            Compare(w, SessionPlot.Cpu);
            ScrollToEnd(w, "games");
        }),
        ("history-end", w =>
        {
            Pick(w, SessionPlot.Fan, "sample-1");
            ScrollToEnd(w, "games");
        }),
        ("history-empty", w => _ = EmptyAsync(w)),
        ("apps", w => w.Open("apps")),
        ("settings-general", w => w.OpenSettings("general")),
        ("settings-look", w => w.OpenSettings("look")),
        ("settings-profiles", w => w.OpenSettings("profiles")),
        ("settings-fnkeys", w => w.OpenSettings("fnkeys")),
        ("settings-shortcuts", w => w.OpenSettings("shortcuts")),
        ("settings-notifications", w => w.OpenSettings("notifications")),
        ("settings-screen", w => w.OpenSettings("screen")),
        ("settings-updates", w => w.OpenSettings("updates")),
        ("settings-update-found", w => _ = w.Updates.CheckAsync()),
        ("settings-about", w => w.OpenSettings("about")),
        ("about", w => w.Open("about")),
        ("whats-new", w => w.ShowWhatsNew(Core.Updates.WhatsNew.Until("999.0.0").Take(1).ToList())),
    ];

    /// <param name="only">Parts of the names wanted, such as "games" or "usual-dark"; empty for every picture.</param>
    public static async Task SaveAsync(string folder, string[] only)
    {
        bool Wanted(string name) => only.Length == 0 || only.Any(name.Contains);

        Directory.CreateDirectory(folder);
        SaveFigures(folder);
        if (Wanted("small-windows"))
        {
            await SaveSmallWindowsAsync(folder);
        }

        foreach (var (look, colours) in Looks)
        {
            foreach (var (size, width, height) in look is "dark" or "light" ? Sizes : Sizes[..1])
            {
                var views = Views.Where(v => Wanted($"{v.Name}-{size}-{look}")).ToArray();
                if (views.Length == 0)
                {
                    continue;
                }

                var window = new NativeWindow(new DeckSource(new SampleAgent()), "Sample data")
                {
                    ClosesApp = true,
                    IsStill = true,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    WindowState = WindowState.Normal,
                    Left = -10_000,
                    Top = 0,
                    Width = width,
                    Height = height,
                };
                window.Paint(colours, LiquidTint.Of(look == "accent" ? "orange" : "blue"), plain: look is "aquatic" or "desert");
                window.Show();
                foreach (var (name, open) in views)
                {
                    open(window);
                    await Task.Delay(700);
                    Save((FrameworkElement)window.Content, Path.Combine(folder, $"{name}-{size}-{look}.png"));
                }

                window.Close();
            }
        }
    }

    /// <summary>The tray's panel, notifications and the tile of a key, dark and light. They stand in a corner of the screen for a moment.</summary>
    private static async Task SaveSmallWindowsAsync(string folder)
    {
        foreach (var dark in new[] { true, false })
        {
            var source = new DeckSource(new SampleAgent());
            source.Change(s => SettingsEdit.Set(s, dark ? "dark" : "light", "theme"));
            var name = dark ? "dark" : "light";
            var tray = new TrayPanel(new QuickControls(source, (_, _) => { }), () => { }, () => { }, () => { }) { ShowActivated = false };
            tray.OpenAt(new System.Drawing.Point(1700, 1060));
            await Task.Delay(900);
            Save((FrameworkElement)tray.Content, Path.Combine(folder, $"small-windows-tray-{name}.png"));
            tray.Close();
            (string Name, GlassNotice Notice)[] notices =
            [
                ("heat", Notice(source.Settings(), "\uE9CA", Tone.Bad, NoticeText.Heat(95, 97, fansFull: false), [("full-fan", "Full fan speed"), ("close", "Close")])),
                ("update", Notice(source.Settings(), "\uE895", Tone.Normal, new NoticeText("Version 1.8.0 is ready", "A new look, with colours that follow the mode."), [("update", "Update"), ("later", "Later")])),
            ];
            foreach (var (kind, notice) in notices)
            {
                notice.Present();
                await Task.Delay(700);
                Save((FrameworkElement)notice.Content, Path.Combine(folder, $"small-windows-{kind}-{name}.png"));
                notice.Withdraw();
            }

            var tile = new KeyPopup();
            foreach (var icon in new[] { Core.FnKeys.FnPopupIcon.ModeExtreme, Core.FnKeys.FnPopupIcon.MicOff })
            {
                tile.Present(new Core.FnKeys.FnPopup(icon, icon == Core.FnKeys.FnPopupIcon.MicOff ? "Microphone off" : "Extreme"), source.Settings());
                await Task.Delay(300);
                Save((FrameworkElement)tile.Content, Path.Combine(folder, $"small-windows-{icon}-{name}.png"));
            }

            tile.Close();
        }

        Motion.Panel = false;

        static GlassNotice Notice(PanelSettings settings, string glyph, Tone tone, NoticeText words, (string, string)[] buttons) =>
            new(settings, "balanced", glyph, tone, words, buttons, _ => { }, TimeSpan.FromSeconds(9));
    }

    /// <summary>The figures on top of a game, as they are and in their corner of a plain picture.</summary>
    private static void SaveFigures(string folder)
    {
        var now = DateTimeOffset.Now;
        var settings = new OverlaySettings(true, true, true, true, OverlaySettings.TopLeft);
        using var overlay = new OverlayPicture();
        foreach (var (name, report) in new (string, OverlayReport?)[]
        {
            ("usual", new OverlayReport(87, null, new Core.Performance.HistorySample(now, 78, 66, null, 3120, null, null, null))),
            ("hot", new OverlayReport(144, null, new Core.Performance.HistorySample(now, 96, 84, null, 6850, null, null, null))),
            ("empty", null),
        })
        {
            using var picture = overlay.Picture(OverlayText.Figures(settings, report, now));
            picture.Save(Path.Combine(folder, $"figures-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    private static GameHistory Pick(NativeWindow window, string view, string session)
    {
        var history = window.OpenGames("history").History;
        window.ScrollToTop();
        history.Game = null;
        history.View(view);
        history.Pick(session);
        return history;
    }

    private static void Compare(NativeWindow window, string view)
    {
        var history = Pick(window, view, "sample-3");
        history.Compare();
        history.Pick("sample-1");
    }

    private static void Point(NativeWindow window, int minute)
    {
        Pick(window, SessionPlot.Fps, "sample-1");
        window.UpdateLayout();
        Find(window.OpenGames("history"))?.Point(minute);

        static SessionChart? Find(DependencyObject parent) => parent as SessionChart
            ?? Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => Find(VisualTreeHelper.GetChild(parent, i))).FirstOrDefault(c => c is not null);
    }

    private static async Task EmptyAsync(NativeWindow window)
    {
        await window.Source.AskAsync<Core.Performance.GameSessionsReport>(Core.Ipc.AgentProtocol.GameSessionDelete, "all");
        await window.OpenGames("history").History.LoadAsync();
    }

    private static void ScrollToEnd(NativeWindow window, string page)
    {
        window.Open(page);
        window.UpdateLayout();
        ((System.Windows.Controls.ScrollViewer)window.FindName("Scroller")).ScrollToEnd();
    }

    private static void Save(FrameworkElement content, string path)
    {
        // With the room around it: a small window's shadow lies there.
        var (room, size) = (content.Margin, new Size(content.ActualWidth, content.ActualHeight));
        var picture = new RenderTargetBitmap((int)(size.Width + room.Left + room.Right), (int)(size.Height + room.Top + room.Bottom), 96, 96, PixelFormats.Pbgra32);
        picture.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
