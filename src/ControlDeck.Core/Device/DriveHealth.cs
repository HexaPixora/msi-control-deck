using System.Globalization;

namespace ControlDeck.Core.Device;

/// <summary>How a drive, a volume or one finding is judged.</summary>
public enum DriveVerdict
{
    Good,
    Warn,
    Bad,
}

/// <summary>
/// What Windows' Storage WMI reliability counters report for a drive
/// (MSFT_StorageReliabilityCounter; readable by Administrators only). Null: not reported.
/// </summary>
public sealed record ReliabilityCounters(
    int? TemperatureC,
    int? TemperatureMaxC,
    int? WearPercent,
    ulong? PowerOnHours,
    ulong? ReadErrorsUncorrected,
    ulong? WriteErrorsUncorrected);

/// <summary>One volume with a drive letter, as MSFT_Volume reports it.</summary>
public sealed record VolumeReading(char Letter, string? Label, ulong SizeBytes, ulong FreeBytes);

/// <summary>
/// Everything read about one physical drive, raw: the MSFT_PhysicalDisk
/// fields, the reliability counters when Windows gives them, and its lettered volumes.
/// </summary>
public sealed record DriveReading(
    string Model,
    ulong SizeBytes,
    int BusType,
    int MediaType,
    int HealthStatus,
    string? FirmwareVersion,
    bool IsSystem,
    ReliabilityCounters? Counters,
    IReadOnlyList<VolumeReading> Volumes,
    string? Note = null);

/// <param name="Id">What it is about: "health", "wear", "heat", "errors", or the volume such as "C:". Empty from older versions.</param>
public sealed record DriveWarning(DriveVerdict Level, string Text, string Id = "");

public sealed record VolumeReport(string Letter, string? Label, ulong SizeBytes, ulong FreeBytes, double FreePercent, DriveVerdict Verdict);

/// <summary>
/// One internal drive as the panel shows it. Null means the drive or Windows
/// does not report that figure. <see cref="WearPercent"/> is the share of the
/// rated life used; it can pass 100.
/// </summary>
public sealed record DriveReport(
    string Model,
    ulong SizeBytes,
    string Bus,
    string Kind,
    string Health,
    string? FirmwareVersion,
    bool IsSystem,
    int? TemperatureC,
    int TemperatureLimitC,
    int? WearPercent,
    ulong? PowerOnHours,
    ulong? ReadErrors,
    ulong? WriteErrors,
    IReadOnlyList<VolumeReport> Volumes,
    IReadOnlyList<DriveWarning> Warnings,
    DriveVerdict Verdict,
    string? Note);

/// <summary>Turns raw drive readings into the figures and plain-word warnings the panel shows.</summary>
public static class DriveHealth
{
    /// <summary>The usual upper limit for SSDs; from here on the drive is judged hot.</summary>
    public const int TemperatureWarnC = 70;

    public const int TemperatureBadC = 80;

    /// <summary>The <see cref="DriveWarning.Id"/> of a warning about the temperature.</summary>
    public const string HeatWarning = "heat";

    public const int WearWarnPercent = 80;
    public const int WearBadPercent = 100;
    public const double FreeWarnPercent = 10;
    public const double FreeBadPercent = 3;
    public const ulong FreeBadBytes = 2UL * GiB;

    private const ulong GiB = 1024UL * 1024 * 1024;

    // MSFT_PhysicalDisk.BusType values.
    private const int BusUsb = 7;
    private const int BusSd = 12;
    private const int BusMmc = 13;
    private const int BusVirtual = 14;
    private const int BusFileBackedVirtual = 15;

    /// <summary>Drives built into the laptop; USB sticks, card readers and virtual disks are left out.</summary>
    public static bool IsInternal(int busType) =>
        busType is not (BusUsb or BusSd or BusMmc or BusVirtual or BusFileBackedVirtual);

    public static string BusName(int busType) => busType switch
    {
        1 => "SCSI",
        3 => "ATA",
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        16 => "Storage Spaces",
        17 => "NVMe",
        18 => "SCM",
        19 => "UFS",
        _ => "Other",
    };

    public static string KindName(int mediaType) => mediaType switch
    {
        3 => "HDD",
        4 => "SSD",
        5 => "SCM",
        _ => "Drive",
    };

    public static string HealthName(int healthStatus) => healthStatus switch
    {
        0 => "Healthy",
        1 => "Warning",
        2 => "Unhealthy",
        _ => "Unknown",
    };

