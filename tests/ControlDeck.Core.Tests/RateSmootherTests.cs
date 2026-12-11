using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

public class RateSmootherTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 22, 49, 0, TimeSpan.Zero);

    [Fact]
    public void The_first_reading_is_taken_as_it_is() =>
        Assert.Equal(-40_000, new RateSmoother(TimeSpan.FromSeconds(30)).Add(-40_000, Start));

    [Fact]
    public void A_spike_moves_the_average_only_a_little()
    {
        var smoother = new RateSmoother(TimeSpan.FromSeconds(30));
        smoother.Add(-32_000, Start);
        var after = smoother.Add(-48_000, Start.AddSeconds(5))!.Value;

        // Weight 1 - e^(-5/30) is about 0.15, so 16 W of spike moves it by about 2.5 W.
        Assert.InRange(after, -34_700, -34_400);
    }

    [Fact]
    public void A_repeated_reading_at_the_same_moment_changes_nothing()
    {
        var smoother = new RateSmoother(TimeSpan.FromSeconds(30));
        smoother.Add(-32_000, Start);
        Assert.Equal(-32_000, smoother.Add(-48_000, Start));
    }

    [Fact]
    public void A_steady_new_rate_is_reached_within_a_few_time_constants()
    {
        var smoother = new RateSmoother(TimeSpan.FromSeconds(30));
        smoother.Add(-40_000, Start);
        int? last = null;
        for (var s = 5; s <= 150; s += 5)
        {
            last = smoother.Add(-20_000, Start.AddSeconds(s));
        }

        Assert.InRange(last!.Value, -20_200, -20_000);
    }

    [Fact]
    public void Switching_between_charging_and_discharging_starts_again()
    {
        var smoother = new RateSmoother(TimeSpan.FromSeconds(30));
        smoother.Add(-40_000, Start);
        Assert.Equal(0, smoother.Add(0, Start.AddSeconds(5)));
        Assert.Equal(25_000, smoother.Add(25_000, Start.AddSeconds(10)));
    }

    [Fact]
    public void An_unknown_rate_starts_again()
    {
        var smoother = new RateSmoother(TimeSpan.FromSeconds(30));
        smoother.Add(-40_000, Start);
        Assert.Null(smoother.Add(null, Start.AddSeconds(5)));
        Assert.Equal(-20_000, smoother.Add(-20_000, Start.AddSeconds(10)));
    }
}
