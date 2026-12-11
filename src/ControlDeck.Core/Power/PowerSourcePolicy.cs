using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;

namespace ControlDeck.Core.Power;

/// <summary>Where the laptop draws its power from.</summary>
public enum PowerSource
{
    PluggedIn,
    Battery,
}

/// <summary>
/// The "Power source" part of the panel settings file. The UI owns the file;
/// this reads it defensively, so a missing or damaged value means "Keep the
/// same on both" (today's behaviour: nothing changes on a plug or unplug).
/// </summary>
public sealed record PowerSourceSettings(bool Switch, GameProfile PluggedIn, GameProfile Battery, bool PairWindowsPowerMode)
{
    /// <summary>Defaults when the feature is switched on: full speed on the charger, quiet on battery.</summary>
    public static GameProfile DefaultPluggedIn => GameProfile.BuiltIn[0];

    public static GameProfile DefaultBattery => GameProfile.BuiltIn[2];

    public static PowerSourceSettings Same { get; } = new(false, DefaultPluggedIn, DefaultBattery, true);

    public GameProfile ProfileFor(PowerSource source) => source == PowerSource.PluggedIn ? PluggedIn : Battery;

    /// <summary>Reads the whole settings object (the root of settings.json).</summary>
    public static PowerSourceSettings Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Same;
        }

        var pair = !(root.TryGetProperty("pairWindowsPowerMode", out var p) && p.ValueKind == JsonValueKind.False);
        if (!root.TryGetProperty("powerSource", out var power) || power.ValueKind != JsonValueKind.Object)
        {
            return Same with { PairWindowsPowerMode = pair };
        }

        return new PowerSourceSettings(
            Switch: Text(power, "mode") == "switch",
            PluggedIn: GameModeSettings.ResolveProfile(root, Text(power, "pluggedIn"), DefaultPluggedIn),
            Battery: GameModeSettings.ResolveProfile(root, Text(power, "battery"), DefaultBattery),
            PairWindowsPowerMode: pair);
    }

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
}

/// <summary>What to do about the power source now.</summary>
public enum PowerSourceAction
{
    /// <summary>Leave everything as it is.</summary>
    None,

    /// <summary>Apply <see cref="PowerSourceDecision.Profile"/> now.</summary>
    Apply,

    /// <summary>
    /// A game is running: leave Game Mode in charge, and make the end of the
    /// game put back <see cref="PowerSourceDecision.Profile"/> instead of what
    /// was set before the game.
    /// </summary>
    AfterGame,
}

public sealed record PowerSourceDecision(PowerSourceAction Action, GameProfile? Profile, string Reason)
{
    public static PowerSourceDecision Nothing(string reason) => new(PowerSourceAction.None, null, reason);
}

/// <summary>
/// Decides what a power source check does. The switch is edge-triggered: only
/// a real change of source (a plug or unplug, also one that happened while the
/// laptop was off or asleep) applies anything. So a change made by hand (a mode
/// button, a profile, Fn+F7) stays until the next plug or unplug, and a restart
/// or a wake on the same source changes nothing.
///
/// Precedence:
/// 1. "Keep the same on both" never acts.
/// 2. A change of source applies that source's profile, ending any change made by hand.
/// 3. While Game Mode is active nothing is applied; the end of the game puts back the new source's profile.
/// 4. The same source as last seen (start-up, wake, a battery level event) does nothing.
/// </summary>
public static class PowerSourcePolicy
{
    /// <param name="settings">The user's choice.</param>
    /// <param name="lastSeen">The source seen at the last check, kept across restarts; null on the very first run.</param>
    /// <param name="now">The source now.</param>
    /// <param name="gameActive">Whether Game Mode has a game running.</param>
    public static PowerSourceDecision Decide(PowerSourceSettings settings, PowerSource? lastSeen, PowerSource now, bool gameActive)
    {
        if (lastSeen is null)
        {
            return PowerSourceDecision.Nothing("first check: nothing to compare with yet");
        }

        if (lastSeen == now)
        {
            return PowerSourceDecision.Nothing("same source as before");
        }

        if (!settings.Switch)
        {
            return PowerSourceDecision.Nothing("set to keep the same on both");
        }

        var profile = settings.ProfileFor(now);
        return gameActive
            ? new PowerSourceDecision(PowerSourceAction.AfterGame, profile, "Game Mode is active")
            : new PowerSourceDecision(PowerSourceAction.Apply, profile, "source changed");
    }

    /// <summary>The agent commands that apply a profile now: the same steps as <c>applyProfile</c> in the panel.</summary>
    /// <remarks>
    /// The mode is sent even when the firmware already reports it. The agent keeps
    /// the last mode it was sent and puts it back after a wake: without this, a plug
    /// that happened during sleep could be followed by the old source's mode. The
    /// agent does not write the firmware again for a mode already in place.
    /// </remarks>
    public static IReadOnlyList<AgentStep> Steps(MachineState now, GameProfile profile, bool pairWindowsPowerMode)
    {
        var steps = GameModePlanner.Start(now, profile, boostAtStart: false, pairWindowsPowerMode);
        if (!now.FirmwareAvailable ||
            now.Mode == PerformanceMode.Unknown ||
            GameModePlanner.ModeFromArg(profile.Mode) == PerformanceMode.Unknown ||
            steps.Any(step => step.Command == AgentProtocol.PerformanceMode))
        {
            return steps;
        }

        return [new AgentStep(AgentProtocol.PerformanceMode, pairWindowsPowerMode ? profile.Mode : profile.Mode + ";firmware-only"), .. steps];
    }

    /// <summary>"Plugged in" or "Unplugged", for change messages.</summary>
    public static string EventName(PowerSource source) => source == PowerSource.PluggedIn ? "Plugged in" : "Unplugged";

    /// <summary>For example "Unplugged: Quiet applied", or with the problems that stopped it.</summary>
    public static string Applied(PowerSource source, string profile, IReadOnlyCollection<string> problems) =>
        problems.Count == 0
            ? $"{EventName(source)}: {profile} applied"
            : $"{EventName(source)}: {profile} not fully applied. {string.Join(" ", problems.Select(p => p.TrimEnd('.') + "."))}";

    /// <summary>For example "Unplugged: Quiet applies when the game ends".</summary>
    public static string AfterGame(PowerSource source, string profile) => $"{EventName(source)}: {profile} applies when the game ends";
}
