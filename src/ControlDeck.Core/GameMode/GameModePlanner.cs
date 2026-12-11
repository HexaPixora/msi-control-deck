using System.Globalization;
using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.GameMode;

/// <summary>One request to the agent, made with a command it already offers.</summary>
public sealed record AgentStep(string Command, string? Arg);

/// <summary>The settings Game Mode changes, as the agent reports them now.</summary>
public sealed record MachineState(
    bool FirmwareAvailable,
    PerformanceMode Mode,
    bool CoolerBoost,
    AutoBoostSettings? Rule,
    bool RuleActive,
    string? Cpu)
{
    public static MachineState From(StatusReport status)
    {
        var state = status.Firmware.State;
        var cpu = status.Cpu;
        return new MachineState(
            FirmwareAvailable: status.Firmware.Available && state is not null,
            Mode: state?.PerformanceMode ?? PerformanceMode.Unknown,
            CoolerBoost: state?.CoolerBoost ?? false,
            Rule: status.AutoBoost?.Settings,
            RuleActive: status.AutoBoost?.Active ?? false,
            Cpu: cpu?.Choice ?? LegacyChoice(cpu));
    }

    /// <summary>
    /// The CPU choice the power plan holds: a percentage ("99") or a steady clock
    /// ("3800"), as <see cref="ProcessorPlan.Choice"/> names it. An agent from
    /// before the steady clock sends no choice and no clock cap; then the processor
    /// state counts when mains and battery agree on an offered percentage.
    /// </summary>
    private static string? LegacyChoice(CpuStatus? cpu) =>
        cpu is { ClockCapAcMhz: null, ClockCapDcMhz: null, MaxStateAcPercent: { } ac } && ac == cpu.MaxStateDcPercent && ProcessorLimit.Percents.Contains(ac)
            ? ac.ToString(CultureInfo.InvariantCulture)
            : null;
}

/// <summary>
/// What was set before a game started, so it can be put back when the game ends.
/// <see cref="Profile"/> names the profile it was replaced with when the power
/// source changed during the game (null: the settings from before the game).
/// </summary>
public sealed record GameModeSnapshot(
    string Game,
    DateTimeOffset StartedAt,
    PerformanceMode Mode,
    bool CoolerBoost,
    bool RuleEnabled,
    bool RuleActive,
    string? Cpu,
    string? Profile = null)
{
    public static GameModeSnapshot Take(string game, MachineState now, DateTimeOffset at) =>
        new(game, at, now.Mode, now.CoolerBoost, now.Rule?.Enabled ?? false, now.RuleActive, now.Cpu);

    /// <summary>
    /// The same session, but ending on <paramref name="profile"/> instead of
    /// the settings from before the game. Cooling maps as the panel applies it:
    /// "max" is the boost on by hand, "auto" the temperature rule, "off" neither.
    /// A profile without a CPU choice keeps the CPU setting from before the game.
    /// </summary>
    public GameModeSnapshot EndingOn(GameProfile profile) => this with
    {
        Mode = GameModePlanner.ModeFromArg(profile.Mode) is var mode && mode != PerformanceMode.Unknown ? mode : Mode,
        CoolerBoost = profile.Cooling == "max",
        RuleEnabled = profile.Cooling == "auto",
        RuleActive = false,
        Cpu = GameModePlanner.CpuStep(profile.Cpu) is not null ? profile.Cpu : Cpu,
        Profile = profile.Name,
    };
}

