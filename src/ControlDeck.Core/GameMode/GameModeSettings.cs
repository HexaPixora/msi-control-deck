using System.Text.Json;

namespace ControlDeck.Core.GameMode;

/// <summary>An app to close before a game starts, by its key from the app list (its executable path).</summary>
public sealed record CloseAppEntry(string Key, string Name);

/// <summary>
/// A profile as the UI defines it: a performance mode ("highest", "balanced",
/// "low-power"), a cooling choice ("off", "auto", "max") and an optional CPU
/// choice: a percentage ("100", "99", "80", "60") or a steady clock in MHz
/// ("4200", "3800", "3400").
/// </summary>
public sealed record GameProfile(string Id, string Name, string Mode, string Cooling, string? Cpu)
{
    /// <summary>The same three profiles as <c>builtInProfiles</c> in ui/src/lib/profiles.ts.</summary>
    public static IReadOnlyList<GameProfile> BuiltIn { get; } =
    [
        new("performance", "Performance", "highest", "auto", "100"),
        new("balanced", "Balanced", "balanced", "auto", "99"),
        new("quiet", "Quiet", "low-power", "off", "80"),
    ];

    private static readonly string[] Modes = ["highest", "balanced", "low-power"];
    private static readonly string[] Coolings = ["off", "auto", "max"];

    /// <summary>
    /// A mode and cooling choice Game Mode knows. A CPU value it does not know
    /// (for example a clock cap added later) does not make the profile unusable;
    /// <see cref="GameModeSettings.ResolveProfile"/> then leaves the CPU alone.
    /// </summary>
    public bool IsValid => Modes.Contains(Mode) && Coolings.Contains(Cooling);
}

/// <summary>
/// The Game Mode part of the panel settings file. The UI owns the file; this
/// reads it defensively, so a missing or damaged value means "off". The games
/// themselves are not here: Game Mode uses the lag detective's game list
/// (<see cref="Performance.GameList"/>), so the user keeps one list.
/// </summary>
public sealed record GameModeSettings(
    bool Enabled,
    GameProfile Profile,
    bool BoostAtStart,
    bool PreferDiscreteGpu,
    bool ShutDownWsl,
    bool FreeMemory,
    IReadOnlyList<CloseAppEntry> CloseApps,
    bool PairWindowsPowerMode)
{
    public const int MaxCloseApps = 16;

    public static GameModeSettings Off { get; } =
        new(false, GameProfile.BuiltIn[0], true, true, false, false, [], true);

    /// <summary>Reads the whole settings object (the root of settings.json).</summary>
    public static GameModeSettings Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("gameMode", out var game) || game.ValueKind != JsonValueKind.Object)
        {
            return Off with { PairWindowsPowerMode = Bool(root, "pairWindowsPowerMode", true) };
        }

        var closeApps = Array(game, "closeApps")
            .Select(e => new CloseAppEntry(Text(e, "key") ?? "", Text(e, "name") ?? ""))
            .Where(a => a.Key.Length > 0)
            .DistinctBy(a => a.Key, StringComparer.OrdinalIgnoreCase)
            .Take(MaxCloseApps)
            .ToArray();

        return new GameModeSettings(
            Enabled: Bool(game, "enabled", false),
            Profile: ResolveProfile(root, Text(game, "profileId")),
            BoostAtStart: Bool(game, "boostAtStart", true),
            PreferDiscreteGpu: Bool(game, "preferDiscreteGpu", true),
            ShutDownWsl: Bool(game, "shutDownWsl", false),
            FreeMemory: Bool(game, "freeMemory", false),
            CloseApps: closeApps,
            PairWindowsPowerMode: Bool(root, "pairWindowsPowerMode", true));
    }

    /// <summary>A built-in profile, or one of the user's own; <paramref name="fallback"/> (else the first built-in one) when the id is unknown.</summary>
    public static GameProfile ResolveProfile(JsonElement root, string? id, GameProfile? fallback = null)
    {
        if (GameProfile.BuiltIn.FirstOrDefault(p => p.Id == id) is { } builtIn)
        {
            return builtIn;
        }

        var custom = Array(root, "profiles")
            .Select(e => new GameProfile(Text(e, "id") ?? "", Text(e, "name") ?? "", Text(e, "mode") ?? "", Text(e, "cooling") ?? "", Text(e, "cpu")))
            .FirstOrDefault(p => p.Id.Length > 0 && p.Id == id && p.IsValid);
        if (custom is null)
        {
            return fallback ?? GameProfile.BuiltIn[0];
        }

        // A CPU choice Game Mode does not know is left as it is.
        return GameModePlanner.CpuStep(custom.Cpu) is null ? custom with { Cpu = null } : custom;
    }

    public static bool IsExecutablePath(string path) =>
        path.Length is > 4 and < 260 &&
        Path.IsPathFullyQualified(path) &&
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        path.IndexOfAny(Path.GetInvalidPathChars()) < 0;

    private static IEnumerable<JsonElement> Array(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToArray()
            : [];

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;

    private static bool Bool(JsonElement parent, string name, bool fallback) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
