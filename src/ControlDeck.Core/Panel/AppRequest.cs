namespace ControlDeck.Core.Panel;

/// <summary>
/// What a start of the app asks for: "--page games", "--profile quiet", or only
/// its window. When the app already runs, the new copy hands this to it as one
/// line and ends. Only names of pages and saved profiles are understood.
/// </summary>
public sealed record AppRequest(string Kind, string Value = "")
{
    public const int MaxLength = 100;

    public static IReadOnlyList<Choice> Pages { get; } =
    [
        new("performance", "Performance", "Mode, cooling, CPU speed and the fan curve"),
        new("battery", "Battery and graphics", "Charge limit, battery health and the graphics switch"),
        new("games", "Games", "Game Mode and the lag detective"),
        new("apps", "Apps", "What is running, and how to stop it"),
    ];

    public static AppRequest Show { get; } = new("show");

    public bool IsProfile => Kind == "profile";

    public static AppRequest FromArgs(IReadOnlyList<string> args)
    {
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal) && Parse($"{args[i][2..]} {args[i + 1]}") is { } request)
            {
                return request;
            }
        }

        return Show;
    }

    /// <summary>Reads what <see cref="ToString"/> writes; null for anything else.</summary>
    public static AppRequest? Parse(string? line)
    {
        var parts = line is { Length: <= MaxLength } ? line.Split(' ', 2) : [];
        return parts switch
        {
            ["show"] => Show,
            ["page", var page] when Pages.Any(p => p.Value == page) => new(parts[0], page),
            ["profile", var id] when IsPlain(id) => new(parts[0], id),
            _ => null,
        };
    }

    /// <summary>A name that can be passed to a program as it is.</summary>
    public static bool IsPlain(string id) => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && id[0] != '-';

    public override string ToString() => Value.Length == 0 ? Kind : $"{Kind} {Value}";
}
