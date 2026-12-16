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
        ("performance-end", w => w.OpenLag()),
        ("battery", w => w.Open("battery")),
        ("games", w => w.Open("games")),
        ("apps", w => w.Open("apps")),
        ("settings-general", w => w.OpenSettings("general")),
        ("settings-profiles", w => w.OpenSettings("profiles")),
        ("settings-fnkeys", w => w.OpenSettings("fnkeys")),
        ("settings-shortcuts", w => w.OpenSettings("shortcuts")),
        ("settings-notifications", w => w.OpenSettings("notifications")),
        ("settings-screen", w => w.OpenSettings("screen")),
        ("settings-updates", w => w.OpenSettings("updates")),
        ("settings-update-found", w => _ = w.Updates.CheckAsync()),
        ("settings-about", w => w.OpenSettings("about")),
        ("whats-new", w => w.ShowWhatsNew(Core.Updates.WhatsNew.Until("999.0.0").Take(1).ToList())),
    ];

    public static async Task SaveAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        SaveFigures(folder);
        foreach (var (look, colours) in Looks)
        {
            foreach (var (size, width, height) in look is "dark" or "light" ? Sizes : Sizes[..1])
            {
                var window = new NativeWindow(new DeckSource(new SampleAgent()), "Sample data")
                {
                    ClosesApp = true,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    WindowState = WindowState.Normal,
                    Left = -10_000,
                    Top = 0,
                    Width = width,
                    Height = height,
                };
                Palette.Apply(window, colours);
                window.Show();
                foreach (var (name, open) in Views)
                {
                    open(window);
                    await Task.Delay(700);
                    Save((FrameworkElement)window.Content, Path.Combine(folder, $"{name}-{size}-{look}.png"));
                }

                window.Close();
            }
        }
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

    private static void Save(FrameworkElement content, string path)
    {
        var picture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
