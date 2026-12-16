using System.Globalization;
using System.Text.Json;
using ControlDeck.Core.GameMode;

namespace ControlDeck.Core.Panel;

/// <summary>
/// A key combination that works in every app, written as "Ctrl+Alt+1". Two of
/// Ctrl, Alt and Shift are asked for, because a single one would take away a
/// combination that programs use themselves, such as Ctrl+C or Alt+F4.
/// </summary>
/// <param name="Key">The Windows virtual key code of the last key.</param>
public sealed record Shortcut(bool Ctrl, bool Alt, bool Shift, int Key)
{
    private const int FirstDigit = 0x30, FirstLetter = 0x41, FirstPad = 0x60, FirstF = 0x70;

    public bool IsValid => (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0) >= 2 && KeyName(Key) is not null;

    /// <summary>The name of a letter, digit, number pad digit or F key; null for any other key.</summary>
    public static string? KeyName(int key) => key switch
    {
        >= FirstDigit and <= FirstDigit + 9 or >= FirstLetter and <= FirstLetter + 25 => ((char)key).ToString(),
        >= FirstPad and <= FirstPad + 9 => "Num" + (key - FirstPad).ToString(CultureInfo.InvariantCulture),
        >= FirstF and <= FirstF + 23 => "F" + (key - FirstF + 1).ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>Reads what <see cref="ToString"/> writes; null for anything else.</summary>
    public static Shortcut? Parse(string? text)
    {
        var parts = (text ?? "").Split('+', StringSplitOptions.TrimEntries);
        bool Has(string name) => parts[..^1].Contains(name, StringComparer.OrdinalIgnoreCase);
        var key = Enumerable.Range(1, 254).FirstOrDefault(k => string.Equals(KeyName(k), parts[^1], StringComparison.OrdinalIgnoreCase));
        var shortcut = new Shortcut(Has("Ctrl"), Has("Alt"), Has("Shift"), key);
        return shortcut.IsValid && string.Equals(shortcut.ToString(), string.Join('+', parts), StringComparison.OrdinalIgnoreCase) ? shortcut : null;
    }

    public override string ToString() => $"{(Ctrl ? "Ctrl+" : "")}{(Alt ? "Alt+" : "")}{(Shift ? "Shift+" : "")}{KeyName(Key)}";
}

/// <summary>Something a shortcut can do. <paramref name="Keys"/> is null until the user chooses a combination.</summary>
/// <param name="Id">Its name in settings.json under "shortcuts".</param>
public sealed record ShortcutAction(string Id, string Name, string Hint, Shortcut? Keys)
{
    public const string FullFan = "full-fan";

    public const string GameOverlay = "game-overlay";

    private const string ProfilePrefix = "profile:";

    /// <summary>The profile it sets, or null when it does something else.</summary>
    public string? ProfileId => Id.StartsWith(ProfilePrefix, StringComparison.Ordinal) ? Id[ProfilePrefix.Length..] : null;

    public static string ForProfile(string profileId) => ProfilePrefix + profileId;

    /// <summary>Everything that can have a shortcut, with the saved combinations. A combination saved twice works for the first only.</summary>
    public static IReadOnlyList<ShortcutAction> All(JsonElement root, IReadOnlyList<GameProfile> profiles)
    {
        var saved = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("shortcuts", out var part) && part.ValueKind == JsonValueKind.Object ? part : default;
        var used = new HashSet<Shortcut>();

        Shortcut? Saved(string id) =>
            saved.ValueKind == JsonValueKind.Object && saved.TryGetProperty(id, out var value) && value.ValueKind == JsonValueKind.String &&
            Shortcut.Parse(value.GetString()) is { } keys && used.Add(keys) ? keys : null;

        return
        [
            .. profiles.Select(p => new ShortcutAction(ForProfile(p.Id), p.Name, PanelChoices.Describe(p), Saved(ForProfile(p.Id)))),
            new ShortcutAction(FullFan, "Full fan speed", "Press once for full speed, again to go back.", Saved(FullFan)),
            new ShortcutAction(GameOverlay, "Figures on top of a game", "Switches them on or off, also during a game.", Saved(GameOverlay)),
        ];
    }

    /// <summary>Why the keys cannot be used for this action, or null when they can.</summary>
    public string? Problem(Shortcut keys, IEnumerable<ShortcutAction> all) =>
        !keys.IsValid ? "Hold two of Ctrl, Alt and Shift, and press a letter, a number or an F key."
        : all.FirstOrDefault(a => a.Id != Id && a.Keys == keys) is { } other ? $"{keys} is already used for {other.Name}."
        : null;
}
