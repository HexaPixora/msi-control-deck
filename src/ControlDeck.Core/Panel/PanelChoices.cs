using System.Globalization;
using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;

namespace ControlDeck.Core.Panel;

/// <summary>One button of a choice: its value, its text and what it means.</summary>
public sealed record Choice(string Value, string Label, string Hint);

/// <summary>
/// The everyday choices: what is offered, which one is set now, and the agent
/// commands that set another. The same choices, commands and order as
/// ui/src/lib/profiles.ts. A step is left out when the laptop is already set
/// that way. Run the steps in order and stop at the first that fails.
/// </summary>
public static class PanelChoices
{
    public static IReadOnlyList<Choice> Modes { get; } =
    [
        new("highest", "Extreme", "Full performance, Windows power mode Best performance"),
        new("balanced", "Balanced", "Middle performance, Windows power mode Balanced"),
        new("low-power", "Super Battery", "Low power and quieter, Windows power mode Best power efficiency"),
    ];

    public static IReadOnlyList<Choice> Coolings { get; } =
    [
        new("off", "Normal", "Cooler Boost off. Fans follow the firmware, or your fan curve."),
        new("auto", "Auto", "Cooler Boost turns on and off by temperature."),
        new("max", "Max", "Cooler Boost on all the time."),
    ];

    /// <summary>Turbo down to the base clock.</summary>
    public static IReadOnlyList<Choice> CpuMain { get; } =
    [
        new("100", "Turbo", "No cap. The CPU may boost as high as heat allows. Fastest, hottest."),
        new("4200", "4.2 GHz", "Boosts up to 4.2 GHz and no higher. Trims the hottest spikes."),
        new("3800", "3.8 GHz", "Boosts up to 3.8 GHz. Steadier clocks for games, less heat throttling."),
        new("3400", "3.4 GHz", "Boosts up to 3.4 GHz. Steadiest and coolest of the clock caps."),
        new("99", "Base", "No turbo: stays at or below the base clock. Much cooler and quieter, a little slower."),
    ];

    public static IReadOnlyList<Choice> CpuBelowBase { get; } =
    [
        new("80", "80%", "Capped at 80% of the base clock."),
        new("60", "60%", "Capped at 60% of the base clock. Coolest, for light work."),
    ];

    public static IReadOnlyList<Choice> Charges { get; } =
    [
        new("100", "100%", "MSI: Best for Mobility. Charges to full."),
        new("80", "80%", "MSI: Balanced. Stops charging at 80%."),
        new("60", "60%", "MSI: Best for Battery. Stops at 60%, for a laptop that is nearly always plugged in."),
    ];

    public static string Label(IReadOnlyList<Choice> choices, string value) => choices.FirstOrDefault(c => c.Value == value)?.Label ?? value;

    public static string? CurrentMode(StatusReport status) => GameModePlanner.ArgFromMode(status.Firmware.State?.PerformanceMode ?? PerformanceMode.Unknown);

    public static string? CurrentCooling(StatusReport status) =>
        status.Firmware.State is not { } state ? null
        : status.AutoBoost?.Settings.Enabled == true ? "auto"
        : state.CoolerBoost ? "max" : "off";

    public static string? CurrentCpu(StatusReport status) => MachineState.From(status).Cpu;

    public static string? CurrentCharge(StatusReport status)
    {
        var percent = status.Firmware.State?.ChargeLimitPercent?.ToString(CultureInfo.InvariantCulture);
        return Charges.Any(c => c.Value == percent) ? percent : null;
    }

    public static bool IsActive(GameProfile profile, StatusReport status) =>
        CurrentMode(status) == profile.Mode &&
        CurrentCooling(status) == profile.Cooling &&
        (profile.Cpu is null || CurrentCpu(status) == profile.Cpu);

