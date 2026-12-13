using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ControlDeck.Core.Updates;

/// <summary>What one version changed, in plain words.</summary>
public sealed record VersionNotes(string Version, string? Date, IReadOnlyList<string> Changes)
{
    /// <summary>"12 December 2026", or null for a version without a date yet.</summary>
    public string? Day =>
        DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : null;
}

/// <summary>
/// The changes of every version and what is planned, from whats-new.json. That
/// file is written by hand and ships inside the app. The release workflow puts
/// the same words at the top of the GitHub release, where an older app finds them.
/// </summary>
public static partial class WhatsNew
{
    private const int MaxChanges = 20, MaxLength = 300;

    private static readonly Document Shipped = Load();

    private sealed record Document(IReadOnlyList<string> Next, IReadOnlyList<VersionNotes> Versions);

    /// <summary>Planned, not promised. Newest versions may already have some of it.</summary>
    public static IReadOnlyList<string> Next => Shipped.Next;

    /// <summary>Every version up to this one, newest first. Notes can be written before their version is out.</summary>
    public static IReadOnlyList<VersionNotes> Until(string current) => [.. Shipped.Versions.Where(v => !UpdateFeed.IsNewer(v.Version, current))];

    /// <summary>What the user has not seen: every version after <paramref name="seen"/>. Only this one when it is not known which they had.</summary>
    public static IReadOnlyList<VersionNotes> Since(string? seen, string current) =>
        [.. Until(current).Where(v => seen is null ? v.Version == current : UpdateFeed.IsNewer(v.Version, seen))];

    /// <summary>
    /// The changes in a release's text: the list under "What's new", or else
    /// every list item with its links and commit numbers taken out. Plain text
    /// only; nothing in it is ever run or opened.
    /// </summary>
    public static IReadOnlyList<string> FromRelease(string? text)
    {
        var all = new List<string>();
        var plain = new List<string>();
        var inPlain = false;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                inPlain = line.TrimStart('#').Trim().Replace('’', '\'').Equals("What's new", StringComparison.OrdinalIgnoreCase);
            }
            else if ((line.StartsWith("* ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal)) && Clean(line[2..]) is { Length: > 0 } change)
            {
                (inPlain ? plain : all).Add(change);
            }
        }

        return [.. (plain.Count > 0 ? plain : all).Take(MaxChanges)];
    }

    private static string Clean(string item)
    {
        var text = CommitLinks().Replace(item, "");
        text = Links().Replace(text, "$1").Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal).Trim();
        if (text.Length == 0)
        {
            return "";
        }

        text = char.ToUpperInvariant(text[0]) + text[1..];
        return text.Length > MaxLength ? text[..MaxLength].TrimEnd() + "…" : char.IsLetterOrDigit(text[^1]) ? text + "." : text;
    }

    private static Document Load()
    {
        using var file = typeof(WhatsNew).Assembly.GetManifestResourceStream("whats-new.json")!;
        return JsonSerializer.Deserialize<Document>(file, JsonSerializerOptions.Web)!;
    }

    // "([#56](https://…))" and "([8a177e2](https://…))" at the end of release-please's lines.
    [GeneratedRegex(@"\s*\(\[[^\]]*\]\([^)]*\)\)")]
    private static partial Regex CommitLinks();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Links();
}

/// <summary>What the last check found.</summary>
/// <param name="AskedBy">The version that asked. After an update the answer is out of date.</param>
public sealed record UpdateCheck(string? Latest, string? Error, DateTimeOffset At, string AskedBy, IReadOnlyList<string>? Changes = null);

/// <summary>What the app remembers about updates between starts.</summary>
/// <param name="Told">The newest version the user was told about, so each is announced once.</param>
/// <param name="Seen">The version whose changes the user has seen.</param>
public sealed record UpdateMemory(UpdateCheck? Check = null, string? Told = null, string? Seen = null)
{
    public static TimeSpan CheckEvery { get; } = TimeSpan.FromDays(1);

    /// <summary>A check that failed is tried again after this long.</summary>
    public static TimeSpan RetryAfter { get; } = TimeSpan.FromHours(1);

    public UpdateCheck? CheckBy(string current) => Check?.AskedBy == current ? Check : null;

    public string? NewerThan(string current) => CheckBy(current) is { Latest: { } latest } && UpdateFeed.IsNewer(latest, current) ? latest : null;

    public bool IsDue(string current, DateTimeOffset now) =>
        CheckBy(current) is not { } last || now - last.At >= (last.Error is null ? CheckEvery : RetryAfter) || last.At > now + RetryAfter;

    /// <summary>The version to announce, or null when there is none or the user already knows.</summary>
    public string? ToTell(string current) => NewerThan(current) is { } latest && (Told is null || UpdateFeed.IsNewer(latest, Told)) ? latest : null;
}
