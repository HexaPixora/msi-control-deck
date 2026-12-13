using ControlDeck.Core.Updates;

namespace ControlDeck.Core.Tests;

public class WhatsNewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static string BuiltVersion => typeof(WhatsNew).Assembly.GetName().Version!.ToString(3);

    private static UpdateMemory Found(string? latest, string askedBy = "1.1.3", double hoursAgo = 1, string? error = null, string? told = null) =>
        new(new UpdateCheck(latest, error, Now.AddHours(-hoursAgo), askedBy), told);

    /// <summary>Fails when a version goes out without a line for the user in whats-new.json.</summary>
    [Fact]
    public void The_version_being_built_says_what_is_new()
    {
        var notes = Assert.Single(WhatsNew.Until(BuiltVersion), v => v.Version == BuiltVersion);
        Assert.NotEmpty(notes.Changes);
    }

    [Fact]
    public void Versions_are_listed_newest_first_and_in_plain_words()
    {
        var all = WhatsNew.Until("999.0.0");
        Assert.Equal(all.OrderByDescending(v => Version.Parse(v.Version)), all);
        Assert.All(all.SelectMany(v => v.Changes).Concat(WhatsNew.Next), line =>
        {
            Assert.EndsWith(".", line);
            Assert.DoesNotContain("#", line);
            Assert.InRange(line.Length, 10, 200);
        });
        Assert.Equal("12 December 2026", all.Single(v => v.Version == "1.1.3").Day);
    }

    [Fact]
    public void Notes_of_a_version_that_is_not_out_yet_stay_hidden()
    {
        Assert.DoesNotContain(WhatsNew.Until("1.1.3"), v => v.Version == "1.2.0");
        Assert.Equal(["1.2.0"], WhatsNew.Since("1.1.3", "1.2.0").Select(v => v.Version));
    }

    [Fact]
    public void After_an_update_every_skipped_version_is_shown_once()
    {
        Assert.Equal(["1.1.3", "1.1.2"], WhatsNew.Since("1.1.1", "1.1.3").Select(v => v.Version));
        Assert.Equal(["1.1.3"], WhatsNew.Since(null, "1.1.3").Select(v => v.Version));
        Assert.Empty(WhatsNew.Since("1.1.3", "1.1.3"));
        Assert.Empty(WhatsNew.Since("1.2.0", "1.1.3"));
    }

    [Fact]
    public void A_release_written_by_the_tool_is_cleaned_up()
    {
        const string body = """
            ## [1.1.3](https://github.com/o/r/compare/v1.1.2...v1.1.3) (2026-12-12)


            ### Bug Fixes

            * **fan:** count the `fan speed` ([#56](https://github.com/o/r/issues/56)) ([8a177e2](https://github.com/o/r/commit/8a177e2))
            * see [the guide](https://example.com) first
            """;
        Assert.Equal(["Fan: count the fan speed.", "See the guide first."], WhatsNew.FromRelease(body));
    }

    [Fact]
    public void The_plain_list_wins_over_the_technical_one()
    {
        const string body = "## What's new\r\n\r\n- A new window.\r\n- Faster start\r\n\r\n## Technical changes\r\n\r\n* feat: x ([#1](https://e.com))\r\n";
        Assert.Equal(["A new window.", "Faster start."], WhatsNew.FromRelease(body));
        Assert.Empty(WhatsNew.FromRelease(null));
        Assert.Empty(WhatsNew.FromRelease("Nothing here"));
    }

    [Fact]
    public void A_very_long_release_text_is_cut()
    {
        var changes = WhatsNew.FromRelease(string.Concat(Enumerable.Repeat("- " + new string('a', 5000) + "\n", 500)));
        Assert.Equal(20, changes.Count);
        Assert.All(changes, c => Assert.True(c.Length <= 301));
    }

    [Fact]
    public void Each_new_version_is_announced_once()
    {
        Assert.Equal("1.2.0", Found("1.2.0").ToTell("1.1.3"));
        Assert.Null(Found("1.2.0", told: "1.2.0").ToTell("1.1.3"));
        Assert.Equal("1.3.0", Found("1.3.0", told: "1.2.0").ToTell("1.1.3"));
        Assert.Null(Found("1.1.3").ToTell("1.1.3"));
        Assert.Null(Found("1.2.0").ToTell("1.2.0"));
        Assert.Null(new UpdateMemory().ToTell("1.1.3"));
    }

    [Fact]
    public void Checks_once_a_day_and_after_an_update()
    {
        Assert.True(new UpdateMemory().IsDue("1.1.3", Now));
        Assert.False(Found("1.1.3", hoursAgo: 23).IsDue("1.1.3", Now));
        Assert.True(Found("1.1.3", hoursAgo: 24).IsDue("1.1.3", Now));
        Assert.True(Found("1.2.0", hoursAgo: 1).IsDue("1.2.0", Now));
        Assert.False(Found(null, hoursAgo: 0.5, error: "offline").IsDue("1.1.3", Now));
        Assert.True(Found(null, hoursAgo: 1, error: "offline").IsDue("1.1.3", Now));
        Assert.True(Found("1.1.3", hoursAgo: -48).IsDue("1.1.3", Now)); // The clock was set back.
    }
}
