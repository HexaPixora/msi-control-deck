using System.Globalization;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>What the tray icon says when the pointer rests on it.</summary>
public static class TrayText
{
    /// <summary>The longest text Windows shows there.</summary>
    public const int MaxLength = 127;

    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(15);

    /// <param name="game">The game Game Mode is on for, or null.</param>
    public static string Tooltip(HistorySample? sample, string? game, DateTimeOffset now)
    {
        var lines = new List<string> { "Control Deck for MSI" };
        if (sample is not null && now - sample.At < Fresh)
        {
            string[] heat = [Degrees("CPU", sample.CpuTemperatureC), Degrees("GPU", sample.GpuTemperatureC)];
            lines.Add(string.Join(" · ", heat.Where(t => t.Length > 0)));
            lines.Add(sample.FanRpm is { } rpm ? "Fan " + (rpm > 0 ? rpm.ToString("N0", CultureInfo.InvariantCulture) + " rpm" : "off") : "");
        }

        lines.Add(game is null ? "" : $"Game Mode: {game}");
        var text = string.Join('\n', lines.Where(l => l.Length > 0));
        return text.Length > MaxLength ? text[..(MaxLength - 1)] + "…" : text;
    }

    private static string Degrees(string name, double? celsius) =>
        celsius is { } c ? $"{name} {c.ToString("0", CultureInfo.InvariantCulture)} °C" : "";
}