    public static IReadOnlyList<AgentStep> SetMode(string mode, StatusReport status, bool pairWindowsPowerMode) =>
        CurrentMode(status) == mode ? [] : [new AgentStep(AgentProtocol.PerformanceMode, pairWindowsPowerMode ? mode : mode + ";firmware-only")];

    public static IReadOnlyList<AgentStep> SetCooling(string cooling, StatusReport status)
    {
        var steps = new List<AgentStep>();
        var boostOn = status.Firmware.State?.CoolerBoost ?? false;
        var rule = status.AutoBoost;
        var wantRule = cooling == "auto";
        if (rule is not null && rule.Settings.Enabled != wantRule)
        {
            steps.Add(new AgentStep(AgentProtocol.AutoBoostSet, JsonSerializer.Serialize(rule.Settings with { Enabled = wantRule }, AgentProtocol.Json)));
        }

        // In auto the rule decides; a boost that was switched on by hand is handed back first.
        if (wantRule && (!boostOn || rule?.Active == true))
        {
            return steps;
        }

        var wantBoost = cooling == "max";
        if (boostOn != wantBoost)
        {
            steps.Add(new AgentStep(AgentProtocol.CoolerBoost, wantBoost ? "on" : "off"));
        }

        return steps;
    }

    /// <summary>The cooling the full fan speed switch sets: Max, or from Max the choice that was set before it.</summary>
    public static string ToggleFullFan(string? current, string? before) =>
        current != "max" ? "max" : before is "auto" or "off" ? before : "off";

    public static IReadOnlyList<AgentStep> SetCpu(string cpu, StatusReport status) =>
        CurrentCpu(status) != cpu && GameModePlanner.CpuStep(cpu) is { } step ? [step] : [];

    public static IReadOnlyList<AgentStep> SetCharge(string charge, StatusReport status) =>
        CurrentCharge(status) == charge ? [] : [new AgentStep(AgentProtocol.ChargeLimit, charge)];

    public static IReadOnlyList<AgentStep> SetProfile(GameProfile profile, StatusReport status, bool pairWindowsPowerMode) =>
    [
        .. SetMode(profile.Mode, status, pairWindowsPowerMode),
        .. SetCooling(profile.Cooling, status),
        .. profile.Cpu is { } cpu ? SetCpu(cpu, status) : [],
    ];

    /// <summary>"Turbo", "Up to 3.8 GHz", "Base clock", "80% of base".</summary>
    public static string? CpuName(string? cpu) => cpu switch
    {
        "100" => "Turbo",
        "99" => "Base clock",
        "80" or "60" => cpu + "% of base",
        "4200" or "3800" or "3400" => "Up to " + Label(CpuMain, cpu),
        _ => null,
    };

    /// <summary>The change message: "CPU speed: up to 3.8 GHz".</summary>
    public static string CpuMessage(string cpu)
    {
        var name = CpuName(cpu) ?? cpu;
        return "CPU speed: " + (cpu == "100" ? name : char.ToLowerInvariant(name[0]) + name[1..]);
    }

    /// <summary>What the chosen CPU speed means on this laptop, under the buttons.</summary>
    public static string CpuHint(string? cpu, int? baseMhz)
    {
        if (cpu == "99" && baseMhz is { } mhz)
        {
            return $"No turbo: stays at or below the {(mhz / 1000d).ToString("0.0", CultureInfo.InvariantCulture)} GHz base clock. Much cooler and quieter, a little slower.";
        }

        return CpuMain.Concat(CpuBelowBase).FirstOrDefault(c => c.Value == cpu)?.Hint ?? "Windows holds a setting not offered here. Pick one to replace it.";
    }

    /// <summary>"Balanced · Auto cooling · Base clock", for a profile's tooltip.</summary>
    public static string Describe(GameProfile profile)
    {
        var text = $"{Label(Modes, profile.Mode)} · {Label(Coolings, profile.Cooling)} cooling";
        return CpuName(profile.Cpu) is { } cpu ? $"{text} · {cpu}" : text;
    }
}
