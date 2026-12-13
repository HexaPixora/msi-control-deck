using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace ControlDeck.App;

/// <summary>
/// Gives Windows' own title bar the page's background, so the window reads as
/// one surface and keeps its normal buttons, snapping and resizing.
/// </summary>
internal static class TitleBar
{
    private const int UseImmersiveDarkMode = 20;
    private const int CaptionColor = 35;
    private const int TextColor = 36;
    private const int WindowsChooses = -1;

    public static void Paint(Window window, string theme)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        if (System.Windows.Forms.SystemInformation.HighContrast)
        {
            // A contrast theme has title bar colours of its own.
            Set(handle, CaptionColor, WindowsChooses);
            Set(handle, TextColor, WindowsChooses);
            return;
        }

        var dark = IsDark(theme);
        Set(handle, UseImmersiveDarkMode, dark ? 1 : 0);

        // The page's --background and --foreground in index.css, as 0x00BBGGRR.
        Set(handle, CaptionColor, dark ? 0x0B0909 : 0xFFFFFF);
        Set(handle, TextColor, dark ? 0xFAFAFA : 0x0B0909);
    }

    /// <summary>Whether a theme setting ("dark", "light" or "system") means dark now.</summary>
    public static bool IsDark(string theme) => theme == "dark" || (theme == "system" && WindowsUsesDarkApps);

    private static bool WindowsUsesDarkApps =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    // A Windows version without one of these keeps its standard title bar, so the result is not checked.
    private static void Set(IntPtr window, int attribute, int value) => _ = DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
