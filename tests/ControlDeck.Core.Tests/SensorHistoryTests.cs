using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

public class SensorHistoryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static HistorySample At(int second, double? cpu = null, double? gpuPower = null) =>
        new(Start.AddSeconds(second), cpu, null, null, null, gpuPower, null, null);

    [Fact]
    public void An_empty_buffer_gives_nothing() => Assert.Empty(new HistoryBuffer<int>(3).Snapshot());

    [Fact]
    public void Below_capacity_the_items_come_back_oldest_first()
    {
        var buffer = new HistoryBuffer<int>(5);
        buffer.Add(1);
        buffer.Add(2);
        Assert.Equal([1, 2], buffer.Snapshot());
        Assert.Equal(2, buffer.Count);
    }

    [Fact]
    public void Past_capacity_the_oldest_are_dropped()
    {
        var buffer = new HistoryBuffer<int>(3);
        for (var i = 1; i <= 7; i++)
        {
            buffer.Add(i);
        }

        Assert.Equal([5, 6, 7], buffer.Snapshot());
        Assert.Equal(3, buffer.Count);
    }

    [Fact]
    public void A_zero_capacity_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new HistoryBuffer<int>(0));

    [Fact]
    public void Few_samples_are_returned_unchanged()
    {
        HistorySample[] samples = [At(0, 80), At(2, 82)];
        Assert.Same(samples, HistoryDownsampler.Downsample(samples, 10));
    }

    [Fact]
    public void Runs_are_averaged_and_keep_the_time_of_their_last_sample()
    {
        HistorySample[] samples = [At(0, 80), At(1, 82), At(2, 90), At(3, 94)];
        var result = HistoryDownsampler.Downsample(samples, 2);

        Assert.Equal(2, result.Count);
        Assert.Equal(81, result[0].CpuTemperatureC);
        Assert.Equal(Start.AddSeconds(1), result[0].At);
        Assert.Equal(92, result[1].CpuTemperatureC);
        Assert.Equal(Start.AddSeconds(3), result[1].At);
    }

    [Fact]
    public void A_short_run_goes_at_the_old_end_so_the_newest_point_is_a_full_run()
    {
        HistorySample[] samples = [At(0, 70), At(1, 80), At(2, 82), At(3, 90), At(4, 94)];
        var result = HistoryDownsampler.Downsample(samples, 3);

        Assert.Equal([70, 81, 92], result.Select(s => s.CpuTemperatureC));
        Assert.Equal(Start.AddSeconds(4), result[^1].At);
    }

    [Fact]
    public void Missing_values_are_skipped_and_stay_missing_only_when_the_whole_run_lacks_them()
    {
        HistorySample[] samples = [At(0, 80, null), At(1, 84, 12), At(2, 86, null), At(3, 88, null)];
        var result = HistoryDownsampler.Downsample(samples, 2);

        Assert.Equal(12, result[0].GpuPowerW);
        Assert.Null(result[1].GpuPowerW);
    }

    [Fact]
    public void Ten_minutes_at_two_seconds_fits_in_the_point_limit()
    {
        var samples = Enumerable.Range(0, 300).Select(i => At(i * 2, 80 + i % 5)).ToArray();
        var result = HistoryDownsampler.Downsample(samples, 120);

        Assert.True(result.Count <= 120);
        Assert.Equal(samples[^1].At, result[^1].At);
    }
}
