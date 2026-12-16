using System.Globalization;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>One line of two sessions side by side: both figures, and how the second compares with the first.</summary>
/// <param name="Tone">Ok when the second did better, Bad when it did worse, Normal when it is neither.</param>
public sealed record SessionDifference(string Label, string First, string Second, string Unit, string Change, Tone Tone);

/// <summary>A setting that was not the same in two sessions.</summary>
public sealed record SetupDifference(string Label, string First, string Second);

/// <summary>The history of games in words.</summary>
public static class SessionText
{
    /// <summary>From this share of the time on, heat is worth a mention, and from this one it is the trouble.</summary>
    private const double HeatMentioned = 0.05, HeatBad = 0.30;

    private static readonly CultureInfo Plain = CultureInfo.GetCultureInfo("en-US");

    /// <summary>"Today, 18:10", "Yesterday, 21:05", "12 December, 22:14", "30 December 2025, 20:00".</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now) => $"{Day(at, now)}, {Time(at)}";

    public static string Day(DateTimeOffset at, DateTimeOffset now)
    {
        var (day, today) = (at.LocalDateTime.Date, now.LocalDateTime.Date);
        return day == today ? "Today"
            : day == today.AddDays(-1) ? "Yesterday"
            : day.ToString(day.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Plain);
    }

    public static string Time(DateTimeOffset at) => at.LocalDateTime.ToString("HH:mm", Plain);

    /// <summary>The heading a session stands under. Weeks start on Monday.</summary>
    public static string Group(DateTimeOffset at, DateTimeOffset now)
    {
        var today = now.LocalDateTime.Date;
        return at.LocalDateTime.Date >= today.AddDays(-(((int)today.DayOfWeek + 6) % 7)) ? "This week" : "Earlier";
    }

    /// <summary>"18 min", "1 h 12 min".</summary>
    public static string Played(double seconds)
    {
        var minutes = (int)Math.Round(seconds / 60, MidpointRounding.AwayFromZero);
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
    }

    /// <summary>A figure without decimals, or a short dash.</summary>
    public static string Figure(double? value) => value is null ? "–" : PanelText.Number(value, 0);

    public static (string Text, Tone Tone) Heat(GameSession session) =>
        session.CpuMaxC is null && session.GpuMaxC is null ? ("No temperatures", Tone.Normal)
        : session.HeatShare < HeatMentioned ? ("Heat was fine", Tone.Ok)
        : ($"Slowed by heat {LagText.Percent(session.HeatShare)}", session.HeatShare >= HeatBad ? Tone.Bad : Tone.Warn);

    /// <summary>The profile these settings belong to, or null when they are no profile.</summary>
    public static GameProfile? ProfileOf(SessionSetup setup, IEnumerable<GameProfile> profiles) =>
        profiles.FirstOrDefault(p => p.Mode == setup.Mode && p.Cooling == setup.Cooling && (p.Cpu is null || p.Cpu == setup.Cpu));

    public static string ProfileName(SessionSetup setup, IEnumerable<GameProfile> profiles) =>
        setup.Mode is null ? "Settings not known" : ProfileOf(setup, profiles)?.Name ?? "Own settings";

    public static string? Mode(SessionSetup setup) => setup.Mode is { } mode ? $"{PanelChoices.Label(PanelChoices.Modes, mode)} mode" : null;

    /// <summary>"Auto cooling", "Own fan curve", "Turbo", "Plugged in": what is known of them.</summary>
    public static IReadOnlyList<string> Settings(SessionSetup setup) =>
        [.. new[] { Cooling(setup), Fan(setup), PanelChoices.CpuName(setup.Cpu), Power(setup) }.OfType<string>()];

    private static string? Cooling(SessionSetup setup) => setup.Cooling is { } cooling ? $"{PanelChoices.Label(PanelChoices.Coolings, cooling)} cooling" : null;

    private static string? Fan(SessionSetup setup) => setup.OwnFanCurve is { } own ? own ? "Own fan curve" : "Factory fan curve" : null;

