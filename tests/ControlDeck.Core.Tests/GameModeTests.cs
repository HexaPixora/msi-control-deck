using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

public class GameModePlannerTests
{
    private static readonly AutoBoostSettings RuleOn = new(true, 88, 75);
    private static readonly AutoBoostSettings RuleOff = new(false, 88, 75);
    private static readonly GameProfile Performance = GameProfile.BuiltIn[0]; // highest, auto, 100

    private static MachineState Desk(
        PerformanceMode mode = PerformanceMode.Middle,
        bool boost = false,
        AutoBoostSettings? rule = null,
        bool ruleActive = false,
        string? cpu = "99",
        bool firmware = true) =>
        new(firmware, mode, boost, rule ?? RuleOff, ruleActive, cpu);

    private static string[] Commands(IEnumerable<AgentStep> steps) => steps.Select(s => $"{s.Command} {s.Arg}").ToArray();

    [Fact]
    public void Start_applies_the_profile_and_turns_the_boost_on_at_once()
    {
        var steps = GameModePlanner.Start(Desk(), Performance, boostAtStart: true, pairWindowsPowerMode: true);

        Assert.Equal(
            [
                "performance-mode highest",
                $"auto-boost-set {JsonSerializer.Serialize(RuleOn, AgentProtocol.Json)}",
                "cooler-boost on",
                "cpu-limit 100",
            ],
            Commands(steps));
    }

    [Fact]
    public void Start_leaves_out_what_is_already_set()
    {
        var ready = Desk(PerformanceMode.Highest, boost: true, rule: RuleOn, cpu: "100");
        Assert.Empty(GameModePlanner.Start(ready, Performance, boostAtStart: true, pairWindowsPowerMode: true));
    }

    [Fact]
    public void Start_keeps_the_windows_power_mode_when_the_user_asked_for_firmware_only()
    {
        var steps = GameModePlanner.Start(Desk(), Performance, boostAtStart: false, pairWindowsPowerMode: false);
        Assert.Contains("performance-mode highest;firmware-only", Commands(steps));
    }

    [Fact]
    public void Without_boost_at_start_an_auto_profile_leaves_the_boost_to_the_rule()
    {
        var steps = GameModePlanner.Start(Desk(), Performance, boostAtStart: false, pairWindowsPowerMode: true);
        Assert.DoesNotContain(steps, s => s.Command == AgentProtocol.CoolerBoost);
    }

    [Fact]
    public void Without_firmware_only_the_cpu_cap_is_set()
    {
        var steps = GameModePlanner.Start(Desk(firmware: false), Performance, boostAtStart: true, pairWindowsPowerMode: true);
        Assert.Equal(["cpu-limit 100"], Commands(steps));
    }

    [Fact]
    public void A_profile_without_a_cpu_cap_leaves_it_alone()
    {
        var profile = new GameProfile("old", "Old", "highest", "max", null);
        var steps = GameModePlanner.Start(Desk(cpu: "60"), profile, boostAtStart: true, pairWindowsPowerMode: true);
        Assert.DoesNotContain(steps, s => s.Command == AgentProtocol.CpuLimit);
    }

    [Fact]
    public void Restore_puts_back_mode_rule_boost_and_cpu()
    {
        var before = Desk(PerformanceMode.LowPower, boost: false, rule: RuleOff, cpu: "80");
        var snapshot = GameModeSnapshot.Take("C:\\Games\\game.exe", before, DateTimeOffset.UnixEpoch);
        var during = Desk(PerformanceMode.Highest, boost: true, rule: RuleOn, cpu: "100");

        var steps = GameModePlanner.Restore(snapshot, during, pairWindowsPowerMode: true);

        Assert.Equal(
            [
                "performance-mode low-power",
                $"auto-boost-set {JsonSerializer.Serialize(RuleOff, AgentProtocol.Json)}",
                "cooler-boost off",
                "cpu-limit 80",
            ],
            Commands(steps));
    }

