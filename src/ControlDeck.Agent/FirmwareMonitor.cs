using ControlDeck.Core.Firmware;
using ControlDeck.Core.Models;
using ControlDeck.Windows.Firmware;

namespace ControlDeck.Agent;

/// <summary>
/// Polls the firmware (reads only) and keeps the latest state for the pipe
/// server. When the firmware cannot be reached, for example because the agent
/// is not elevated, it reports that and retries slowly.
/// </summary>
public sealed class FirmwareMonitor(ILogger<FirmwareMonitor> logger) : BackgroundService
{
    private static readonly TimeSpan SensorInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(60);
    private const int FullReadEvery = 6; // full state every 30 s, sensors in between

    private volatile FirmwareStatus _latest = new(false, "not read yet", null, null);

    // One firmware call at a time: the monitoring loop and writes share this gate.
    private readonly Lock _channel = new();
    private WmiFirmwareTransport? _transport;
    private FirmwareReader? _reader;

    public FirmwareStatus Latest => _latest;

    public FirmwareWriteResult SetCoolerBoost(bool on) =>
        Write($"Cooler Boost {(on ? "on" : "off")}", writer => writer.SetCoolerBoost(on));

    public FirmwareWriteResult SetPerformanceMode(PerformanceMode mode) =>
        Write($"Performance mode {mode}", writer => writer.SetPerformanceMode(mode));

    /// <summary>Read-only. Returns the registers, or the reason they could not be read.</summary>
    public (GpuSwitchRegisters? Registers, string? Error) ReadGpuSwitchRegisters()
    {
        lock (_channel)
        {
            if (_reader is null)
            {
                return (null, _latest.Error ?? "The firmware is not available.");
            }

            try
            {
                return (_reader.ReadGpuSwitchRegisters(), null);
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException)
            {
                logger.LogWarning("GPU switch registers not read: {Message}", ex.Message);
                return (null, ex.Message);
            }
        }
    }

    /// <summary>Runs the whole graphics switch sequence while holding the firmware channel.</summary>
    public GpuSwitchResult SwitchGpu(GpuMode mode, IGpuSwitchVariable variable)
    {
        lock (_channel)
        {
            if (_transport is null || _reader is null || _latest.State is null)
            {
                return new GpuSwitchResult(false, false, _latest.Error ?? "The firmware is not available.");
            }

            var writer = new FirmwareWriter(_transport, _reader, new FirmwareWritePolicy());
            var result = new GpuSwitcher(variable, writer).Switch(mode, _latest.State);
            logger.LogInformation("Graphics mode {Mode}: applied={Applied} {Message}", mode, result.Applied, result.Message);
            return result;
        }
    }

    private FirmwareWriteResult Write(string what, Func<FirmwareWriter, FirmwareWriteResult> action)
    {
        lock (_channel)
        {
            if (_transport is null || _reader is null)
            {
                return new FirmwareWriteResult(false, _latest.Error ?? "The firmware is not available.", null);
            }

            var result = action(new FirmwareWriter(_transport, _reader, new FirmwareWritePolicy()));
            if (result.State is not null)
            {
                _latest = new FirmwareStatus(true, null, result.State, DateTimeOffset.Now);
            }

            logger.LogInformation("{What}: applied={Applied} {Message}", what, result.Applied, result.Message);
            return result;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var transport = new WmiFirmwareTransport();
                var reader = new FirmwareReader(transport);
                logger.LogInformation("Firmware channel opened.");

                lock (_channel)
                {
                    _transport = transport;
                    _reader = reader;
                }

                try
                {
                    for (var tick = 0; !stoppingToken.IsCancellationRequested; tick++)
                    {
                        lock (_channel)
                        {
                            if (tick % FullReadEvery == 0 || _latest.State is null)
                            {
                                _latest = new FirmwareStatus(true, null, reader.ReadState(), DateTimeOffset.Now);
                            }
                            else
                            {
                                var (cpu, gpu, rpm) = reader.ReadSensors();
                                _latest = new FirmwareStatus(
                                    true,
                                    null,
                                    _latest.State with { CpuTemperatureC = cpu, GpuTemperatureC = gpu, FanRpm = rpm },
                                    DateTimeOffset.Now);
                            }
                        }

                        await Task.Delay(SensorInterval, stoppingToken);
                    }
                }
                finally
                {
                    lock (_channel)
                    {
                        _transport = null;
                        _reader = null;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is FirmwareException or System.Management.ManagementException or UnauthorizedAccessException)
            {
                logger.LogWarning("Firmware unavailable: {Message}", ex.Message);
                _latest = new FirmwareStatus(false, ex.Message, null, DateTimeOffset.Now);
                try
                {
                    await Task.Delay(RetryInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