    public static DriveReport Build(DriveReading reading)
    {
        var counters = reading.Counters;
        var temperature = counters?.TemperatureC;
        var wear = counters?.WearPercent;

        var warnings = new List<DriveWarning>();
        switch (reading.HealthStatus)
        {
            case 2:
                warnings.Add(new(DriveVerdict.Bad, "Windows reports this drive as failing. Back up your files now.", "health"));
                break;
            case 1:
                warnings.Add(new(DriveVerdict.Warn, "Windows reports a problem with this drive. Back up your files soon.", "health"));
                break;
        }

        if (wear >= WearBadPercent)
        {
            warnings.Add(new(DriveVerdict.Bad, $"The drive has used up its rated life ({wear}%). Back up your files and plan a replacement.", "wear"));
        }
        else if (wear >= WearWarnPercent)
        {
            warnings.Add(new(DriveVerdict.Warn, $"The drive has used {wear}% of its rated life. Keep backups and plan a replacement.", "wear"));
        }

        if (temperature >= TemperatureBadC)
        {
            warnings.Add(new(DriveVerdict.Bad, $"The drive is very hot ({temperature} °C). It slows itself down at this heat; check the laptop's cooling.", HeatWarning));
        }
        else if (temperature >= TemperatureWarnC)
        {
            warnings.Add(new(DriveVerdict.Warn, $"The drive is hot ({temperature} °C; it is meant to stay under {TemperatureWarnC} °C).", HeatWarning));
        }

        var readErrors = counters?.ReadErrorsUncorrected;
        var writeErrors = counters?.WriteErrorsUncorrected;
        if (readErrors > 0 || writeErrors > 0)
        {
            warnings.Add(new(DriveVerdict.Warn, $"The drive has recorded {Count((readErrors ?? 0) + (writeErrors ?? 0), "read or write error")} it could not fix. Back up your files.", "errors"));
        }

        var volumes = reading.Volumes.OrderBy(v => v.Letter).Select(Judge).ToArray();
        foreach (var volume in volumes.Where(v => v.Verdict != DriveVerdict.Good))
        {
            warnings.Add(volume.Verdict == DriveVerdict.Bad
                ? new(DriveVerdict.Bad, $"{volume.Letter} is almost full: {Size(volume.FreeBytes)} free. Windows and apps may stop working properly.", volume.Letter)
                : new(DriveVerdict.Warn, $"{volume.Letter} is getting full: {Size(volume.FreeBytes)} free ({volume.FreePercent:0}%).", volume.Letter));
        }

        var verdict = warnings.Count == 0 ? DriveVerdict.Good : warnings.Max(x => x.Level);
        return new DriveReport(
            reading.Model.Trim(),
            reading.SizeBytes,
            BusName(reading.BusType),
            KindName(reading.MediaType),
            HealthName(reading.HealthStatus),
            string.IsNullOrWhiteSpace(reading.FirmwareVersion) ? null : reading.FirmwareVersion.Trim(),
            reading.IsSystem,
            temperature,
            TemperatureWarnC,
            wear,
            counters?.PowerOnHours,
            readErrors,
            writeErrors,
            volumes,
            warnings.OrderByDescending(x => x.Level).ToArray(),
            verdict,
            reading.Note);
    }

    public static VolumeReport Judge(VolumeReading volume)
    {
        var percent = volume.SizeBytes == 0 ? 0 : Math.Round(volume.FreeBytes * 100.0 / volume.SizeBytes, 1);
        var verdict = percent < FreeBadPercent || volume.FreeBytes < FreeBadBytes
            ? DriveVerdict.Bad
            : percent < FreeWarnPercent ? DriveVerdict.Warn : DriveVerdict.Good;
        var label = string.IsNullOrWhiteSpace(volume.Label) ? null : volume.Label.Trim();
        return new VolumeReport($"{char.ToUpperInvariant(volume.Letter)}:", label, volume.SizeBytes, volume.FreeBytes, percent, verdict);
    }

    private static string Count(ulong n, string noun) =>
        $"{n.ToString("N0", CultureInfo.InvariantCulture)} {noun}{(n == 1 ? "" : "s")}";

    private static string Size(ulong bytes) =>
        $"{(bytes / (double)GiB).ToString("0.0", CultureInfo.InvariantCulture)} GB";
}
