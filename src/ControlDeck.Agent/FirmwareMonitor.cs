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

    public FirmwareStatus Latest => _latest;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var transport = new WmiFirmwareTransport();
                var reader = new FirmwareReader(transport);
                logger.LogInformation("Firmware channel opened.");

                for (var tick = 0; !stoppingToken.IsCancellationRequested; tick++)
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

                    await Task.Delay(SensorInterval, stoppingToken);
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
