using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// Saves pictures of the native window from sample data ("--pictures folder"),
/// at its usual and its smallest size, dark and light. The window stays off the
/// screen, so a change can be checked without getting in anyone's way.
/// </summary>
internal static class Pictures
{
    private static readonly (string Name, double Width, double Height)[] Sizes = [("usual", 1140, 780), ("small", 1056, 600), ("wide", 1920, 1040)];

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
        foreach (var dark in new[] { true, false })
        {
            foreach (var (size, width, height) in Sizes)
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
                Palette.Apply(window, dark);
                window.Show();
                foreach (var (name, open) in Views)
                {
                    open(window);
                    await Task.Delay(700);
                    Save((FrameworkElement)window.Content, Path.Combine(folder, $"{name}-{size}-{(dark ? "dark" : "light")}.png"));
                }

                window.Close();
            }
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
