using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Tests;

public class AutoBoostTests
{
    private static readonly AutoBoostSettings On = new(true, 88, 75);
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(int seconds) => Start.AddSeconds(seconds);

    [Fact]
    public void Turns_on_only_after_two_hot_samples_in_a_row()
    {
        var rule = new AutoBoostRule();

        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 90, 70, false, At(0)));
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 80, 70, false, At(5)));   // spike ended
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 89, 70, false, At(10)));
        Assert.Equal(AutoBoostAction.TurnOn, rule.Evaluate(On, 70, 91, false, At(15))); // GPU counts too
        Assert.True(rule.Active);
    }

    [Fact]
    public void Turns_off_once_the_last_minute_averages_below_the_lower_temperature()
    {
        var rule = Heated(); // on at second 5

        for (var second = 10; second < 65; second += 5)
        {
            Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 70, 60, true, At(second))); // cool, but not a minute yet
        }

        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 70, 60, true, At(65)));
        Assert.Equal(AutoBoostAction.TurnOff, rule.Evaluate(On, 70, 60, true, At(70)));
        Assert.False(rule.Active);
    }

    [Fact]
    public void Single_sample_spikes_do_not_keep_the_fans_on()
    {
        // The pattern read from the laptop with the fans at full speed: mostly 73-74, one sample in six at 79-84.
        var rule = Heated();
        int[] readings = [79, 74, 73, 73, 73, 84];

        var actions = Enumerable.Range(0, 14)
            .Select(i => rule.Evaluate(On with { OffBelowC = 77 }, readings[i % readings.Length], 64, true, At(10 + (i * 5))))
            .ToList();

        Assert.Contains(AutoBoostAction.TurnOff, actions);
    }

    [Fact]
    public void Staying_warm_or_getting_hot_again_keeps_the_fans_on()
    {
        var rule = Heated();

        for (var second = 10; second < 300; second += 5)
        {
            Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 80, 70, true, At(second))); // between the two lines
        }

        var hotAgain = Heated();
        for (var second = 10; second < 60; second += 5)
        {
            hotAgain.Evaluate(On, 70, 60, true, At(second));
        }

        Assert.Equal(AutoBoostAction.None, hotAgain.Evaluate(On, 90, 60, true, At(60)));  // hot: the minute starts over
        Assert.Equal(AutoBoostAction.None, hotAgain.Evaluate(On, 70, 60, true, At(110)));
        Assert.Equal(AutoBoostAction.TurnOff, hotAgain.Evaluate(On, 70, 60, true, At(125)));
    }

    [Fact]
    public void A_boost_switched_on_by_hand_is_never_switched_off()
    {
        var rule = new AutoBoostRule();

        for (var second = 0; second < 600; second += 5)
        {
            Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 50, 45, true, At(second)));
        }
    }

    [Fact]
    public void Switching_it_off_by_hand_pauses_the_rule_until_cool()
    {
        var rule = Heated();

        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 92, 80, false, At(20))); // user switched it off
        Assert.True(rule.Paused);
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 93, 80, false, At(25))); // still hot: stays off
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 70, 60, false, At(30))); // cooled: rule is back
        Assert.False(rule.Paused);
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 90, 60, false, At(35)));
        Assert.Equal(AutoBoostAction.TurnOn, rule.Evaluate(On, 90, 60, false, At(40)));
    }

    [Fact]
    public void Disabling_releases_a_boost_the_rule_turned_on_and_nothing_else()
    {
        var off = On with { Enabled = false };

        Assert.Equal(AutoBoostAction.TurnOff, Heated().Evaluate(off, 92, 80, true, At(20)));
        Assert.Equal(AutoBoostAction.None, new AutoBoostRule().Evaluate(off, 95, 95, true, At(0)));
        Assert.Equal(AutoBoostAction.None, new AutoBoostRule().Evaluate(off, 95, 95, false, At(0)));
    }

    [Fact]
    public void Unbelievable_readings_are_ignored()
    {
        var rule = new AutoBoostRule();

        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 0, 0, false, At(0)));
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 255, 0, false, At(5)));
        Assert.Equal(AutoBoostAction.None, rule.Evaluate(On, 255, 0, false, At(10)));
    }

    [Fact]
    public void A_failed_turn_on_is_tried_again()
    {
        var rule = new AutoBoostRule();
        rule.Evaluate(On, 90, 70, false, At(0));
        Assert.Equal(AutoBoostAction.TurnOn, rule.Evaluate(On, 90, 70, false, At(5)));
        rule.WriteFailed(AutoBoostAction.TurnOn);

        Assert.False(rule.Paused);
        rule.Evaluate(On, 90, 70, false, At(10));
        Assert.Equal(AutoBoostAction.TurnOn, rule.Evaluate(On, 90, 70, false, At(15)));
    }

    [Theory]
    [InlineData(88, 75, true)]
    [InlineData(69, 60, false)]  // turn-on too low
    [InlineData(96, 75, false)]  // turn-on too high
    [InlineData(88, 84, false)]  // gap under 5
    [InlineData(88, 49, false)]  // turn-off too low
    public void Settings_are_checked(int onAt, int offBelow, bool valid) =>
        Assert.Equal(valid, new AutoBoostSettings(true, onAt, offBelow).Problem() is null);

    private static AutoBoostRule Heated()
    {
        var rule = new AutoBoostRule();
        rule.Evaluate(On, 90, 70, false, At(0));
        Assert.Equal(AutoBoostAction.TurnOn, rule.Evaluate(On, 90, 70, false, At(5)));
        return rule;
    }
}
