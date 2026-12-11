using ControlDeck.Core.Performance;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// Keeps the last ten minutes of readings for the panel's live graphs, one
/// sample every two seconds. Reads only, and adds no firmware reads of its
/// own: temperatures and the fan come from the latest firmware reading,
/// CPU speed from the shared CPU meter, CPU load from the Windows counters.
/// The graphics card's power and load come from nvidia-smi, which is only
/// run while the panel is showing the graphs, so the card can sleep otherwise.
/// </summary>
public sealed class HistoryRecorder(FirmwareMonitor firmware, CpuMeter cpuMeter, ILogger<HistoryRecorder> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>Ten minutes at <see cref="Interval"/>.</summary>
    public const int Capacity = 300;

    /// <summary>The most points sent to the panel; the line stays smooth at any window size.</summary>
    public const int MaxPoints = 150;

    /// <summary>How long one request from the open graphs keeps nvidia-smi running.</summary>
    private static readonly TimeSpan WatchLease = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan FirmwareMaxAge = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan GpuMaxAge = TimeSpan.FromSeconds(5);

    private readonly HistoryBuffer<HistorySample> _buffer = new(Capacity);
    private readonly Lock _gpuGate = new();
    private NvidiaSmiStream? _gpu;
    private long _watchedUntilTicks;

    /// <summary>
    /// The graphs: up to <see cref="MaxPoints"/> samples, oldest first. Also
    /// keeps nvidia-smi running for a little while when the graph on screen shows
    /// its readings; other graphs leave the card alone, so it can sleep.
    /// </summary>
    public HistoryReport Graphs(bool readGpu = true)
    {
        if (readGpu)
        {
            Interlocked.Exchange(ref _watchedUntilTicks, (DateTimeOffset.UtcNow + WatchLease).UtcTicks);
        }

        string? gpuError;
        lock (_gpuGate)
        {
            gpuError = _gpu?.Error;
        }

        return new HistoryReport(Interval.TotalSeconds, Capacity, HistoryDownsampler.Downsample(_buffer.Snapshot(), MaxPoints), gpuError);
    }

    /// <summary>Only the newest sample, for the tray app's temperature alert. Does not start nvidia-smi.</summary>
    public HistoryReport Latest()
    {
        var all = _buffer.Snapshot();
        return new HistoryReport(Interval.TotalSeconds, Capacity, all.Length > 0 ? [all[^1]] : [], null);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var load = new LoadMeter();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _buffer.Add(Sample(load));
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "History sample failed.");
                }

                await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
        finally
        {
            lock (_gpuGate)
            {
                _gpu?.Dispose();
                _gpu = null;
            }
        }
    }

    private HistorySample Sample(LoadMeter load)
    {
        var now = DateTimeOffset.Now;
        var state = firmware.Latest is { Available: true, State: { } s, ReadAt: { } readAt } && now - readAt <= FirmwareMaxAge ? s : null;
        var (speedMhz, _, _) = cpuMeter.Sample();
        var (busy, _, _) = load.Sample();
        var gpu = GpuReading(now);

        return new HistorySample(
            now,
            state is { CpuTemperatureC: > 0 } ? state.CpuTemperatureC : null,
            state is { GpuTemperatureC: > 0 } ? state.GpuTemperatureC : null,
            speedMhz is { } mhz ? Math.Round(mhz / 1000.0, 2) : null,
            state?.FanRpm,
            gpu?.PowerW,
            busy,
            gpu?.UtilizationPercent);
    }

    /// <summary>Starts or stops nvidia-smi by whether the graphs were asked for lately.</summary>
    private GpuReading? GpuReading(DateTimeOffset now)
    {
        var watched = now.UtcTicks <= Interlocked.Read(ref _watchedUntilTicks);
        lock (_gpuGate)
        {
            if (!watched)
            {
                if (_gpu is not null)
                {
                    _gpu.Dispose();
                    _gpu = null;
                    logger.LogInformation("Graphs closed; nvidia-smi stopped.");
                }

                return null;
            }

            if (_gpu is null)
            {
                _gpu = new NvidiaSmiStream((int)Interval.TotalMilliseconds);
                logger.LogInformation("Graphs open; nvidia-smi started{Error}.", _gpu.Error is { } e ? $" with a problem: {e}" : "");
            }

            return _gpu.Latest(GpuMaxAge);
        }
    }
}