    [Fact]
    public void Start_then_restore_round_trips_to_the_same_state()
    {
        var before = Desk(PerformanceMode.Middle, boost: false, rule: RuleOn, cpu: "99");
        var snapshot = GameModeSnapshot.Take("game", before, DateTimeOffset.UnixEpoch);
        var during = Apply(before, GameModePlanner.Start(before, Performance, boostAtStart: true, pairWindowsPowerMode: true));
        var after = Apply(during, GameModePlanner.Restore(snapshot, during, pairWindowsPowerMode: true));

        Assert.Equal(before with { }, after);
    }

    [Fact]
    public void A_boost_the_user_had_on_by_hand_goes_back_on()
    {
        var snapshot = GameModeSnapshot.Take("game", Desk(boost: true, rule: RuleOff), DateTimeOffset.UnixEpoch);
        var steps = GameModePlanner.Restore(snapshot, Desk(boost: false, rule: RuleOff), pairWindowsPowerMode: true);
        Assert.Contains("cooler-boost on", Commands(steps));
    }

    [Fact]
    public void A_boost_the_rule_had_on_is_handed_back_to_the_rule()
    {
        // Before: the rule had switched the boost on. During the game Game Mode
        // kept it on by hand, so the rule no longer counts it as its own.
        var snapshot = GameModeSnapshot.Take("game", Desk(boost: true, rule: RuleOn, ruleActive: true), DateTimeOffset.UnixEpoch);
        var steps = GameModePlanner.Restore(snapshot, Desk(boost: true, rule: RuleOn, ruleActive: false), pairWindowsPowerMode: true);
        Assert.Equal(["cooler-boost off"], Commands(steps));
    }

    [Fact]
    public void A_boost_the_rule_holds_now_stays_with_the_rule()
    {
        var snapshot = GameModeSnapshot.Take("game", Desk(boost: false, rule: RuleOn), DateTimeOffset.UnixEpoch);
        var steps = GameModePlanner.Restore(snapshot, Desk(boost: true, rule: RuleOn, ruleActive: true), pairWindowsPowerMode: true);
        Assert.DoesNotContain(steps, s => s.Command == AgentProtocol.CoolerBoost);
    }

    [Fact]
    public void An_unknown_mode_or_mixed_cpu_cap_is_not_restored()
    {
        var before = new MachineState(true, PerformanceMode.Unknown, false, RuleOff, false, null);
        var snapshot = GameModeSnapshot.Take("game", before, DateTimeOffset.UnixEpoch);
        var steps = GameModePlanner.Restore(snapshot, Desk(PerformanceMode.Highest, cpu: "100"), pairWindowsPowerMode: true);
        Assert.Empty(steps);
    }

    [Fact]
    public void Every_step_is_a_command_the_tray_app_already_sends()
    {
        var steps = GameModePlanner.Start(Desk(), Performance, true, true)
            .Concat(GameModePlanner.Restore(GameModeSnapshot.Take("g", Desk(boost: true), DateTimeOffset.UnixEpoch), Desk(PerformanceMode.Highest, rule: RuleOn, cpu: "100"), true));
        Assert.All(steps, s => Assert.Contains(s.Command, AgentProtocol.ChangeCommands));
    }

    [Fact]
    public void A_steady_clock_profile_uses_cpu_clock_and_restores_the_percentage()
    {
        var clock = new GameProfile("c", "Steady", "highest", "auto", "3800");
        var before = Desk(cpu: "99");
        Assert.Contains("cpu-clock 3800", Commands(GameModePlanner.Start(before, clock, true, true)));

        var snapshot = GameModeSnapshot.Take("game", before, DateTimeOffset.UnixEpoch);
        Assert.Contains("cpu-limit 99", Commands(GameModePlanner.Restore(snapshot, Desk(cpu: "3800"), true)));
    }

