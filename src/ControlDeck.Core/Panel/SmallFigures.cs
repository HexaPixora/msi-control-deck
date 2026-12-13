using ControlDeck.Core.Device;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Panel;

/// <summary>A small figure: its name, its value, a line below, and what it means on hover.</summary>
public sealed record SmallFigure(string Label, string Value, string? Detail = null, Tone Tone = Tone.Normal, string? Hint = null);

/// <summary>The rows of four small figures under the battery and each drive, worded as in the web window.</summary>
public static class SmallFigures
{
    /// <summary>Wear, cycles, power and time left, as Windows reports them.</summary>
    public static IReadOnlyList<SmallFigure> Battery(BatteryReport battery, int? chargeLimitPercent)
    {
        var limited = chargeLimitPercent is < 100;
        var rate = battery.RateWatts is { } watts ? $"{PanelText.Number(Math.Abs(watts), 1)} W" : "—";
        var capacity = battery is { FullChargeCapacityWh: { } full, DesignCapacityWh: { } design }
            ? (Full: PanelText.Number(full, 1), Design: PanelText.Number(design, 1))
            : default;
        return
        [
            new SmallFigure(
                "Wear",
                battery.WearPercent is { } wear ? $"{PanelText.Number(wear, wear >= 10 ? 0 : 1)}%" : "—",
                capacity.Full is null ? null : $"{capacity.Full}/{capacity.Design} Wh",
                battery.WearPercent >= 40 ? Tone.Warn : Tone.Normal,
                capacity.Full is null ? "Windows does not report the battery's capacity." : $"Holds {capacity.Full} Wh of the {capacity.Design} Wh it was made for."),
            new SmallFigure(
                "Cycles",
                PanelText.Number(battery.CycleCount, 0),
                battery.CycleCount is null ? "Not reported" : null,
                Hint: battery.CycleCount is null ? "This battery does not report a cycle count." : "Full charge cycles counted by the battery."),
            (battery.Charging ? new SmallFigure("Charging", rate)
                : battery.Discharging ? new SmallFigure("Discharging", rate)
                : new SmallFigure("Power", battery.PluggedIn ? "Not charging" : "—")) with
            { Hint = "Charge or discharge rate, from Windows." },
            battery.Charging
                ? new SmallFigure(
                    limited ? $"To {chargeLimitPercent}%" : "To full",
                    battery.MinutesToFull switch { null => "—", 0 => "Almost", { } minutes => PanelText.Minutes(minutes) },
                    Hint: limited ? "Counts to the charge limit." : null)
                : battery.Discharging ? new SmallFigure("Time left", battery.MinutesToEmpty is { } left ? PanelText.Minutes(left) : "—")
                : new SmallFigure("Time", battery.PluggedIn ? "Plugged in" : "—"),
        ];
    }

    /// <summary>The battery's level, or null when Windows does not give it.</summary>
    public static int? Level(BatteryReport? battery) =>
        battery is { Present: true, RemainingWh: { } left, FullChargeCapacityWh: > 0 and { } full }
            ? (int)Math.Min(100, Math.Round(left / full * 100, MidpointRounding.AwayFromZero))
            : null;

    public static string ChargeLimit(int? percent) => percent switch
    {
        null => "The charge limit is switched off in the firmware.",
        >= 100 => "Charges to full. A lower limit helps the battery last longer if you work plugged in.",
        _ => $"Stops charging at {percent}%.",
    };

    /// <summary>Temperature, wear, hours and errors of a drive; empty when it reports none of them.</summary>
    public static IReadOnlyList<SmallFigure> Drive(DriveReport drive)
    {
        var errorsKnown = drive.ReadErrors is not null || drive.WriteErrors is not null;
        if (drive.TemperatureC is null && drive.WearPercent is null && drive.PowerOnHours is null && !errorsKnown)
        {
            return [];
        }

        const string missing = "Not reported";
        var errors = (drive.ReadErrors ?? 0) + (drive.WriteErrors ?? 0);
        return
        [
            drive.TemperatureC is { } celsius
                ? new SmallFigure("Temperature", $"{celsius} °C", $"Limit {drive.TemperatureLimitC} °C", celsius >= drive.TemperatureLimitC ? Tone.Warn : Tone.Normal)
                : new SmallFigure("Temperature", "—", missing),
            new SmallFigure(
                "Wear",
                drive.WearPercent is { } wear ? $"{wear}%" : "—",
                drive.WearPercent is null ? missing : "Of rated life",
                drive.WearPercent switch { >= 100 => Tone.Bad, >= 80 => Tone.Warn, _ => Tone.Normal },
                "Share of the drive's rated life used. Drives often keep working past 100%, but plan a replacement."),
            drive.PowerOnHours is { } hours
                ? new SmallFigure("Powered on", LaptopDetails.Hours(hours), $"{PanelText.Number(hours, 0)} h")
                : new SmallFigure("Powered on", "—", missing),
            new SmallFigure(
                "Errors",
                !errorsKnown ? "—" : errors == 0 ? "None" : PanelText.Number(errors, 0),
                errorsKnown ? "Read and write" : missing,
                errors > 0 ? Tone.Warn : Tone.Normal,
                "Read and write errors the drive could not fix."),
        ];
    }
}
