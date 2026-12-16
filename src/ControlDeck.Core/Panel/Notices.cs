using System.Globalization;
using System.Text.Json;
using ControlDeck.Core.Device;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Panel;

/// <summary>
/// Which notifications the user wants, and whether Windows shows them in place
/// of the app itself. The heat warning has its own, older setting
/// (<see cref="PanelSettings.TempAlertOn"/>).
/// </summary>
public sealed record NoticeSettings(bool Game = true, bool Drive = true, bool Battery = true, bool Update = true, bool ByWindows = false)
{
    public static NoticeSettings Parse(JsonElement root)
    {
        var part = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("notifications", out var value) ? value : default;
        return new NoticeSettings(
            On("game"), On("drive"), On("battery"), On("update"),
            part.ValueKind == JsonValueKind.Object && part.TryGetProperty("byWindows", out var windows) && windows.ValueKind == JsonValueKind.True);

        bool On(string name) => part.ValueKind != JsonValueKind.Object || !part.TryGetProperty(name, out var on) || on.ValueKind != JsonValueKind.False;
    }
}

/// <summary>The words of one notification.</summary>
public sealed record NoticeText(string Title, string Text)
{
    /// <summary>Shorter games get no report: the game was only opened and closed.</summary>
    public static readonly TimeSpan ShortestGame = TimeSpan.FromMinutes(5);

    public static NoticeText Heat(int limitC, double? cpuC, bool fansFull) => new(
        "CPU running hot",
        $"The CPU has been above {limitC} °C for over a minute{(cpuC is { } now ? $" (now {PanelText.Number(now, 0)} °C)" : "")}. "
            + (fansFull ? "The fans already run at full speed, so close heavy apps." : "Close heavy apps or set the fans to full speed."));

    /// <summary>"Far Cry 3: 2 h 15 min" and what the lag detective found. Null for a session too short to report.</summary>
    public static NoticeText? Game(LagReport report, string? title)
    {
        if (report.TotalSeconds < ShortestGame.TotalSeconds)
        {
            return null;
        }

        string?[] hottest =
        [
            report.Cpu.MaxTemperatureC is { } cpu ? $"CPU up to {PanelText.Number(cpu, 0)} °C" : null,
            report.Gpu.MaxTemperatureC is { } gpu ? $"graphics up to {PanelText.Number(gpu, 0)} °C" : null,
        ];
        var heat = string.Join(", ", hottest.OfType<string>());
        var found = report.Findings switch
        {
            [] => "No slowdown found.",
            [var only] => only.Message,
            [var first, ..] => $"{first.Message} {report.Findings.Count} causes found in all.",
        };
        return new NoticeText(
            $"{title ?? "Your recording"}: {LagText.Duration(report.TotalSeconds)}",
            heat.Length == 0 ? found : $"{found} {char.ToUpperInvariant(heat[0])}{heat[1..]}.");
    }

    /// <summary>The worst of the issues, and how many more there are.</summary>
    public static NoticeText Health(IReadOnlyList<HealthIssue> issues)
    {
        var worst = issues.MaxBy(i => i.Level)!;
        return new NoticeText(worst.Title, issues.Count == 1 ? worst.Text : $"{worst.Text} There {(issues.Count == 2 ? "is 1 more warning" : $"are {issues.Count - 1} more warnings")}.");
    }
}

/// <summary>Something about a drive or the battery the user should know.</summary>
/// <param name="RepeatAfter">When to say it again while it lasts; null for once.</param>
public sealed record HealthIssue(string Id, DriveVerdict Level, string Title, string Text, TimeSpan? RepeatAfter);

public static class HealthIssues
{
    /// <summary>From here on the Battery page shows the wear as a warning.</summary>
    public const double WornPercent = 40;

    public const double WornOutPercent = 60;

    /// <summary>The temperature is left out: it comes and goes with use, and the page shows it.</summary>
    public static IReadOnlyList<HealthIssue> Drives(DeviceInfoReport? report) =>
    [
        .. from drive in report?.Drives ?? []
           from warning in drive.Warnings
           where warning.Level != DriveVerdict.Good && warning.Id is { Length: > 0 } and not DriveHealth.HeatWarning
           select new HealthIssue(
               $"{drive.Model}/{warning.Id}",
               warning.Level,
               warning.Id.EndsWith(':') ? $"Low space on {warning.Id}" : "Your drive needs attention",
               warning.Text,
               TimeSpan.FromDays(warning.Level == DriveVerdict.Bad ? 7 : 30)),
    ];

    public static IReadOnlyList<HealthIssue> Battery(BatteryReport? battery)
    {
        if (battery is not { Present: true, WearPercent: >= WornPercent and { } wear })
        {
            return [];
        }

        var left = $"The battery now holds {(100 - wear).ToString("0", CultureInfo.InvariantCulture)}% of what it held when new.";
        return wear >= WornOutPercent
            ? [new HealthIssue("battery", DriveVerdict.Bad, "Your battery is worn out", $"{left} Plan to replace it.", null)]
            : [new HealthIssue("battery", DriveVerdict.Warn, "Your battery is worn", $"{left} It runs out sooner; a charge limit slows further wear.", null)];
    }
}

/// <summary>When an issue was last told, and how serious it was then.</summary>
public sealed record ToldIssue(DriveVerdict Level, DateTimeOffset At);

/// <summary>Which issues the user was told about, so each is said once and not at every check.</summary>
public sealed record HealthMemory(IReadOnlyDictionary<string, ToldIssue> Told)
{
    public static HealthMemory Empty { get; } = new(new Dictionary<string, ToldIssue>());

    /// <summary>The issues that are new, have become worse, or were last told long enough ago.</summary>
    public IReadOnlyList<HealthIssue> Due(IEnumerable<HealthIssue> issues, DateTimeOffset now) =>
        [.. issues.Where(i => !Told.TryGetValue(i.Id, out var told) || i.Level > told.Level || (i.RepeatAfter is { } again && now - told.At >= again))];

    public HealthMemory With(IEnumerable<HealthIssue> told, DateTimeOffset now)
    {
        var next = new Dictionary<string, ToldIssue>(Told);
        foreach (var issue in told)
        {
            next[issue.Id] = new ToldIssue(issue.Level, now);
        }

        return new HealthMemory(next);
    }
}
