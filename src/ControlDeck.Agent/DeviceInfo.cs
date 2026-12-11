using ControlDeck.Core.Device;
using ControlDeck.Windows.Inspection;

namespace ControlDeck.Agent;

/// <summary>
/// Answers the read-only <c>device-info</c> command: drive health (kept for a
/// minute by <see cref="DriveReader"/>) and the laptop's details (kept for ten
/// minutes, since only a driver update changes them). The firmware controller
/// version and the battery come from the agent's own cached readings, so this
/// makes no firmware call of its own.
/// </summary>
public sealed class DeviceInfo(DriveReader drives, BatteryMeter batteryMeter, FirmwareMonitor firmware, ILogger<DeviceInfo> logger)
{
    private static readonly TimeSpan AboutCacheFor = TimeSpan.FromMinutes(10);

    private readonly Lock _gate = new();
    private (AboutReport? About, string? Error) _about;
    private DateTimeOffset _aboutAt = DateTimeOffset.MinValue;

    public DeviceInfoReport Read(string agentVersion)
    {
        var (driveReports, drivesError) = drives.Sample();
        var (about, aboutError) = ReadAbout();
        if (about is not null)
        {
            var (readings, _) = batteryMeter.Sample();
            var design = readings.Where(r => r.DesignedCapacity is > 0 and < uint.MaxValue).Sum(r => (double)r.DesignedCapacity);
            var full = readings.Where(r => r.FullChargedCapacity is > 0 and < uint.MaxValue).Sum(r => (double)r.FullChargedCapacity);
            about = about with
            {
                ControllerVersion = firmware.Latest.State?.ControllerVersion,
                BatteryDesignWh = design > 0 ? Math.Round(design / 1000, 1) : null,
                BatteryFullWh = full > 0 ? Math.Round(full / 1000, 1) : null,
                AgentVersion = agentVersion,
            };
        }

        return new DeviceInfoReport(driveReports, drivesError, about, aboutError, DateTimeOffset.Now);
    }

    private (AboutReport?, string?) ReadAbout()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _aboutAt >= AboutCacheFor)
            {
                try
                {
                    _about = (AboutReader.Read(), null);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "The laptop's details could not be read.");
                    _about = (null, ex.Message);
                }

                _aboutAt = now;
            }

            return _about;
        }
    }
}
