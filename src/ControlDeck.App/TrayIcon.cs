using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ControlDeck.App;

internal static class TrayIcon
{
    /// <summary>Draws the tray icon at runtime so no binary asset is needed yet.</summary>
    public static Icon Create()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var back = new SolidBrush(Color.FromArgb(24, 24, 27));
            using var ring = new Pen(Color.FromArgb(244, 244, 245), 3f);
            g.FillEllipse(back, 1, 1, 30, 30);
            g.DrawArc(ring, 8, 8, 16, 16, 40, 280);
            using var dot = new SolidBrush(Color.FromArgb(244, 244, 245));
            g.FillEllipse(dot, 14, 14, 4, 4);
        }

        return Icon.FromHandle(bitmap.GetHicon());
    }
}

internal static class ExecutableIcons
{
    private static readonly Dictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the executable's icon as a PNG data URL, or null when it has none.</summary>
    public static string? GetDataUrl(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var cached))
            {
                return cached;
            }

            string? result = null;
            try
            {
                if (File.Exists(path))
                {
                    using var icon = Icon.ExtractAssociatedIcon(path);
                    if (icon is not null)
                    {
                        using var bitmap = icon.ToBitmap();
                        using var stream = new MemoryStream();
                        bitmap.Save(stream, ImageFormat.Png);
                        result = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Unreadable executable: the UI falls back to a letter tile.
            }

            Cache[path] = result;
            return result;
        }
    }
}
