using System.Text.Json;
using System.Text.RegularExpressions;

namespace ControlDeck.Core.Performance;

/// <summary>
/// The games that start a lag recording on their own: plain executable names
/// such as <c>eldenring.exe</c>, kept without the ".exe" so they compare with
/// Windows process names.
/// </summary>
public static partial class GameList
{
    public const int MaxGames = 40;

    /// <summary>"Game.exe", " game " and "GAME" all become "game".</summary>
    public static string Normalize(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Reads a JSON array of executable names. Returns null when the text is
    /// not such an array or a name is not a plain file name (no folders,
    /// wildcards or quotes); duplicates and blanks are dropped.
    /// </summary>
    public static IReadOnlyList<string>? Parse(string? json)
    {
        if (json is null || json.Length > 8 * 1024)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var names = new List<string>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var raw = item.GetString()!;
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var name = Normalize(raw);
                if (!PlainName().IsMatch(name))
                {
                    return null;
                }

                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            }

            return names.Count > MaxGames ? null : names;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The first listed game among the running process names, if any.</summary>
    public static string? FindRunning(IEnumerable<string> runningProcessNames, IReadOnlyList<string> games)
    {
        if (games.Count == 0)
        {
            return null;
        }

        var running = new HashSet<string>(runningProcessNames.Select(Normalize), StringComparer.Ordinal);
        return games.FirstOrDefault(running.Contains);
    }

    [GeneratedRegex(@"^[\p{L}\p{N} _\-.()+\[\]]{1,64}$")]
    private static partial Regex PlainName();
}
