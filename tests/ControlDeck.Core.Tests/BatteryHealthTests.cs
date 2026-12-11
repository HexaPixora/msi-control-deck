using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

public class BatteryHealthTests
{
    private const uint SystemBattery = 0x80000000;

    private static BatteryReading Reading(
        uint powerState,
        int rate,
        uint capacity = 30_000,
        uint design = 52_000,
        uint full = 32_000,
        uint cycles = 0,
        uint estimatedSeconds = BatteryHealth.UnknownTime,
        uint capabilities = SystemBattery) =>
        new(capabilities, "LION", design, full, cycles, powerState, capacity, 12_000, rate, estimatedSeconds);

    [Fact]
    public void Plugged_in_and_idle_reports_wear_but_no_rate_or_times()
    {
        // The figures read from the laptop while plugged in at the charge limit.
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.PowerOnLine, 0, capacity: 30_028, design: 52_007, full: 31_795)]);

        Assert.True(report.Present);
        Assert.Equal("LION", report.Chemistry);
        Assert.Equal(52.0, report.DesignCapacityWh);
        Assert.Equal(31.8, report.FullChargeCapacityWh);
        Assert.Equal(30.0, report.RemainingWh);
        Assert.Equal(38.9, report.WearPercent);
        Assert.True(report.PluggedIn);
        Assert.False(report.Charging);
        Assert.False(report.Discharging);
        Assert.Equal(0.0, report.RateWatts);
        Assert.Null(report.MinutesToFull);
        Assert.Null(report.MinutesToEmpty);
    }

    [Fact]
    public void A_cycle_count_of_zero_means_not_reported()
    {
        Assert.Null(BatteryHealth.FromReadings([Reading(BatteryHealth.PowerOnLine, 0, cycles: 0)]).CycleCount);
        Assert.Equal(212, BatteryHealth.FromReadings([Reading(BatteryHealth.PowerOnLine, 0, cycles: 212)]).CycleCount);
    }

    [Fact]
    public void Discharging_works_time_left_out_from_the_rate_not_the_windows_estimate()
    {
        // Windows' estimate follows the momentary rate; the rate passed in is already averaged.
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.Discharging, -15_000, estimatedSeconds: 2_400)]);

        Assert.True(report.Discharging);
        Assert.False(report.PluggedIn);
        Assert.Equal(-15.0, report.RateWatts);
        Assert.Equal(120, report.MinutesToEmpty);
        Assert.Null(report.MinutesToFull);
    }

    [Fact]
    public void Without_a_rate_the_windows_estimate_is_used()
    {
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.Discharging, BatteryHealth.UnknownRate, estimatedSeconds: 7_230)]);
        Assert.Equal(121, report.MinutesToEmpty);
    }

    [Fact]
    public void Discharging_without_an_estimate_works_it_out_from_the_rate()
    {
        // 30 Wh at 15 W is two hours.
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.Discharging, -15_000)]);
        Assert.Equal(120, report.MinutesToEmpty);
    }

    [Fact]
    public void An_unsigned_discharge_rate_is_made_negative()
    {
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.Discharging, 15_000)]);
        Assert.Equal(-15.0, report.RateWatts);
        Assert.Equal(120, report.MinutesToEmpty);
    }

    [Fact]
    public void Charging_counts_to_full_without_a_limit()
    {
        // 2 Wh to go at 24 W is five minutes.
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.PowerOnLine | BatteryHealth.Charging, 24_000, capacity: 30_000, full: 32_000)]);

        Assert.True(report.Charging);
        Assert.Equal(24.0, report.RateWatts);
        Assert.Equal(5, report.MinutesToFull);
        Assert.Null(report.MinutesToEmpty);
    }

    [Fact]
    public void Charging_counts_to_the_charge_limit_when_one_is_set()
    {
        // 80% of 32 Wh is 25.6 Wh; from 16 Wh at 24 W that is 24 minutes.
        var report = BatteryHealth.FromReadings(
            [Reading(BatteryHealth.PowerOnLine | BatteryHealth.Charging, 24_000, capacity: 16_000, full: 32_000)],
            chargeLimitPercent: 80);
        Assert.Equal(24, report.MinutesToFull);
    }

    [Theory]
    [InlineData(30_000, 32_000, 0, null)]
    [InlineData(30_000, 32_000, -5_000, null)]
    [InlineData(32_000, 32_000, 10_000, 0)]
    [InlineData(31_000, 32_000, 7_000, 9)]
    public void Minutes_to_full(long remaining, long full, long rate, int? expected) =>
        Assert.Equal(expected, BatteryHealth.MinutesToFull(remaining, full, rate, null));

    [Fact]
    public void Already_past_the_limit_is_zero_minutes() =>
        Assert.Equal(0, BatteryHealth.MinutesToFull(30_000, 32_000, 10_000, 60));

    [Theory]
    [InlineData(52_000L, 52_000L, 0.0)]
    [InlineData(50_000L, 40_000L, 20.0)]
    [InlineData(50_000L, 55_000L, 0.0)]
    [InlineData(0L, 40_000L, null)]
    [InlineData(50_000L, 0L, null)]
    [InlineData(null, 40_000L, null)]
    public void Wear_is_lost_design_capacity(long? design, long? full, double? expected) =>
        Assert.Equal(expected, BatteryHealth.WearPercent(design, full));

    [Fact]
    public void Unknown_rate_and_estimate_give_no_watts_or_times()
    {
        var report = BatteryHealth.FromReadings([Reading(BatteryHealth.Discharging, BatteryHealth.UnknownRate)]);
        Assert.Null(report.RateWatts);
        Assert.Null(report.MinutesToEmpty);
    }

    [Fact]
    public void Relative_capacity_gives_no_energy_figures()
    {
        var report = BatteryHealth.FromReadings(
            [Reading(BatteryHealth.Discharging, -15_000, capabilities: SystemBattery | BatteryHealth.CapacityRelative)]);

        Assert.True(report.Present);
        Assert.Null(report.WearPercent);
        Assert.Null(report.RateWatts);
        Assert.Null(report.FullChargeCapacityWh);
        Assert.Null(report.MinutesToEmpty);
    }

    [Fact]
    public void Two_batteries_are_added_together()
    {
        var report = BatteryHealth.FromReadings(
        [
            Reading(BatteryHealth.Discharging, -10_000, capacity: 20_000, design: 40_000, full: 30_000, estimatedSeconds: 3_600),
            Reading(BatteryHealth.Discharging, -5_000, capacity: 10_000, design: 20_000, full: 20_000),
        ]);

        Assert.Equal(60.0, report.DesignCapacityWh);
        Assert.Equal(50.0, report.FullChargeCapacityWh);
        Assert.Equal(16.7, report.WearPercent);
        Assert.Equal(-15.0, report.RateWatts);
        // Worked out from the totals, not one battery's estimate: 30 Wh at 15 W.
        Assert.Equal(120, report.MinutesToEmpty);
    }

    [Fact]
    public void No_battery_is_reported_as_missing()
    {
        var report = BatteryHealth.FromReadings([]);
        Assert.False(report.Present);
        Assert.Null(report.Error);
    }
}
