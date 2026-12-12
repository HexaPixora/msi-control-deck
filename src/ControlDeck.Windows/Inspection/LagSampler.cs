using ControlDeck.Core.Performance;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// Takes one second of lag readings from Windows and nvidia-smi. The CPU
/// temperature and fan speed are passed in, because they come from the firmware reader the
/// agent already runs. Reads only.
/// </summary>
public sealed class LagSampler(CpuMeter cpuMeter, LoadMeter loadMeter, SystemInspector inspector) : IDisposable
{
    private static readonly TimeSpan GpuMaxAge = TimeSpan.FromSeconds(3);

    private readonly ProcessCpuTracker _processes = new();
    private NvidiaSmiStream? _gpu;

    public string? GpuError => _gpu?.Error;

    /// <summary>Starts nvidia-smi in loop mode; call before the first sample of a recording.</summary>
    public void Begin()
    {
        _gpu?.Dispose();
        _gpu = new NvidiaSmiStream();
        _processes.Sample(); // sets the baseline for the first second
    }

    /// <summary>Stops nvidia-smi.</summary>
    public void End()
    {
        _gpu?.Dispose();
        _gpu = null;
    }

    public (LagSample Sample, IReadOnlyList<string> Running) Sample(double? cpuTemperatureC, int? fanRpm)
    {
        var (speed, limit, _) = cpuMeter.Sample();
        var (busy, hardFaults, _) = loadMeter.Sample();
        var gpu = _gpu?.Latest(GpuMaxAge);
        var (top, running) = _processes.Sample();

        long used = 0, total = 0;
        try
        {
            var memory = inspector.SampleMemory();
            used = memory.UsedBytes;
            total = memory.TotalBytes;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Left at zero: the report skips memory for this second.
        }

        var sample = new LagSample(
            DateTimeOffset.Now,
            cpuTemperatureC,
            speed,
            limit,
            busy,
            gpu?.TemperatureC,
            gpu?.PowerW,
            gpu?.ClockMhz,
            gpu?.UtilizationPercent,
            gpu?.Reasons,
            used,
            total,
            hardFaults,
            top,
            fanRpm);
        return (sample, running);
    }

    public void Dispose() => End();
}
