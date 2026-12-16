using System.Text.Json;
using ControlDeck.Core.FnKeys;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Panel;

/// <summary>
/// The parts of settings.json the native window reads. A missing or damaged
/// value means its default. <see cref="SettingsEdit"/>
/// changes the file.
/// </summary>
public sealed record PanelSettings(
    string Theme,
    bool PairWindowsPowerMode,
    bool ShowMemory,
    bool SlowRefresh,
    IReadOnlyList<GameProfile> Profiles,
    PowerSourceSettings PowerSource,
    bool ConfirmStop,
    bool ShowProtected,
    GameModeSettings GameMode,
    FnKeySettings FnKeys,
    bool TempAlertOn,
    int TempAlertLimitC,
    string ScreenColour,
    IReadOnlyList<ShortcutAction> Shortcuts,
    NoticeSettings Notices,
    bool WindowsAccent,
    OverlaySettings Overlay,
    bool KeyboardLightOffOnBattery,
    LookSettings Look,
    bool CountFps)
{
    /// <summary>How many profiles of their own the user can keep.</summary>
    public const int MaxCustomProfiles = 6;

    public static IReadOnlyList<Choice> TempAlertLimits { get; } = [.. new[] { "85", "90", "95", "100" }.Select(c => new Choice(c, c + " °C", $"Warn above {c} °C"))];

    public IEnumerable<GameProfile> CustomProfiles => Profiles.Skip(GameProfile.BuiltIn.Count);

    public TimeSpan StatusEvery => TimeSpan.FromSeconds(SlowRefresh ? 10 : 3);

    public TimeSpan AppsEvery => TimeSpan.FromSeconds(SlowRefresh ? 15 : 5);

    public TimeSpan ServicesEvery => TimeSpan.FromSeconds(SlowRefresh ? 30 : 15);

    public static PanelSettings Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            // The readers below expect an object.
            root = JsonSerializer.SerializeToElement(new { });
        }

        var theme = Text(root, "theme");
        GameProfile[] profiles = [.. GameProfile.BuiltIn, .. Custom(root)];
        return new PanelSettings(
            Theme: theme is "light" or "system" ? theme : "dark",
            PairWindowsPowerMode: Bool(root, "pairWindowsPowerMode", true),
            ShowMemory: Bool(root, "showMemory", true),
            SlowRefresh: Text(root, "refresh") == "slow",
            Profiles: profiles,
            PowerSource: PowerSourceSettings.Parse(root),
            ConfirmStop: Bool(root, "confirmStop", false),
            ShowProtected: Bool(root, "showProtected", true),
            GameMode: GameModeSettings.Parse(root),
            FnKeys: FnKeySettings.Parse(root),
            TempAlertOn: Bool(Part(root, "tempAlert"), "enabled", false),
            TempAlertLimitC: TemperatureAlert.ClampLimit(Number(Part(root, "tempAlert"), "limitC")),
            ScreenColour: Text(root, "screenColour") == "warm" ? "warm" : "default",
            Shortcuts: ShortcutAction.All(root, profiles),
            Notices: NoticeSettings.Parse(root),
            WindowsAccent: Bool(root, "windowsAccent", false),
            Overlay: OverlaySettings.Parse(root),
            KeyboardLightOffOnBattery: Bool(Part(root, "keyboardLight"), "offOnBattery", false),
            Look: LookSettings.Parse(root),
            CountFps: Bool(Part(root, "gameHistory"), "countFps", true));
    }

    private static IEnumerable<GameProfile> Custom(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("profiles", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in list.EnumerateArray())
        {
            if (Text(item, "id") is not { Length: > 0 } id || GameProfile.BuiltIn.Any(p => p.Id == id))
            {
                continue;
            }

            // ResolveProfile checks the choices and drops a CPU value it does not know.
            var profile = GameModeSettings.ResolveProfile(root, id);
            if (profile.Id == id)
            {
                yield return profile;
            }
        }
    }

    private static JsonElement Part(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;

    private static int? Number(JsonElement parent, string name) =>
        Part(parent, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    private static string? Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;

    private static bool Bool(JsonElement parent, string name, bool fallback) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
