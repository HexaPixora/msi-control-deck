using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

public class PowerSourcePolicyTests
{
    private static readonly GameProfile Performance = GameProfile.BuiltIn[0]; // highest, auto, 100
    private static readonly GameProfile Balanced = GameProfile.BuiltIn[1]; // balanced, auto, 99
    private static readonly GameProfile Quiet = GameProfile.BuiltIn[2]; // low-power, off, 80

    private static readonly PowerSourceSettings Switching = new(true, Performance, Quiet, true);
    private static readonly PowerSourceSettings SameOnBoth = new(false, Performance, Quiet, true);

    private static readonly AutoBoostSettings RuleOn = new(true, 88, 75);
    private static readonly AutoBoostSettings RuleOff = new(false, 88, 75);

    private static PowerSourceSettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PowerSourceSettings.Parse(document.RootElement.Clone());
    }

    private static string[] Commands(IEnumerable<AgentStep> steps) => steps.Select(s => $"{s.Command} {s.Arg}").ToArray();

    // Source × Game Mode × "same on both": every combination of a real change of source.
    [Theory]
    [InlineData(PowerSource.PluggedIn, PowerSource.Battery, false, true, PowerSourceAction.Apply, "quiet")]
    [InlineData(PowerSource.Battery, PowerSource.PluggedIn, false, true, PowerSourceAction.Apply, "performance")]
    [InlineData(PowerSource.PluggedIn, PowerSource.Battery, true, true, PowerSourceAction.AfterGame, "quiet")]
    [InlineData(PowerSource.Battery, PowerSource.PluggedIn, true, true, PowerSourceAction.AfterGame, "performance")]
    [InlineData(PowerSource.PluggedIn, PowerSource.Battery, false, false, PowerSourceAction.None, null)]
    [InlineData(PowerSource.Battery, PowerSource.PluggedIn, false, false, PowerSourceAction.None, null)]
    [InlineData(PowerSource.PluggedIn, PowerSource.Battery, true, false, PowerSourceAction.None, null)]
    [InlineData(PowerSource.Battery, PowerSource.PluggedIn, true, false, PowerSourceAction.None, null)]
    public void A_change_of_source_applies_that_sources_profile_unless_kept_the_same(
        PowerSource before, PowerSource now, bool gameActive, bool switching, PowerSourceAction action, string? profileId)
    {
        var decision = PowerSourcePolicy.Decide(switching ? Switching : SameOnBoth, before, now, gameActive);

        Assert.Equal(action, decision.Action);
        Assert.Equal(profileId, decision.Profile?.Id);
    }

    // A change made by hand counts until the next plug or unplug: the same
    // source at start-up, after a wake or on a battery level event changes nothing.
    [Theory]
    [InlineData(PowerSource.PluggedIn, false)]
    [InlineData(PowerSource.Battery, false)]
    [InlineData(PowerSource.PluggedIn, true)]
    [InlineData(PowerSource.Battery, true)]
    public void The_same_source_again_leaves_a_change_by_hand_alone(PowerSource source, bool gameActive)
    {
        var decision = PowerSourcePolicy.Decide(Switching, source, source, gameActive);

        Assert.Equal(PowerSourceAction.None, decision.Action);
    }

    [Fact]
    public void A_change_by_hand_lasts_only_until_the_next_plug_or_unplug()
    {
        // On battery with Quiet applied, the user picks Extreme by hand: nothing
        // the policy sees changes, so a wake on battery leaves Extreme alone...
        Assert.Equal(PowerSourceAction.None, PowerSourcePolicy.Decide(Switching, PowerSource.Battery, PowerSource.Battery, false).Action);

        // ...and plugging in replaces it with the plugged-in profile.
        var plugged = PowerSourcePolicy.Decide(Switching, PowerSource.Battery, PowerSource.PluggedIn, false);
        Assert.Equal(PowerSourceAction.Apply, plugged.Action);
        Assert.Equal("performance", plugged.Profile?.Id);
    }

    [Fact]
    public void The_first_check_only_notes_the_source()
    {
        Assert.Equal(PowerSourceAction.None, PowerSourcePolicy.Decide(Switching, null, PowerSource.Battery, false).Action);
    }

    [Fact]
    public void A_flip_while_the_laptop_was_off_counts_as_a_change()
    {
        // Last seen plugged in before shut-down, started on battery.
        var decision = PowerSourcePolicy.Decide(Switching, PowerSource.PluggedIn, PowerSource.Battery, false);

        Assert.Equal(PowerSourceAction.Apply, decision.Action);
        Assert.Equal("quiet", decision.Profile?.Id);
    }

    [Fact]
    public void Settings_default_to_keep_the_same_on_both()
    {
        var settings = Parse("""{ "theme": "dark" }""");

        Assert.False(settings.Switch);
        Assert.Equal("performance", settings.PluggedIn.Id);
        Assert.Equal("quiet", settings.Battery.Id);
    }

    [Fact]
    public void Settings_read_the_profiles_and_the_power_mode_pairing()
    {
        var settings = Parse("""
            {
              "pairWindowsPowerMode": false,
              "profiles": [{ "id": "mine", "name": "Desk", "mode": "balanced", "cooling": "max", "cpu": "3800" }],
              "powerSource": { "mode": "switch", "pluggedIn": "mine", "battery": "balanced" }
            }
            """);

        Assert.True(settings.Switch);
        Assert.Equal(new GameProfile("mine", "Desk", "balanced", "max", "3800"), settings.PluggedIn);
        Assert.Equal(Balanced, settings.Battery);
        Assert.False(settings.PairWindowsPowerMode);
    }

    [Fact]
    public void An_unknown_profile_falls_back_to_that_sources_default()
    {
        var settings = Parse("""{ "powerSource": { "mode": "switch", "pluggedIn": "gone", "battery": "gone" } }""");

        Assert.Equal("performance", settings.PluggedIn.Id);
        Assert.Equal("quiet", settings.Battery.Id);
    }

    [Theory]
    [InlineData("""{ "powerSource": { "mode": "same" } }""")]
    [InlineData("""{ "powerSource": { "mode": 1 } }""")]
    [InlineData("""{ "powerSource": "switch" }""")]
    public void Anything_but_switch_keeps_the_same(string json)
    {
        Assert.False(Parse(json).Switch);
    }

    [Fact]
    public void Applying_uses_the_panels_steps_without_the_game_boost()
    {
        var desk = new MachineState(true, PerformanceMode.Highest, false, RuleOn, false, "100");

        var steps = PowerSourcePolicy.Steps(desk, Quiet, pairWindowsPowerMode: true);

        Assert.Equal(
            [
                "performance-mode low-power",
                $"auto-boost-set {JsonSerializer.Serialize(RuleOff, AgentProtocol.Json)}",
                "cpu-limit 80",
            ],
            Commands(steps));
    }

    [Fact]
    public void Applying_a_profile_already_in_place_only_names_the_mode_so_the_agent_keeps_it()
    {
        var quiet = new MachineState(true, PerformanceMode.LowPower, false, RuleOff, false, "80");

        Assert.Equal(["performance-mode low-power"], Commands(PowerSourcePolicy.Steps(quiet, Quiet, pairWindowsPowerMode: true)));
        Assert.Equal(["performance-mode low-power;firmware-only"], Commands(PowerSourcePolicy.Steps(quiet, Quiet, pairWindowsPowerMode: false)));
    }

    [Fact]
    public void Without_firmware_the_mode_is_not_sent()
    {
        var none = new MachineState(false, PerformanceMode.Unknown, false, null, false, "80");

        Assert.Empty(PowerSourcePolicy.Steps(none, Quiet, pairWindowsPowerMode: true));
    }

    [Fact]
    public void Messages_name_the_event_and_the_profile()
    {
        Assert.Equal("Unplugged: Quiet applied", PowerSourcePolicy.Applied(PowerSource.Battery, "Quiet", []));
        Assert.Equal("Plugged in: Performance applied", PowerSourcePolicy.Applied(PowerSource.PluggedIn, "Performance", []));
        Assert.Equal("Unplugged: Quiet applies when the game ends", PowerSourcePolicy.AfterGame(PowerSource.Battery, "Quiet"));
        Assert.Equal(
            "Unplugged: Quiet not fully applied. cpu-limit: refused.",
            PowerSourcePolicy.Applied(PowerSource.Battery, "Quiet", ["cpu-limit: refused"]));
    }
}