    private static string? Power(SessionSetup setup) => setup.PluggedIn is { } plugged ? plugged ? "Plugged in" : "On battery" : null;

    /// <summary>The second session against the first, in one sentence.</summary>
    public static string Verdict(GameSession a, GameSession b)
    {
        var fps = a.Fps is null ? null : Change(a.Fps, b.Fps) switch
        {
            null => null,
            0 => "had the same FPS",
            var d => $"had {Math.Abs(d.Value)} FPS {(d > 0 ? "more" : "less")}",
        };
        var heat = Change(a.CpuMaxC, b.CpuMaxC) switch
        {
            null => null,
            0 => "ran just as warm",
            var d => $"ran {Math.Abs(d.Value)} °C {(d > 0 ? "hotter" : "cooler")}",
        };
        return fps is null && heat is null ? "There are no readings to compare." : $"B {LaptopDetails.Join(" and ", fps, heat)}.";
    }

    public static IReadOnlyList<SessionDifference> Compare(GameSession a, GameSession b)
    {
        // FPS stands only beside FPS: a figure next to a dash says nothing.
        var both = a.Fps is not null && b.Fps is not null;
        return
        [
            Line("Average FPS", both ? a.Fps : null, both ? b.Fps : null, "FPS", higherIsBetter: true, "more", "less"),
            Line("Worst moments", both ? a.LowFps : null, both ? b.LowFps : null, "FPS", higherIsBetter: true, "more", "less"),
            Line("CPU highest", a.CpuMaxC, b.CpuMaxC, "°C", higherIsBetter: false, "hotter", "cooler"),
            Line("GPU highest", a.GpuMaxC, b.GpuMaxC, "°C", higherIsBetter: false, "hotter", "cooler"),
            Line("Slowed by heat", a.HeatShare * 100, b.HeatShare * 100, "%", higherIsBetter: false, "more", "less"),
            Line("Fan, average", Hundreds(a.FanAverageRpm), Hundreds(b.FanAverageRpm), "rpm", higherIsBetter: null, "more", "less"),
        ];
    }

    public static IReadOnlyList<SetupDifference> Differences(SessionSetup a, SessionSetup b, IReadOnlyList<GameProfile> profiles)
    {
        var (first, second) = (ProfileName(a, profiles), ProfileName(b, profiles));
        var all = new (string Label, string? First, string? Second)[]
        {
            ("Profile", first, second),
            ("Mode", first == second ? Mode(a) : null, Mode(b)), // Else the profiles' names say it.
            ("Cooling", Cooling(a), Cooling(b)),
            ("Fan curve", Fan(a), Fan(b)),
            ("CPU speed", PanelChoices.CpuName(a.Cpu), PanelChoices.CpuName(b.Cpu)),
            ("Power", Power(a), Power(b)),
        };
        return [.. all.Where(d => d.First is not null && d.Second is not null && d.First != d.Second).Select(d => new SetupDifference(d.Label, d.First!, d.Second!))];
    }

    private static SessionDifference Line(string label, double? a, double? b, string unit, bool? higherIsBetter, string more, string less)
    {
        var (first, second) = (Figure(a), Figure(b));
        if (Change(a, b) is not { } change)
        {
            return new SessionDifference(label, first, second, unit, unit == "FPS" ? "not counted" : "not known", Tone.Normal);
        }

        return change == 0
            ? new SessionDifference(label, first, second, unit, "same", Tone.Normal)
            : new SessionDifference(label, first, second, unit,
                $"{Figure(Math.Abs(change))} {(unit == "%" ? "points" : unit)} {(change > 0 ? more : less)}",
                higherIsBetter is null ? Tone.Normal : change > 0 == higherIsBetter ? Tone.Ok : Tone.Bad);
    }

    /// <summary>The difference of the figures as they are shown, so the sum on the screen is right.</summary>
    private static int? Change(double? a, double? b) => a is { } x && b is { } y ? Shown(y) - Shown(x) : null;

    private static int Shown(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static double? Hundreds(double? rpm) => rpm is { } r ? Math.Round(r / 100, MidpointRounding.AwayFromZero) * 100 : null;
}
