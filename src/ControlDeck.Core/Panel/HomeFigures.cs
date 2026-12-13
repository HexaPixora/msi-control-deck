using System.Globalization;
using ControlDeck.Core.Device;
using ControlDeck.Core.Models;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Panel;

public enum Tone
{
    Normal,
    Ok,
    Warn,
    Bad,
}

/// <summary>One of Home's small cards: a large figure, what it means, a bar and a line under it.</summary>
public sealed record CardFigures(string Value, string Rest, double Percent, Tone Tone, string Detail);

/// <summary>What the BIOS reports about the graphics switch. Modes: 0 MSHybrid, 1 Discrete, 2 Integrated.</summary>
public sealed record GraphicsMode(
    bool Available, bool SwitchSupported, int CurrentMode, int RequestedMode, bool IntegratedSupported = false, bool DiscreteSupported = false, string? Error = null)
{
    /// <summary>The modes offered: the number, the agent's argument, the name and what it means. Discrete is never offered.</summary>
    public static IReadOnlyList<(int Id, string Arg, string Name, string Hint)> Offered { get; } =
    [
        (0, "hybrid", "MSHybrid", "Switches between Intel and NVIDIA graphics automatically."),
        (2, "integrated", "Integrated", "Intel graphics only. NVIDIA is off, for longer battery life."),
    ];

    public bool Usable => Available && SwitchSupported;

    public bool Pending => Available && SwitchSupported && RequestedMode != CurrentMode;

    public string Text => !Available || !SwitchSupported ? "Not available" : Pending ? $"{Name(RequestedMode)} after shutdown" : Name(CurrentMode);

    public static string Name(int mode) => mode switch { 0 => "MSHybrid", 1 => "Discrete", 2 => "Integrated", _ => $"Mode {mode}" };
}

/// <summary>Turns the agent's reports into the lines Home shows, worded as in the web window.</summary>
public static class HomeFigures
{
    public static Tone Temperature(int celsius) => celsius >= 90 ? Tone.Bad : celsius >= 80 ? Tone.Warn : Tone.Normal;

    public static CardFigures Memory(MemoryOverview memory)
    {
        var percent = memory.TotalBytes > 0 ? memory.UsedBytes * 100d / memory.TotalBytes : 0;
        return new CardFigures(
            PanelText.Bytes(memory.UsedBytes),
            $"of {PanelText.Bytes(memory.TotalBytes)} in use",
            percent,
            percent >= 90 ? Tone.Bad : percent >= 75 ? Tone.Warn : Tone.Normal,
            $"Committed {PanelText.Bytes(memory.CommitUsedBytes)} of {PanelText.Bytes(memory.CommitLimitBytes)} · cache {PanelText.Bytes(memory.SystemCacheBytes)}");
    }

    public static CardFigures Battery(BatteryReport? battery)
    {
        if (battery is not { Present: true, RemainingWh: { } left, FullChargeCapacityWh: > 0 and { } full })
        {
            return new CardFigures("—", "level unknown", 0, Tone.Ok, battery?.Error ?? "Windows reports no battery.");
        }

        var percent = (int)Math.Min(100, Math.Round(left / full * 100, MidpointRounding.AwayFromZero));
        var rate = battery.RateWatts is { } watts && (battery.Charging || battery.Discharging)
            ? $" at {Math.Abs(watts).ToString("0", CultureInfo.InvariantCulture)} W"
            : "";
        var now = battery.Charging ? "charging" + rate : battery.PluggedIn ? "plugged in, not charging" : "on battery" + rate;
        string?[] details =
        [
            battery.WearPercent is { } wear ? $"Wear {wear.ToString("0", CultureInfo.InvariantCulture)}%" : null,
            battery.Charging && battery.MinutesToFull is > 0 and { } toFull ? PanelText.Minutes(toFull) + " to go"
                : battery.Discharging && battery.MinutesToEmpty is > 0 and { } toEmpty ? PanelText.Minutes(toEmpty) + " left"
                : null,
        ];
        var detail = string.Join(" · ", details.Where(d => d is not null));
        return new CardFigures($"{percent}%", now, percent, percent <= 15 && !battery.PluggedIn ? Tone.Warn : Tone.Ok, detail.Length > 0 ? detail : "Windows reports only the level.");
    }

    public static CardFigures Storage(DeviceInfoReport? report, bool answered)
    {
        var volumes = report?.Drives.SelectMany(d => d.Volumes).ToArray() ?? [];
        var size = volumes.Sum(v => (double)v.SizeBytes);
        var free = volumes.Sum(v => (double)v.FreeBytes);
        if (size <= 0)
        {
            return new CardFigures("—", "", 0, Tone.Normal, answered ? "Drive details are unavailable." : "Reading the drives…");
        }

        var tone = volumes.Any(v => v.Verdict == DriveVerdict.Bad) ? Tone.Bad : volumes.Any(v => v.Verdict == DriveVerdict.Warn) ? Tone.Warn : Tone.Normal;
        return new CardFigures(
            PanelText.Bytes(free),
            $"free of {PanelText.Bytes(size)}",
            (1 - free / size) * 100,
            tone,
            string.Join(" · ", volumes.Select(v => $"{v.Letter} {PanelText.Bytes(v.FreeBytes)} free")));
    }

    /// <summary>The worst verdict over all drives as a badge, or null without drives.</summary>
    public static (string Label, Tone Tone)? DriveBadge(DeviceInfoReport? report)
    {
        if (report is not { Drives.Count: > 0 })
        {
            return null;
        }

        return report.Drives.Any(d => d.Verdict == DriveVerdict.Bad) ? ("Act now", Tone.Bad)
            : report.Drives.Any(d => d.Verdict == DriveVerdict.Warn) ? ("Needs a look", Tone.Warn)
            : ("Healthy", Tone.Ok);
    }

    /// <summary>The small note beside "Cooling", and whether the boost is on.</summary>
    public static (string Text, Tone Tone) CoolingNote(StatusReport status) =>
        status.Firmware.State is not { } state ? ("", Tone.Normal)
        : state.CoolerBoost ? ("Cooler Boost on", Tone.Ok)
        : status.AutoBoost is { Settings.Enabled: true } rule ? ($"Boost at {rule.Settings.OnAtC} °C", Tone.Normal)
        : state.FanMode == Firmware.FanMode.Advanced ? ("Fan follows a curve", Tone.Normal)
        : ("", Tone.Normal);

    /// <summary>"Plugged in", "On battery · Quiet", "Plugged in · Game Mode" or "On battery · changed by hand".</summary>
    public static string PowerSource(StatusReport status, PowerSourceSettings settings, bool gameModeActive)
    {
        if (status.Battery is not { } battery)
        {
            return "Unknown";
        }

        var source = battery.PluggedIn ? "Plugged in" : "On battery";
        if (!settings.Switch)
        {
            return source;
        }

        if (gameModeActive)
        {
            return source + " · Game Mode";
        }

        var profile = settings.ProfileFor(battery.PluggedIn ? Power.PowerSource.PluggedIn : Power.PowerSource.Battery);
        return PanelChoices.IsActive(profile, status) ? $"{source} · {profile.Name}" : source + " · changed by hand";
    }
}