/// <summary>Game Mode's end lands on the current source's profile after a plug or unplug during the game.</summary>
public class GameModeEndingOnTests
{
    private static readonly AutoBoostSettings RuleOn = new(true, 88, 75);
    private static readonly AutoBoostSettings RuleOff = new(false, 88, 75);

    // Before the game: Balanced, rule on, CPU 99.
    private static readonly GameModeSnapshot Before =
        new("game", DateTimeOffset.UnixEpoch, PerformanceMode.Middle, false, true, false, "99");

    // During the game: Performance, Cooler Boost on, rule off, Turbo.
    private static readonly MachineState Playing = new(true, PerformanceMode.Highest, true, RuleOff, false, "100");

    private static string[] Commands(IEnumerable<AgentStep> steps) => steps.Select(s => $"{s.Command} {s.Arg}").ToArray();

    [Fact]
    public void Unplugged_during_a_game_ends_on_the_battery_profile()
    {
        var snapshot = Before.EndingOn(GameProfile.BuiltIn[2]); // Quiet: low-power, off, 80

        Assert.Equal("Quiet", snapshot.Profile);
        Assert.Equal(
            ["performance-mode low-power", "cooler-boost off", "cpu-limit 80"],
            Commands(GameModePlanner.Restore(snapshot, Playing, pairWindowsPowerMode: true)));
    }

