using System.Globalization;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>The lag detective's and cooling check's words, the same as in ui/src/LagReport.tsx.</summary>
public static class LagText
{
    public static string Percent(double share) => $"{Math.Round(share * 100, MidpointRounding.AwayFromZero):0}%";

    /// <summary>"1 h 5 min", "3 min 07 s", "12 s".</summary>
    public static string Duration(double seconds)
    {
        var total = (int)Math.Max(0, Math.Round(seconds, MidpointRounding.AwayFromZero));
        var (h, m, s) = (total / 3600, total % 3600 / 60, total % 60);
        return h > 0 ? $"{h} h {m} min" : m > 0 ? $"{m} min {s:00} s" : $"{s} s";
    }

    /// <summary>A running clock: "2:14", "1:02:14".</summary>
    public static string Clock(double seconds)
    {
        var total = (int)Math.Max(0, Math.Floor(seconds));
        var (h, m, s) = (total / 3600, total % 3600 / 60, total % 60);
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    /// <summary>"2 causes found" or "no slowdown found", for the message when a report is ready.</summary>
    public static string Outcome(LagReport? report) =>
        report is null ? "no readings"
        : report.Findings.Count == 0 ? "no slowdown found"
        : report.Findings.Count == 1 ? "1 cause found" : $"{report.Findings.Count} causes found";

    public static Tone Share(double share) => share >= 0.3 ? Tone.Bad : share >= 0.1 ? Tone.Warn : Tone.Normal;

    /// <summary>"12 (CPU heat or limit, 94%) · 20 (GPU cap, 81%)".</summary>
    public static string WorstMinutes(LagReport report) => string.Join(" · ", report.WorstMinutes.Select(m =>
        m.MainCause switch { "cpu" => "CPU heat or limit", "gpu" => "GPU cap", "memory" => "memory", "disk" => "drive reading", _ => "" } is { Length: > 0 } cause
            ? $"{m.Minute + 1} ({cause}, {Percent(m.ProblemShare)})"
            : $"{m.Minute + 1}"));

    public static string Background(LagReport report) =>
        string.Join(", ", report.TopBackground.Select(p => $"{p.Name} {p.AverageCpuPercent.ToString("0.##", CultureInfo.InvariantCulture)}%"));

    /// <summary>The line under the Record button.</summary>
    public static string Hint(LagStatus? status, Func<string, string> title) =>
        status is { Recording: true }
            ? (status is { Mode: "auto", Game: { } game } ? $"Recording while {title(game)} runs. It stops shortly after the game closes." : "Recording. Play as usual, then press Stop.")
                + (status.Current is null ? " The first readings arrive in a few seconds." : "")
            : status?.LastReport is not null ? "Press Record before you play again, or let one of your games start it."
            : "Press Record before you play. Afterwards this shows what slowed the game down and how to fix it.";

    /// <summary>"Records on its own while A or B runs".</summary>
    public static string AutoRecords(IReadOnlyList<string> games, Func<string, string> title) => games.Count switch
    {
        0 => "Add your games to record them on their own",
        1 => $"Records on its own while {title(games[0])} runs",
        2 => $"Records on its own while {title(games[0])} or {title(games[1])} runs",
        _ => $"Records on its own while {title(games[0])}, {title(games[1])} or {games.Count - 2} more runs",
    };

    /// <summary>What a folded lag detective says when it is not recording.</summary>
    public static string Summary(LagStatus status, Func<string, string> title) =>
        status.LastReport is { } last ? $"Last: {(last.Game is { } game ? title(game) : "session")} · {Duration(last.TotalSeconds)} · {Outcome(last)}"
        : status.Games.Count > 0 ? "Waiting for one of your games" : "Not used yet";

    public static (string Label, Tone Tone) Verdict(CoolingVerdict verdict) => verdict switch
    {
        CoolingVerdict.Healthy => ("Healthy", Tone.Ok),
        CoolingVerdict.NeedsService => ("Needs service", Tone.Bad),
        CoolingVerdict.Busy => ("Too busy to tell", Tone.Normal),
        CoolingVerdict.FanFast => ("Fan too fast to tell", Tone.Normal),
        _ => ("Unknown", Tone.Normal),
    };

    public static string Readings(CoolingCheckResult result) => string.Join(" · ", new[]
    {
        result.CpuTemperatureC is { } cpu ? $"CPU {PanelText.Number(cpu, 0)} °C" : null,
        result.GpuTemperatureC is { } gpu ? $"GPU {PanelText.Number(gpu, 0)} °C" : null,
        result.CpuBusyPercent is { } busy ? $"CPU {PanelText.Number(busy, 0)}% busy" : null,
        result.FanRpm is { } fan ? $"Fan {PanelText.Number(fan, 0)} rpm" : null,
    }.OfType<string>());
}
