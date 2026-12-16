using ControlDeck.Core.Panel;

namespace ControlDeck.Core.Power;

public enum CalibrationStep
{
    /// <summary>To 100%, so that the count starts from a known point.</summary>
    Charge,

    /// <summary>On battery, down to <see cref="CalibrationRun.LowPercent"/>.</summary>
    Drain,

    /// <summary>Back to 100%: now the battery knows what fits between the two ends.</summary>
    Recharge,
}

public enum CalibrationEvent
{
    None,
    Unplug,
    PlugIn,
    Finished,

    /// <summary>The user set a charge limit meanwhile, so the battery can no longer fill up.</summary>
    LimitChanged,

    /// <summary>Not finished within <see cref="CalibrationRun.GiveUpAfter"/>.</summary>
    Expired,
}

/// <summary>What the last calibration found. The capacities are what the battery reported before and after.</summary>
public sealed record CalibrationResult(DateTimeOffset At, double Hours, double? BeforeWh, double? AfterWh);

/// <summary>
/// A calibration under way: charge to full, drain on battery, charge to full.
/// MSI's own tool does the same, but drains with the charger connected by
/// setting a firmware register. Control Deck asks the user to unplug instead,
/// so the charge limit is the only thing it changes.
/// </summary>
/// <param name="LowPercent">Where the draining ends.</param>
/// <param name="FullReadings">How many readings in a row said "full".</param>
/// <param name="ToldAt">When the user was last asked to plug in or unplug.</param>
public sealed record CalibrationRun(
    CalibrationStep Step,
    DateTimeOffset StartedAt,
    double? BeforeWh,
    int LowPercent,
    int FullReadings = 0,
    DateTimeOffset? ToldAt = null)
{
    /// <summary>MSI's tool drains to 8% too.</summary>
    public const int UsualLowPercent = 8;

    /// <summary>Right after the charger goes in, the battery says "not charging" for a moment.</summary>
    public const int FullReadingsNeeded = 3;

    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);

    /// <summary>An empty battery should not wait for one missed notification.</summary>
    public static readonly TimeSpan RemindEvery = TimeSpan.FromMinutes(5);

    /// <summary>Above the level at which Windows puts the laptop to sleep by itself.</summary>
    public static int LowPercentFor(int? windowsCriticalPercent) => Math.Clamp((windowsCriticalPercent ?? 0) + 3, UsualLowPercent, 20);

    /// <summary>
    /// Keeps the laptop awake while the battery is being filled or drained. Not
    /// while it waits for the user: an almost empty laptop must be free to sleep.
    /// </summary>
    public bool KeepsAwake(BatteryReport battery) => battery.PluggedIn == (Step != CalibrationStep.Drain);

    /// <summary>One reading further. The run is over when it comes back null.</summary>
    public (CalibrationRun? Run, CalibrationEvent Event) Next(BatteryReport? battery, int? chargeLimitPercent, DateTimeOffset now)
    {
        if (now - StartedAt > GiveUpAfter)
        {
            return (null, CalibrationEvent.Expired);
        }

        if (chargeLimitPercent is < 100)
        {
            return (null, CalibrationEvent.LimitChanged);
        }

        if (battery is null || SmallFigures.Level(battery) is not { } level)
        {
            return (this, CalibrationEvent.None);
        }

        if (Step == CalibrationStep.Drain)
        {
            return level <= LowPercent
                ? battery.PluggedIn
                    ? (this with { Step = CalibrationStep.Recharge, FullReadings = 0, ToldAt = null }, CalibrationEvent.None)
                    : (this with { Step = CalibrationStep.Recharge, FullReadings = 0, ToldAt = now }, CalibrationEvent.PlugIn)
                : (this, CalibrationEvent.None);
        }

        if (!battery.PluggedIn)
        {
            var remind = Step == CalibrationStep.Recharge && level <= LowPercent && (ToldAt is not { } told || now - told >= RemindEvery);
            return remind
                ? (this with { FullReadings = 0, ToldAt = now }, CalibrationEvent.PlugIn)
                : (this with { FullReadings = 0 }, CalibrationEvent.None);
        }

        // Some batteries stop a little below 100% and then say "not charging".
        var full = level >= 100 || (level >= 95 && !battery.Charging);
        var readings = full ? FullReadings + 1 : 0;
        if (readings < FullReadingsNeeded)
        {
            return (this with { FullReadings = readings }, CalibrationEvent.None);
        }

        return Step == CalibrationStep.Charge
            ? (this with { Step = CalibrationStep.Drain, FullReadings = 0, ToldAt = now }, CalibrationEvent.Unplug)
            : (null, CalibrationEvent.Finished);
    }

    public CalibrationResult Result(BatteryReport? battery, DateTimeOffset now) =>
        new(now, Math.Round((now - StartedAt).TotalHours, 1), BeforeWh, battery?.FullChargeCapacityWh);
}

