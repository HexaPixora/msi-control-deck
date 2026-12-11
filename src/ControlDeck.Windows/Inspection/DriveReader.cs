using System.Management;
using System.Runtime.InteropServices;
using ControlDeck.Core.Device;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// Reads the internal drives, read-only, through Windows' Storage WMI only:
/// MSFT_PhysicalDisk, MSFT_Disk, MSFT_Partition and MSFT_Volume. Results are
/// kept for a minute. MSFT_StorageReliabilityCounter (temperature, wear, hours,
/// errors) is off unless <see cref="CountersSwitch"/> is "1": Windows may get it
/// through the same storage driver as below, and it has not been tested yet.
/// Do not send NVMe queries to the drive directly (IOCTL_STORAGE_QUERY_PROPERTY,
/// protocol specific): on 2026-12-12 Windows stopped with kernel memory
/// corruption (0x13A, 0x139) seconds after each run that did, on a laptop whose
/// drive is behind Intel's RST VMD driver (iaStorVD 20.8).
/// </summary>
public sealed class DriveReader
{
    /// <summary>Environment variable that lets a test agent, run as Administrator, try the drive counters.</summary>
    private const string CountersSwitch = "CONTROLDECK_DRIVE_COUNTERS";

    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
    private static readonly ManagementScope Scope = new(@"\\.\root\Microsoft\Windows\Storage");

    private readonly Lock _gate = new();
    private (IReadOnlyList<DriveReport> Drives, string? Error) _last = ([], null);
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    public (IReadOnlyList<DriveReport> Drives, string? Error) Sample()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _readAt >= CacheFor)
            {
                _last = ReadAll();
                _readAt = now;
            }

            return _last;
        }
    }

    private static (IReadOnlyList<DriveReport>, string?) ReadAll()
    {
        try
        {
            return (ReadReadings().Select(DriveHealth.Build).ToArray(), null);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return ([], $"Windows did not list the drives ({ex.Message.Trim()})");
        }
    }

    public static IReadOnlyList<DriveReading> ReadReadings()
    {
        var systemDisks = new HashSet<int>();
        foreach (var disk in Query("SELECT Number, IsSystem, IsBoot FROM MSFT_Disk"))
        {
            using (disk)
            {
                if (disk["IsSystem"] is true || disk["IsBoot"] is true)
                {
                    systemDisks.Add(Convert.ToInt32(disk["Number"]));
                }
            }
        }

        var letters = new Dictionary<char, int>();
        foreach (var partition in Query("SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
        {
            using (partition)
            {
                if (Letter(partition["DriveLetter"]) is { } letter)
                {
                    letters[letter] = Convert.ToInt32(partition["DiskNumber"]);
                }
            }
        }

        var volumes = new List<(int Disk, VolumeReading Volume)>();
        foreach (var volume in Query("SELECT DriveLetter, FileSystemLabel, Size, SizeRemaining FROM MSFT_Volume"))
        {
            using (volume)
            {
                if (Letter(volume["DriveLetter"]) is { } letter && letters.TryGetValue(letter, out var disk))
                {
                    volumes.Add((disk, new VolumeReading(letter, volume["FileSystemLabel"] as string, ToUInt64(volume["Size"]), ToUInt64(volume["SizeRemaining"]))));
                }
            }
        }

        var readings = new List<DriveReading>();
        foreach (var physical in Query("SELECT * FROM MSFT_PhysicalDisk"))
        {
            using (physical)
            {
                var busType = Convert.ToInt32(physical["BusType"]);
                if (!DriveHealth.IsInternal(busType) || !int.TryParse(physical["DeviceId"] as string, out var number))
                {
                    continue;
                }

                var notes = new List<string>();
                var (counters, countersError) = Reliability(physical);
                if (countersError is not null)
                {
                    notes.Add(countersError);
                }

                readings.Add(new DriveReading(
                    (physical["Model"] as string) ?? (physical["FriendlyName"] as string) ?? "Drive",
                    ToUInt64(physical["Size"]),
                    busType,
                    Convert.ToInt32(physical["MediaType"]),
                    Convert.ToInt32(physical["HealthStatus"]),
                    physical["FirmwareVersion"] as string,
                    systemDisks.Contains(number),
                    counters,
                    volumes.Where(v => v.Disk == number).Select(v => v.Volume).ToArray(),
                    notes.Count > 0 ? string.Join(" ", notes) : null));
            }
        }

        return readings.OrderByDescending(r => r.IsSystem).ToArray();
    }

    /// <summary>MSFT_StorageReliabilityCounter, off by default. Windows refuses it to anyone but Administrators.</summary>
    private static (ReliabilityCounters?, string?) Reliability(ManagementObject physical)
    {
        // First, so the installed agent (LocalSystem) never asks the drive for them.
        if (Environment.GetEnvironmentVariable(CountersSwitch) != "1")
        {
            return (null, "Temperature, wear, hours and errors are not read in this version.");
        }

        if (!SystemInspector.IsElevated())
        {
            return (null, "Windows' drive counters need Administrator rights.");
        }

        try
        {
            foreach (ManagementObject counter in physical.GetRelated("MSFT_StorageReliabilityCounter"))
            {
                using (counter)
                {
                    return (new ReliabilityCounters(
                        NonZero(counter["Temperature"]),
                        NonZero(counter["TemperatureMax"]),
                        counter["Wear"] is { } wear ? Convert.ToInt32(wear) : null,
                        counter["PowerOnHours"] is { } hours ? Convert.ToUInt64(hours) : null,
                        counter["ReadErrorsUncorrected"] is { } read ? Convert.ToUInt64(read) : null,
                        counter["WriteErrorsUncorrected"] is { } write ? Convert.ToUInt64(write) : null), null);
                }
            }

            return (null, null);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return (null, "Windows' drive counters need Administrator rights.");
        }
    }

    private static IEnumerable<ManagementObject> Query(string wql)
    {
        using var searcher = new ManagementObjectSearcher(Scope, new ObjectQuery(wql));
        using var results = searcher.Get();
        return results.Cast<ManagementObject>().ToArray();
    }

    private static char? Letter(object? value) => value switch
    {
        char c when char.IsAsciiLetter(c) => char.ToUpperInvariant(c),
        ushort u when char.IsAsciiLetter((char)u) => char.ToUpperInvariant((char)u),
        _ => null,
    };

    private static ulong ToUInt64(object? value) => value is null ? 0 : Convert.ToUInt64(value);

    private static int? NonZero(object? value) => value is null || Convert.ToInt32(value) == 0 ? null : Convert.ToInt32(value);
}
