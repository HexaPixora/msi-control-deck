using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

public class TemperatureAlertTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Feeds a reading every 5 s for <paramref name="seconds"/>; returns the seconds at which it fired.</summary>
    private static List<int> Run(TemperatureAlert alert, int from, int seconds, double? celsius, int limit = 95)
    {
        var fired = new List<int>();
        for (var t = from; t <= from + seconds; t += 5)
        {
            if (alert.Add(celsius, limit, Start.AddSeconds(t)))
            {
                fired.Add(t);
            }
        }

        return fired;
    }

    [Fact]
    public void It_fires_once_the_cpu_has_stayed_above_the_limit_for_a_minute()
    {
        var alert = new TemperatureAlert();
        Assert.Equal([60], Run(alert, 0, 90, 97));
    }

    [Fact]
    public void At_the_limit_is_not_above_it() => Assert.Empty(Run(new TemperatureAlert(), 0, 120, 95));

    [Fact]
    public void A_dip_below_the_limit_starts_the_minute_again()
    {
        var alert = new TemperatureAlert();
        Assert.Empty(Run(alert, 0, 50, 97));
        Assert.False(alert.Add(90, 95, Start.AddSeconds(55)));
        Assert.Equal([120], Run(alert, 60, 60, 97));
    }

    [Fact]
    public void After_a_warning_the_next_waits_ten_minutes()
    {
        var alert = new TemperatureAlert();
        var fired = Run(alert, 0, 1300, 98);
        Assert.Equal([60, 660, 1260], fired);
    }

    [Fact]
    public void A_missing_reading_starts_the_minute_again()
    {
        var alert = new TemperatureAlert();
        Assert.Empty(Run(alert, 0, 40, 97));
        Assert.False(alert.Add(null, 95, Start.AddSeconds(45)));
        Assert.Empty(Run(alert, 50, 55, 97));
        Assert.True(alert.Add(97, 95, Start.AddSeconds(110)));
    }

    [Fact]
    public void A_long_gap_between_readings_starts_the_minute_again()
    {
        var alert = new TemperatureAlert();
        Assert.False(alert.Add(97, 95, Start));
        Assert.False(alert.Add(97, 95, Start.AddSeconds(70)));
        Assert.False(alert.Add(97, 95, Start.AddSeconds(100)));
        Assert.True(alert.Add(97, 95, Start.AddSeconds(130)));
    }

    [Fact]
    public void Changing_the_limit_starts_the_minute_again()
    {
        var alert = new TemperatureAlert();
        Assert.Empty(Run(alert, 0, 40, 97, limit: 95));
        Assert.Empty(Run(alert, 45, 55, 97, limit: 90));
        Assert.True(alert.Add(97, 90, Start.AddSeconds(105)));
    }

    [Theory]
    [InlineData(null, 95)]
    [InlineData(40, 70)]
    [InlineData(120, 100)]
    [InlineData(88, 88)]
    public void Limits_are_kept_in_range(int? asked, int expected) =>
        Assert.Equal(expected, TemperatureAlert.ClampLimit(asked));
}
