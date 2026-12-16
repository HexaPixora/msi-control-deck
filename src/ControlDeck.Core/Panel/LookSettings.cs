using System.Text.Json;

namespace ControlDeck.Core.Panel;

/// <summary>How the window looks and moves: settings.json, "look". Set under Settings > UI Controls.</summary>
/// <param name="Strength">How strong the colours behind the window are: "calm", "normal" or "strong".</param>
/// <param name="FollowMode">The colours are those of the performance mode, else <paramref name="Tint"/>.</param>
/// <param name="Glass">How much shows through the cards: "clear", "normal" or "solid".</param>
/// <param name="Background">The colours behind the window drift.</param>
/// <param name="Motion">Choices slide, cards rise and numbers count.</param>
/// <param name="Light">The card under the mouse catches light.</param>
public sealed record LookSettings(string Strength, bool FollowMode, string Tint, string Glass, bool Background, bool Motion, bool Light)
{
    public static LookSettings Default { get; } = new("normal", true, "blue", "normal", true, true, true);

    public static IReadOnlyList<Choice> Strengths { get; } =
    [
        new("calm", "Calm", "Half as strong"),
        new("normal", "Normal", "The usual colours"),
        new("strong", "Strong", "Half as strong again"),
    ];

    public static IReadOnlyList<Choice> Glasses { get; } =
    [
        new("clear", "Clear", "More of the colours shows through"),
        new("normal", "Normal", "The usual glass"),
        new("solid", "Solid", "The easiest to read"),
    ];

    public double StrengthFactor => Strength switch { "calm" => 0.5, "strong" => 1.5, _ => 1 };

    /// <summary>The colours now.</summary>
    /// <param name="mode">The performance mode's value in <see cref="PanelChoices.Modes"/>, or null when it is not known.</param>
    public LiquidTint TintFor(string? mode) => LiquidTint.Of(!FollowMode ? Tint : mode switch { "highest" => "orange", "low-power" => "violet", _ => "blue" });

    public static LookSettings Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("look", out var look) || look.ValueKind != JsonValueKind.Object)
        {
            return Default;
        }

        return new LookSettings(
            OneOf("strength", Strengths, Default.Strength),
            On("followMode"),
            OneOf("tint", LiquidTint.Choices, Default.Tint),
            OneOf("glass", Glasses, Default.Glass),
            On("background"),
            On("motion"),
            On("light"));

        string OneOf(string name, IReadOnlyList<Choice> choices, string fallback) =>
            look.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && choices.Any(c => c.Value == value.GetString()) ? value.GetString()! : fallback;

        bool On(string name) => !look.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.False;
    }
}
