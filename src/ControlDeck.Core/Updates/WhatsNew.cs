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

    // "([#56](https://…))" and "([8a177e2](https://…))" at the end of the lines in releases up to 1.6.2.
    [GeneratedRegex(@"\s*\(\[[^\]]*\]\([^)]*\)\)")]
    private static partial Regex CommitLinks();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Links();
}

/// <summary>What the last check found.</summary>
/// <param name="AskedBy">The version that asked. After an update the answer is out of date.</param>
public sealed record UpdateCheck(string? Latest, string? Error, DateTimeOffset At, string AskedBy, IReadOnlyList<string>? Changes = null);

/// <summary>What the app remembers about updates between starts.</summary>
/// <param name="Told">The newest version the user was told about.</param>
/// <param name="Seen">The version whose changes the user has seen.</param>
/// <param name="ToldAt">When that was. Not known from before 1.5.0.</param>
public sealed record UpdateMemory(UpdateCheck? Check = null, string? Told = null, string? Seen = null, DateTimeOffset? ToldAt = null)
{
    public static TimeSpan CheckEvery { get; } = TimeSpan.FromHours(1);

    /// <summary>
    /// A check that failed is tried again after this long, such as one made before
    /// the network was back. Opening the window also asks when the answer is older.
    /// </summary>
    public static TimeSpan RetryAfter { get; } = TimeSpan.FromMinutes(10);

    /// <summary>Someone who chose Later, or missed it, is told again after this long.</summary>
    public static TimeSpan RemindAfter { get; } = TimeSpan.FromDays(1);

    public UpdateCheck? CheckBy(string current) => Check?.AskedBy == current ? Check : null;

    /// <summary>
    /// With the answer of a new check. One that failed, or that could not get the
    /// list of changes, does not undo what an earlier one found.
    /// </summary>
    public UpdateMemory After(UpdateCheck check)
    {
        var before = CheckBy(check.AskedBy);
        var latest = check.Latest ?? before?.Latest;
        var changes = check.Changes is { Count: > 0 } || latest != before?.Latest ? check.Changes : before?.Changes;
        return this with { Check = check with { Latest = latest, Changes = changes } };
    }

    public string? NewerThan(string current) => CheckBy(current) is { Latest: { } latest } && UpdateFeed.IsNewer(latest, current) ? latest : null;

    /// <param name="opened">The user just opened the window, and may have heard of a new version.</param>
    public bool IsDue(string current, DateTimeOffset now, bool opened = false) =>
        CheckBy(current) is not { } last || now - last.At >= (last.Error is null && !opened ? CheckEvery : RetryAfter) || last.At > now + RetryAfter;

    /// <summary>The version to announce, or null when there is none or the user was told not long ago.</summary>
    public string? ToTell(string current, DateTimeOffset now) =>
        NewerThan(current) is { } latest && (Told is null || UpdateFeed.IsNewer(latest, Told) || ToldAt is not { } at || (now - at).Duration() >= RemindAfter) ? latest : null;
}
