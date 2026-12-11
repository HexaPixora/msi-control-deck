using System.IO;
using System.Text.Json;
using System.Windows;

namespace ControlDeck.App;

/// <summary>Where the window was last, and whether it was maximised. Kept beside the settings, one per Windows user.</summary>
internal sealed class WindowPlace
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControlDeck", "window.json");

    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }

    /// <summary>The user has been told once that closing the window leaves the tray icon running.</summary>
    public bool TrayExplained { get; set; }

    public static WindowPlace Load()
    {
        try
        {
            return JsonSerializer.Deserialize<WindowPlace>(File.ReadAllText(FilePath)) ?? new WindowPlace();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new WindowPlace(); // first start, or a damaged file
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not remembered this time; the window opens at its usual size.
        }
    }

    public void TakeFrom(Window window)
    {
        // The size to return to, also while the window is maximised or minimised.
        var bounds = window.RestoreBounds;
        if (!bounds.IsEmpty)
        {
            (Left, Top, Width, Height) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }

        if (window.WindowState != WindowState.Minimized)
        {
            Maximized = window.WindowState == WindowState.Maximized;
        }
    }

    /// <summary>Puts the window back where it was, or in the middle of the main screen when that place is gone.</summary>
    public void ApplyTo(Window window)
    {
        var area = SystemParameters.WorkArea;
        var remembered = Width >= window.MinWidth && Height >= window.MinHeight;
        window.Width = remembered ? Width : Math.Min(window.Width, area.Width - 32);
        window.Height = remembered ? Height : Math.Min(window.Height, area.Height - 32);
        window.Left = area.Left + Math.Max(0, (area.Width - window.Width) / 2);
        window.Top = area.Top + Math.Max(0, (area.Height - window.Height) / 2);

        if (!remembered)
        {
            return;
        }

        // Enough of the title bar must be on a screen that is still connected to drag it by.
        var screens = new System.Windows.Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (Left + Width > screens.Left + 120 && Left < screens.Right - 120 && Top >= screens.Top && Top < screens.Bottom - 80)
        {
            (window.Left, window.Top) = (Left, Top);
        }

        if (Maximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }
}