/// <summary>What is kept between starts of the app.</summary>
/// <param name="LimitBefore">The charge limit to put back; null when there is none.</param>
public sealed record CalibrationMemory(CalibrationRun? Run = null, int? LimitBefore = null, CalibrationResult? Last = null);

/// <summary>What the window and the notifications say about a calibration.</summary>
public static class CalibrationText
{
    public const string What =
        "One full charge, one long drain and one full charge again. It makes the percentage and the time left more accurate. It does not bring back lost capacity.";

    public static IReadOnlyList<string> Before { get; } =
    [
        "Takes several hours. You can keep using the laptop.",
        "Control Deck tells you when to unplug and when to plug in.",
        "Your charge limit goes to 100% meanwhile and comes back at the end.",
    ];

    /// <summary>"Step 2 of 3".</summary>
    public static string StepName(CalibrationStep step) => $"Step {(int)step + 1} of 3";

    /// <summary>What happens now, or what the user should do, and whether it waits for them.</summary>
    public static (string Title, string Text, bool Waits) Now(CalibrationRun run, BatteryReport? battery)
    {
        var level = SmallFigures.Level(battery);
        var at = level is null ? "" : $" It is at {level}%.";
        return (run.Step, battery?.PluggedIn) switch
        {
            (CalibrationStep.Charge, false) => ("Plug in the charger", $"The battery has to be full first.{at}", true),
            (CalibrationStep.Charge, _) => ("Charging to 100%", $"Leave the charger in.{at}", false),
            (CalibrationStep.Drain, true) => ("Unplug the charger", $"Then use the laptop as usual until {run.LowPercent}%.{at}", true),
            (CalibrationStep.Drain, _) => ($"Draining to {run.LowPercent}%", $"Leave the charger out and use the laptop as usual.{at}", false),
            (_, false) => ("Plug in the charger now", $"The battery is almost empty.{at}", true),
            _ => ("Charging to 100% again", $"The last step. Leave the charger in.{at}", false),
        };
    }

    public static string Last(CalibrationResult result)
    {
        var day = $"Last done on {BatteryHistory.DayText(DateOnly.FromDateTime(result.At.LocalDateTime))}.";
        return Found(result) is { } found ? $"{day} {found}" : day;
    }

    private static string? Found(CalibrationResult? result) => result is { BeforeWh: { } before, AfterWh: { } after }
        ? $"The battery reported {PanelText.Number(before, 1)} Wh before and {PanelText.Number(after, 1)} Wh after."
        : null;

    /// <summary>The notification for an event; null when there is nothing to say.</summary>
    public static NoticeText? Notice(CalibrationEvent happened, CalibrationRun run, CalibrationResult? result) => happened switch
    {
        CalibrationEvent.Unplug => new("Calibration: unplug the charger", $"The battery is full. Use the laptop as usual until {run.LowPercent}%."),
        CalibrationEvent.PlugIn => new("Calibration: plug in the charger", "The battery is almost empty. Charge it to 100% to finish."),
        CalibrationEvent.Finished => new("Battery calibrated", Found(result) ?? "You can use the laptop as usual."),
        CalibrationEvent.LimitChanged => new("Calibration stopped", "The charge limit was changed, so the battery cannot fill up."),
        CalibrationEvent.Expired => new("Calibration stopped", "It was not finished within a week. You can start it again at any time."),
        _ => null,
    };
}
