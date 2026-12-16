using System.Text.Json;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>What the agent's <c>overlay</c> command returns. <paramref name="FpsError"/> says why frames cannot be counted.</summary>
public sealed record OverlayReport(double? Fps, string? FpsError, HistorySample? Sample);

/// <summary>The figures shown on top of a game. Off until the user switches it on.</summary>
public sealed record OverlaySettings(bool Enabled, bool Fps, bool Temperatures, bool Fan, string Corner)
{
    public const string TopLeft = "top-left", TopRight = "top-right", BottomLeft = "bottom-left", BottomRight = "bottom-right";

    public static IReadOnlyList<Choice> Corners { get; } =
    [
        new(TopLeft, "Top left", "Top left corner of the game"),
        new(TopRight, "Top right", "Top right corner of the game"),
        new(BottomLeft, "Bottom left", "Bottom left corner of the game"),
        new(BottomRight, "Bottom right", "Bottom right corner of the game"),
    ];

    /// <summary>False when every figure is switched off, so there is nothing to draw.</summary>
    public bool ShowsAnything => Fps || Temperatures || Fan;

    public static OverlaySettings Parse(JsonElement root)
    {
        var part = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("overlay", out var value) && value.ValueKind == JsonValueKind.Object ? value : default;
        var corner = part.ValueKind == JsonValueKind.Object && part.TryGetProperty("corner", out var saved) && saved.ValueKind == JsonValueKind.String ? saved.GetString() : null;
        return new OverlaySettings(
            Flag("enabled", false),
            Flag("fps", true),
            Flag("temperatures", true),
            Flag("fan", true),
            Corners.Any(c => c.Value == corner) ? corner! : TopLeft);

        bool Flag(string name, bool fallback) =>
            part.ValueKind == JsonValueKind.Object && part.TryGetProperty(name, out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False ? on.GetBoolean() : fallback;
    }
}

/// <summary>One figure on top of a game.</summary>
/// <param name="Widest">The longest value it can have: its place keeps this width, so the figures do not jump about.</param>
public sealed record OverlayFigure(string Label, string Value, string Widest, Tone Tone = Tone.Normal);

/// <summary>The words on top of a game, and where they go.</summary>
public static class OverlayText
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(15);

    public static IReadOnlyList<OverlayFigure> Figures(OverlaySettings settings, OverlayReport? report, DateTimeOffset now)
    {
        var sample = report?.Sample is { } s && now - s.At < Fresh ? s : null;
        var figures = new List<OverlayFigure>();
        if (settings.Fps)
        {
            figures.Add(new OverlayFigure("FPS", PanelText.Number(report?.Fps, 0), "999"));
        }

        if (settings.Temperatures)
        {
            figures.Add(Heat("CPU", sample?.CpuTemperatureC));
            figures.Add(Heat("GPU", sample?.GpuTemperatureC));
        }

        if (settings.Fan)
        {
            figures.Add(new OverlayFigure("Fan", sample?.FanRpm is 0 ? "off" : PanelText.Number(sample?.FanRpm, 0), "9,999"));
        }

        return figures;
    }

    /// <summary>Where the overlay's top left corner goes inside the game's picture.</summary>
    public static (int X, int Y) Place(string corner, (int X, int Y, int Width, int Height) game, (int Width, int Height) overlay, int margin)
    {
        var right = corner is OverlaySettings.TopRight or OverlaySettings.BottomRight;
        var bottom = corner is OverlaySettings.BottomLeft or OverlaySettings.BottomRight;
        return (
            right ? game.X + game.Width - overlay.Width - margin : game.X + margin,
            bottom ? game.Y + game.Height - overlay.Height - margin : game.Y + margin);
    }

    private static OverlayFigure Heat(string label, double? celsius) =>
        new(label, celsius is null ? "—" : PanelText.Number(celsius, 0) + "°", "100°", celsius is { } c ? HomeFigures.Temperature((int)Math.Round(c)) : Tone.Normal);
}
