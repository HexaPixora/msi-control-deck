namespace ControlDeck.Core.GameMode;

/// <summary>The one-line change message the panel shows when Game Mode starts or ends.</summary>
public static class GameModeReport
{
    /// <summary>For example "Game Mode on for Cyberpunk 2077: Performance, Cooler Boost on, WSL shut down".</summary>
    public static string Started(string game, string? profile, bool boostOn, IEnumerable<string> prepDone, IReadOnlyCollection<string> problems)
    {
        var parts = new List<string>();
        if (profile is not null)
        {
            parts.Add(profile);
        }

        if (boostOn)
        {
            parts.Add("Cooler Boost on");
        }

        parts.AddRange(prepDone);
        var line = parts.Count > 0 ? $"Game Mode on for {game}: {string.Join(", ", parts)}" : $"Game Mode on for {game}";
        return WithProblems(line, problems);
    }

    /// <summary>
    /// For example "Game Mode off: earlier profile and Cooler Boost back", or
    /// "Game Mode off: Quiet applied" when the power source changed during the game.
    /// </summary>
    public static string Ended(bool restored, IReadOnlyCollection<string> problems, string? profile = null) =>
        WithProblems(
            !restored ? "Game Mode off" : profile is null ? "Game Mode off: earlier profile and Cooler Boost back" : $"Game Mode off: {profile} applied",
            problems);

    private static string WithProblems(string line, IReadOnlyCollection<string> problems) =>
        problems.Count == 0 ? line : $"{line}. {string.Join(" ", problems.Select(p => p.TrimEnd('.') + "."))}";
}
