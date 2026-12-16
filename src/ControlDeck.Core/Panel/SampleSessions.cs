using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Panel;

/// <summary>Made-up game sessions for <see cref="SampleAgent"/>. Every total is worked out from the minutes shown.</summary>
internal static class SampleSessions
{
    private static readonly SessionSetup Fast = new("highest", "auto", "100", true, true);
    private static readonly SessionSetup Before = new("highest", "off", "100", false, true);
    private static readonly SessionSetup Middle = new("balanced", "auto", "99", true, true);
    private static readonly SessionSetup Own = new("highest", "max", "3800", true, true);

    public static List<GameSession> Make(DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.LocalDateTime.Date);
        return
        [
            Session(1, "samplequest", today.AddHours(18.17), 72, 58, 0.72, 86, 75, 5900, Fast, 0.04, 0.12, 0.01),
            Session(2, "demo racer", today.AddHours(15.53), 34, 91, 0.78, 82, 72, 5600, Own, 0, 0.09, 0),
            Session(3, "samplequest", today.AddDays(-1).AddHours(21.08), 66, 47, 0.58, 96, 82, 5100, Before, 0.61, 0.14, 0.02),
            Session(4, "demo racer", today.AddDays(-1).AddHours(19.33), 18, null, 0, 71, 63, 4200, Middle, 0, 0.03, 0),
            Session(5, "samplequest", today.AddDays(-8).AddHours(22.23), 128, 50, 0.6, 94, 81, 5200, Before, 0.38, 0.16, 0.06),
            Session(6, "samplequest", today.AddDays(-10).AddHours(20.67), 51, 44, 0.7, 74, 66, 4600, Middle, 0, 0.05, 0.01),
            Session(7, "demo racer", today.AddDays(-11).AddHours(17.03), 42, 84, 0.7, 89, 77, 5000, Before, 0.12, 0.18, 0),
        ];
    }

    private static GameSession Session(
        int number, string game, DateTimeOffset at, int length, double? fps, double lowShare, double cpu, double gpu, double fan,
        SessionSetup setup, double heat, double power, double memory)
    {
        var chance = new Random(number * 7919);
        double Off() => chance.NextDouble() - 0.5;
        var minutes = Enumerable.Range(0, length).Select(i =>
        {
            var warm = 1 - Math.Exp(-(i + 1) / 4d);
            var dip = Math.Exp(-Math.Pow(i - (length * 0.58), 2) / (length * 0.12));
            var rate = fps * (1.03 - (0.12 * dip) - (heat > 0.3 ? 0.09 * Math.Min(1, i / 14d) : 0) + (Off() * 0.09));
            return new SessionMinute(
                rate,
                rate * (lowShare + (Off() * 0.14)),
                Math.Min(98, 48 + ((cpu - 48) * warm) + (Off() * 4) + (dip * 2)),
                44 + ((gpu - 44) * warm) + (Off() * 2.5) + (dip * 1.5),
                2600 + ((fan - 2600) * warm) + (Off() * 260));
        }).ToArray();
        return new GameSession(
            $"sample-{number}", game, at, length * 60,
            minutes.Average(m => m.Fps), minutes.Select(m => m.LowFps).Order().Take(Math.Max(1, length / 10)).Average(),
            minutes.Average(m => m.CpuC), minutes.Max(m => m.CpuC), minutes.Average(m => m.GpuC), minutes.Max(m => m.GpuC), minutes.Average(m => m.FanRpm),
            heat, power, memory, setup, false, minutes);
    }
}