    [Fact]
    public void Plugged_in_during_a_game_ends_on_the_plugged_in_profile()
    {
        var snapshot = Before.EndingOn(GameProfile.BuiltIn[0]); // Performance: highest, auto, 100

        Assert.Equal(
            [$"auto-boost-set {JsonSerializer.Serialize(RuleOn, AgentProtocol.Json)}", "cooler-boost off"],
            Commands(GameModePlanner.Restore(snapshot, Playing, pairWindowsPowerMode: true)));
    }

    [Fact]
    public void Max_cooling_ends_with_the_boost_on_by_hand()
    {
        var snapshot = Before.EndingOn(new GameProfile("mine", "Desk", "balanced", "max", "3800"));

        Assert.Equal(
            ["performance-mode balanced;firmware-only", "cpu-clock 3800"],
            Commands(GameModePlanner.Restore(snapshot, Playing, pairWindowsPowerMode: false)));
    }

    [Fact]
    public void A_profile_without_a_cpu_choice_keeps_the_cpu_from_before_the_game()
    {
        var snapshot = Before.EndingOn(new GameProfile("old", "Old", "low-power", "off", null));

        Assert.Equal("99", snapshot.Cpu);
    }

    [Fact]
    public void The_end_message_names_the_profile()
    {
        Assert.Equal("Game Mode off: Quiet applied", GameModeReport.Ended(true, [], "Quiet"));
        Assert.Equal("Game Mode off: earlier profile and Cooler Boost back", GameModeReport.Ended(true, []));
    }

    [Fact]
    public void A_saved_session_from_before_this_change_still_reads()
    {
        var json = """{"game":"g","startedAt":"2026-12-11T10:00:00+00:00","mode":"Middle","coolerBoost":false,"ruleEnabled":true,"ruleActive":false,"cpu":"99"}""";

        var snapshot = JsonSerializer.Deserialize<GameModeSnapshot>(json, AgentProtocol.Json)!;

        Assert.Null(snapshot.Profile);
        Assert.Equal(PerformanceMode.Middle, snapshot.Mode);
    }
}
