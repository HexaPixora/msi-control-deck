using System.Globalization;

namespace ControlDeck.Core.Panel;

/// <summary>Figures as the window writes them, the same as in the web window.</summary>
public static class PanelText
{
    private static readonly CultureInfo Plain = CultureInfo.GetCultureInfo("en-US");

    /// <summary>"12.4 GB", or "1,024 MB" below one GB.</summary>
    public static string Bytes(double bytes)
    {
        var gb = bytes / (1024d * 1024 * 1024);
        return gb >= 1
            ? gb.ToString("0.0", Plain) + " GB"
            : Math.Round(bytes / (1024d * 1024), MidpointRounding.AwayFromZero).ToString("#,0", Plain) + " MB";
    }

    /// <summary>"45 min", "1h 56m".</summary>
    public static string Minutes(int minutes) =>
        minutes < 60 ? $"{minutes} min" : $"{minutes / 60}h {minutes % 60:00}m";

    /// <summary>A reading with the given decimals, or a dash when there is none.</summary>
    public static string Number(double? value, int digits) =>
        value is not { } v ? "—"
        : digits == 0 ? Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,0", Plain)
        : v.ToString("0." + new string('0', digits), Plain);
}