    [Fact]
    public void What_could_not_be_put_back_is_not_changed()
    {
        // A power plan left mixed by an older version (E-cores 99, P-cores 100) matches no choice,
        // and an unknown mode has no command: Game Mode leaves both as they are.
        var mixed = new MachineState(true, PerformanceMode.Unknown, false, RuleOff, false, null);
        var steps = Commands(GameModePlanner.Start(mixed, Performance, boostAtStart: true, pairWindowsPowerMode: true));
        Assert.Equal(["cooler-boost on"], steps.Where(s => !s.StartsWith("auto-boost-set", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_steady_clock_set_before_the_game_comes_back()
    {
        var snapshot = GameModeSnapshot.Take("game", Desk(cpu: "3400"), DateTimeOffset.UnixEpoch);
        Assert.Contains("cpu-clock 3400", Commands(GameModePlanner.Restore(snapshot, Desk(cpu: "100"), true)));
    }

    [Theory]
    [InlineData("100", "cpu-limit")]
    [InlineData("60", "cpu-limit")]
    [InlineData("4200", "cpu-clock")]
    [InlineData("3400", "cpu-clock")]
    [InlineData("0", null)]
    [InlineData("2000", null)]
    [InlineData(null, null)]
    public void Each_cpu_choice_has_its_command(string? choice, string? command) =>
        Assert.Equal(command, GameModePlanner.CpuStep(choice)?.Command);

    [Fact]
    public void The_cpu_choice_comes_from_the_agent_or_from_an_older_agents_processor_state()
    {
        static StatusReport With(CpuStatus cpu) => new(new FirmwareStatus(false, "x", null, null), new MemoryOverview(1, 1, 1, 1, 1), 1, "1", false, null, cpu);

        Assert.Equal("3800", MachineState.From(With(new CpuStatus(100, 100, null, null, null, null, "3800", 3800, 3800))).Cpu);
        Assert.Equal("99", MachineState.From(With(new CpuStatus(99, 99, null, null, null, null))).Cpu);
        // A newer agent that names no choice: the plan is mixed, so nothing is restored.
        Assert.Null(MachineState.From(With(new CpuStatus(99, 99, null, null, null, null, null, 0, 0))).Cpu);
    }

    /// <summary>What the agent would report after these steps.</summary>
    private static MachineState Apply(MachineState state, IEnumerable<AgentStep> steps)
    {
        foreach (var step in steps)
        {
            state = step.Command switch
            {
                AgentProtocol.PerformanceMode => state with { Mode = GameModePlanner.ModeFromArg(step.Arg!.Split(';')[0]) },
                AgentProtocol.AutoBoostSet => state with { Rule = JsonSerializer.Deserialize<AutoBoostSettings>(step.Arg!, AgentProtocol.Json) },
                AgentProtocol.CoolerBoost => state with { CoolerBoost = step.Arg == "on" },
                AgentProtocol.CpuLimit or AgentProtocol.CpuClock => state with { Cpu = step.Arg },
                _ => throw new InvalidOperationException(step.Command),
            };
        }

        return state;
    }
}

public class GameWatchTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;
    private const string Game = @"C:\Games\Game\game.exe";
    private const string Other = @"D:\Games\Other\other.exe";

    [Fact]
    public void Starts_once_and_ends_once_after_the_grace_period()
    {
        var watch = new GameWatch(TimeSpan.FromSeconds(10));

        Assert.Equal(GameWatchEvent.None, watch.Update([], T0));
        Assert.Equal(GameWatchEvent.Started, watch.Update([Game], T0.AddSeconds(3)));
        Assert.Equal(GameWatchEvent.None, watch.Update([Game], T0.AddSeconds(6)));
        Assert.Equal(Game, watch.Active);

        Assert.Equal(GameWatchEvent.None, watch.Update([], T0.AddSeconds(9)));
        Assert.Equal(GameWatchEvent.None, watch.Update([], T0.AddSeconds(15)));
        Assert.Equal(GameWatchEvent.Ended, watch.Update([], T0.AddSeconds(19)));
        Assert.Null(watch.Active);
        Assert.Equal(GameWatchEvent.None, watch.Update([], T0.AddSeconds(22)));
    }

    [Fact]
    public void A_game_that_restarts_within_the_grace_period_keeps_the_session()
    {
        var watch = new GameWatch(TimeSpan.FromSeconds(10));
        watch.Update([Game], T0);
        Assert.Equal(GameWatchEvent.None, watch.Update([], T0.AddSeconds(3)));
        Assert.Equal(GameWatchEvent.None, watch.Update([Game], T0.AddSeconds(8)));
        // The missing time starts over after the game came back.
        Assert.Equal(GameWatchEvent.None, watch.Update([], T0.AddSeconds(11)));
        Assert.Equal(GameWatchEvent.None, watch.Update([], T0.AddSeconds(20)));
        Assert.Equal(GameWatchEvent.Ended, watch.Update([], T0.AddSeconds(21)));
    }

    [Fact]
    public void A_second_listed_game_carries_the_session_on()
    {
        var watch = new GameWatch(TimeSpan.FromSeconds(10));
        watch.Update([Game], T0);
        Assert.Equal(GameWatchEvent.None, watch.Update([Game, Other], T0.AddSeconds(3)));
        Assert.Equal(GameWatchEvent.None, watch.Update([Other], T0.AddSeconds(6)));
        Assert.Equal(Other, watch.Active);
    }

    [Fact]
    public void A_resumed_session_ends_when_no_game_is_running()
    {
        var watch = new GameWatch(TimeSpan.Zero);
        watch.Resume(Game);
        Assert.Equal(GameWatchEvent.Ended, watch.Update([], T0));
    }

    [Fact]
    public void Stop_ends_an_open_session_only()
    {
        var watch = new GameWatch(TimeSpan.FromSeconds(10));
        Assert.Equal(GameWatchEvent.None, watch.Stop());
        watch.Update([Game], T0);
        Assert.Equal(GameWatchEvent.Ended, watch.Stop());
    }
}

public class GpuPreferenceTests
{
    [Theory]
    [InlineData(null, "GpuPreference=2;")]
    [InlineData("", "GpuPreference=2;")]
    [InlineData("GpuPreference=1;", "GpuPreference=2;")]
    [InlineData("GpuPreference=0;", "GpuPreference=2;")]
    [InlineData("SwapEffectUpgradeEnable=1;", "GpuPreference=2;SwapEffectUpgradeEnable=1;")]
    [InlineData("SwapEffectUpgradeEnable=1;GpuPreference=1;AutoHDREnable=1;", "SwapEffectUpgradeEnable=1;GpuPreference=2;AutoHDREnable=1;")]
    [InlineData("VRROptimizeEnable=0", "GpuPreference=2;VRROptimizeEnable=0;")]
    [InlineData("AppStatus=4096;", "GpuPreference=2;AppStatus=4096;")]
    public void Sets_high_performance_and_keeps_other_values(string? existing, string expected) =>
        Assert.Equal(expected, GpuPreference.WithHighPerformance(existing));

    [Theory]
    [InlineData("GpuPreference=2;")]
    [InlineData("SwapEffectUpgradeEnable=1;GpuPreference=2;")]
    [InlineData("gpupreference=2")]
    public void Nothing_to_write_when_already_set(string existing) =>
        Assert.Null(GpuPreference.WithHighPerformance(existing));
}

public class GameModeSettingsTests
{
    private static JsonElement Root(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Missing_settings_mean_off()
    {
        var settings = GameModeSettings.Parse(Root("{}"));
        Assert.False(settings.Enabled);
        Assert.False(settings.ShutDownWsl);
        Assert.False(settings.FreeMemory);
        Assert.Empty(settings.CloseApps);
    }

    [Fact]
    public void Reads_prep_and_a_custom_profile()
    {
        var settings = GameModeSettings.Parse(Root("""
            {
              "pairWindowsPowerMode": false,
              "profiles": [{ "id": "custom-1", "name": "Gaming", "mode": "balanced", "cooling": "max", "cpu": "99" }],
              "gameMode": {
                "enabled": true,
                "profileId": "custom-1",
                "boostAtStart": false,
                "shutDownWsl": true,
                "freeMemory": true,
                "closeApps": [{ "key": "C:\\Apps\\slack.exe", "name": "Slack" }, { "name": "no key" }]
              }
            }
            """));

        Assert.True(settings.Enabled);
        Assert.Equal(new GameProfile("custom-1", "Gaming", "balanced", "max", "99"), settings.Profile);
        Assert.False(settings.BoostAtStart);
        Assert.True(settings.PreferDiscreteGpu);
        Assert.True(settings.ShutDownWsl);
        Assert.True(settings.FreeMemory);
        Assert.Equal([new CloseAppEntry(@"C:\Apps\slack.exe", "Slack")], settings.CloseApps);
        Assert.False(settings.PairWindowsPowerMode);
    }

    [Theory]
    [InlineData("""{ "gameMode": { "profileId": "quiet" } }""", "quiet")]
    [InlineData("""{ "gameMode": { "profileId": "gone" } }""", "performance")]
    [InlineData("""{ "profiles": [{ "id": "bad", "mode": "turbo", "cooling": "auto" }], "gameMode": { "profileId": "bad" } }""", "performance")]
    public void Unknown_or_invalid_profiles_fall_back_to_performance(string json, string expectedId) =>
        Assert.Equal(expectedId, GameModeSettings.Parse(Root(json)).Profile.Id);

    [Fact]
    public void A_cpu_choice_game_mode_does_not_know_is_left_alone()
    {
        // A value from a later version keeps the rest of the profile.
        var settings = GameModeSettings.Parse(Root("""
            { "profiles": [{ "id": "c", "name": "Clock", "mode": "highest", "cooling": "max", "cpu": "2000" }], "gameMode": { "profileId": "c" } }
            """));
        Assert.Equal(new GameProfile("c", "Clock", "highest", "max", null), settings.Profile);
    }

    [Fact]
    public void A_steady_clock_profile_keeps_its_clock()
    {
        var settings = GameModeSettings.Parse(Root("""
            { "profiles": [{ "id": "c", "name": "Steady", "mode": "highest", "cooling": "auto", "cpu": "3800" }], "gameMode": { "profileId": "c" } }
            """));
        Assert.Equal("3800", settings.Profile.Cpu);
    }

    [Theory]
    [InlineData(@"C:\Games\a.exe", true)]
    [InlineData(@"relative\b.exe", false)]
    [InlineData(@"C:\Games\c.bat", false)]
    public void Only_full_exe_paths_get_a_graphics_preference(string path, bool expected) =>
        Assert.Equal(expected, GameModeSettings.IsExecutablePath(path));

    [Fact]
    public void Built_in_profiles_match_the_ui()
    {
        // ui/src/lib/profiles.ts builtInProfiles
        Assert.Equal(
            ["performance highest auto 100", "balanced balanced auto 99", "quiet low-power off 80"],
            GameProfile.BuiltIn.Select(p => $"{p.Id} {p.Mode} {p.Cooling} {p.Cpu}"));
        Assert.All(GameProfile.BuiltIn, p => Assert.True(p.IsValid));
    }
}

public class GameModeReportTests
{
    [Fact]
    public void Start_message_names_the_game_profile_and_steps() =>
        Assert.Equal(
            "Game Mode on for Cyberpunk 2077: Performance, Cooler Boost on, WSL shut down",
            GameModeReport.Started("Cyberpunk 2077", "Performance", true, ["WSL shut down"], []));

    [Fact]
    public void Problems_follow_the_message() =>
        Assert.Equal(
            "Game Mode on for game. The background service did not answer.",
            GameModeReport.Started("game", null, false, [], ["The background service did not answer"]));

    [Fact]
    public void End_message_says_what_came_back()
    {
        Assert.Equal("Game Mode off: earlier profile and Cooler Boost back", GameModeReport.Ended(true, []));
        Assert.Equal("Game Mode off", GameModeReport.Ended(false, []));
    }
}
