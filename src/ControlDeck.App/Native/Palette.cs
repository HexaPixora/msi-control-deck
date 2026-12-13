using System.Windows;
using System.Windows.Media;
using ControlDeck.Core.Panel;
using Microsoft.Win32;
using Drawn = System.Drawing;

namespace ControlDeck.App.Native;

/// <summary>Puts the colours of <see cref="DeckColours"/> in the window, following what Windows is set to.</summary>
internal static class Palette
{
    /// <summary>The contrast theme Windows uses now, or null. Asked from Windows each time: a theme can change while the app runs.</summary>
    public static ContrastTheme? Contrast => System.Windows.Forms.SystemInformation.HighContrast
        ? new ContrastTheme(Of(Drawn.SystemColors.Window), Of(Drawn.SystemColors.WindowText), Of(Drawn.SystemColors.Highlight), Of(Drawn.SystemColors.HighlightText))
        : null;

    /// <summary>The accent colour chosen in Windows Settings > Personalisation, stored as 0xAABBGGRR.</summary>
    private static Rgb? Accent =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", null) is int value
            ? new Rgb((byte)value, (byte)(value >> 8), (byte)(value >> 16))
            : null;

    public static IReadOnlyDictionary<string, Rgb> Now(PanelSettings settings) =>
        DeckColours.For(TitleBar.IsDark(settings.Theme), settings.WindowsAccent ? Accent : null, Contrast);

    /// <summary>Everything in the window follows at once.</summary>
    public static void Apply(FrameworkElement root, IReadOnlyDictionary<string, Rgb> colours)
    {
        foreach (var (key, colour) in colours)
        {
            var brush = new SolidColorBrush(Color.FromArgb(colour.A, colour.R, colour.G, colour.B));
            brush.Freeze();
            root.Resources[key] = brush;
        }
    }

    private static Rgb Of(Drawn.Color colour) => new(colour.R, colour.G, colour.B);
}
