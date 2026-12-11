namespace ControlDeck.Core.Performance;

/// <summary>
/// One reading for the live graphs. Any value can be missing (null), for
/// example the GPU power while the graphics card is not being read.
/// </summary>
public sealed record HistorySample(
    DateTimeOffset At,
    double? CpuTemperatureC,
    double? GpuTemperatureC,
    double? CpuSpeedGhz,
    double? FanRpm,
    double? GpuPowerW,
    double? CpuLoadPercent,
    double? GpuLoadPercent);

/// <summary>
/// A fixed-size ring of the latest samples. Adding past the capacity drops
/// the oldest. Safe to use from the sampling loop and the pipe server at once.
/// </summary>
public sealed class HistoryBuffer<T>
{
    private readonly T[] _items;
    private readonly Lock _gate = new();
    private int _next;
    private int _count;

    public HistoryBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _items = new T[capacity];
    }

    public int Capacity => _items.Length;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public void Add(T item)
    {
        lock (_gate)
        {
            _items[_next] = item;
            _next = (_next + 1) % _items.Length;
            _count = Math.Min(_count + 1, _items.Length);
        }
    }

    /// <summary>The samples held now, oldest first.</summary>
    public T[] Snapshot()
    {
        lock (_gate)
        {
            var result = new T[_count];
            var start = (_next - _count + _items.Length) % _items.Length;
            for (var i = 0; i < _count; i++)
            {
                result[i] = _items[(start + i) % _items.Length];
            }

            return result;
        }
    }
}

public static class HistoryDownsampler
{
    /// <summary>
    /// Cuts the samples down to at most <paramref name="maxPoints"/> by
    /// averaging equal runs of neighbours. Each value is averaged over the
    /// samples that have it and stays null only when none of the run has it.
    /// A run takes the time of its last sample, so the newest point keeps the
    /// newest time. Input must be oldest first.
    /// </summary>
    public static IReadOnlyList<HistorySample> Downsample(IReadOnlyList<HistorySample> samples, int maxPoints)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 1);
        if (samples.Count <= maxPoints)
        {
            return samples;
        }

        var size = (int)Math.Ceiling(samples.Count / (double)maxPoints);
        var result = new List<HistorySample>(maxPoints);
        // Runs are counted from the newest end, so the latest reading is never mixed into a half-empty run.
        var firstRun = samples.Count % size;
        if (firstRun > 0)
        {
            result.Add(Average(samples, 0, firstRun));
        }

        for (var start = firstRun; start < samples.Count; start += size)
        {
            result.Add(Average(samples, start, size));
        }

        return result;
    }

    private static HistorySample Average(IReadOnlyList<HistorySample> samples, int start, int length)
    {
        double? Mean(Func<HistorySample, double?> pick)
        {
            double sum = 0;
            var n = 0;
            for (var i = start; i < start + length; i++)
            {
                if (pick(samples[i]) is { } v)
                {
                    sum += v;
                    n++;
                }
            }

            return n == 0 ? null : sum / n;
        }

        return new HistorySample(
            samples[start + length - 1].At,
            Mean(s => s.CpuTemperatureC),
            Mean(s => s.GpuTemperatureC),
            Mean(s => s.CpuSpeedGhz),
            Mean(s => s.FanRpm),
            Mean(s => s.GpuPowerW),
            Mean(s => s.CpuLoadPercent),
            Mean(s => s.GpuLoadPercent));
    }
}

/// <summary>
/// What the agent's <c>history</c> command returns: samples oldest first,
/// the sampling interval and how many samples the agent keeps.
/// </summary>
public sealed record HistoryReport(
    double IntervalSeconds,
    int Capacity,
    IReadOnlyList<HistorySample> Samples,
    string? GpuError);