/// <summary>
/// Works out which agent commands start and end Game Mode. Only commands the
/// panel already sends are used (performance mode, the automatic Cooler Boost
/// rule, Cooler Boost and the CPU cap), and a step is left out when the laptop
/// is already set that way. Mirrors <c>applyProfile</c> in ui/src/lib/profiles.ts.
/// A setting whose current value cannot be named (an unknown performance mode,
/// or a power plan that matches no offered CPU choice) is left alone, because
/// it could not be put back afterwards.
/// </summary>
public static class GameModePlanner
{
    public static IReadOnlyList<AgentStep> Start(MachineState now, GameProfile profile, bool boostAtStart, bool pairWindowsPowerMode)
    {
        var steps = new List<AgentStep>();
        if (now.FirmwareAvailable)
        {
            if (now.Mode != PerformanceMode.Unknown)
            {
                AddMode(steps, now, ModeFromArg(profile.Mode), pairWindowsPowerMode);
            }

            var wantRule = profile.Cooling == "auto";
            AddRule(steps, now, wantRule);

            // In "auto" the rule decides, except that Game Mode can switch the
            // boost on at once. The rule leaves a boost switched on by hand alone,
            // so it stays on for the whole game.
            bool? wantBoost = boostAtStart ? true : profile.Cooling switch
            {
                "max" => true,
                "off" => false,
                _ => now.CoolerBoost && !now.RuleActive ? false : null,
            };
            AddBoost(steps, now, wantBoost);
        }

        if (now.Cpu is not null)
        {
            AddCpu(steps, now, profile.Cpu);
        }

        return steps;
    }

    public static IReadOnlyList<AgentStep> Restore(GameModeSnapshot before, MachineState now, bool pairWindowsPowerMode)
    {
        var steps = new List<AgentStep>();
        if (now.FirmwareAvailable)
        {
            if (before.Mode != PerformanceMode.Unknown)
            {
                AddMode(steps, now, before.Mode, pairWindowsPowerMode);
            }

            AddRule(steps, now, before.RuleEnabled);

            // A boost the user had on by hand goes back on. Otherwise it goes off,
            // unless the temperature rule has it on right now: then the rule keeps
            // deciding, as it did before the game.
            bool? wantBoost = before.CoolerBoost && !before.RuleActive
                ? true
                : now.CoolerBoost && now.RuleActive && before.RuleEnabled ? null : false;
            AddBoost(steps, now, wantBoost);
        }

        AddCpu(steps, now, before.Cpu);
        return steps;
    }

    public static PerformanceMode ModeFromArg(string arg) => arg switch
    {
        "highest" => PerformanceMode.Highest,
        "balanced" => PerformanceMode.Middle,
        "low-power" => PerformanceMode.LowPower,
        _ => PerformanceMode.Unknown,
    };

    public static string? ArgFromMode(PerformanceMode mode) => mode switch
    {
        PerformanceMode.Highest => "highest",
        PerformanceMode.Middle => "balanced",
        PerformanceMode.LowPower => "low-power",
        _ => null,
    };

    /// <summary>The command that sets a CPU choice: cpu-limit for a percentage, cpu-clock for a steady clock; null for anything else.</summary>
    public static AgentStep? CpuStep(string? choice) =>
        ProcessorLimit.Parse(choice) is not null ? new AgentStep(AgentProtocol.CpuLimit, choice)
        : ProcessorLimit.ParseClock(choice) is { } mhz && mhz != ProcessorLimit.NoClockCap ? new AgentStep(AgentProtocol.CpuClock, choice)
        : null;

    private static void AddCpu(List<AgentStep> steps, MachineState now, string? choice)
    {
        if (choice != now.Cpu && CpuStep(choice) is { } step)
        {
            steps.Add(step);
        }
    }

    private static void AddMode(List<AgentStep> steps, MachineState now, PerformanceMode mode, bool pairWindowsPowerMode)
    {
        if (ArgFromMode(mode) is { } arg && now.Mode != mode)
        {
            steps.Add(new AgentStep(AgentProtocol.PerformanceMode, pairWindowsPowerMode ? arg : arg + ";firmware-only"));
        }
    }

    private static void AddRule(List<AgentStep> steps, MachineState now, bool enabled)
    {
        if (now.Rule is { } rule && rule.Enabled != enabled)
        {
            steps.Add(new AgentStep(AgentProtocol.AutoBoostSet, JsonSerializer.Serialize(rule with { Enabled = enabled }, AgentProtocol.Json)));
        }
    }

    private static void AddBoost(List<AgentStep> steps, MachineState now, bool? want)
    {
        if (want is { } on && now.CoolerBoost != on)
        {
            steps.Add(new AgentStep(AgentProtocol.CoolerBoost, on ? "on" : "off"));
        }
    }
}
