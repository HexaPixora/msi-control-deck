using ControlDeck.Core.Device;

namespace ControlDeck.Core.Tests;

public class DriveHealthTests
{
    private const ulong GiB = 1024UL * 1024 * 1024;

    /// <summary>A drive with Windows' counters. All figures are made up.</summary>
    private static DriveReading Drive(
        int health = 0,
        int? temperature = 45,
        int? wear = 7,
        ulong? readErrors = 0,
        ulong? writeErrors = 0,
        params VolumeReading[] volumes) =>
        new("Sample NVMe 1TB", 1_000_000_000_000, 17, 4, health, "1.0", true,
            new ReliabilityCounters(temperature, null, wear, 2_500, readErrors, writeErrors), volumes);

    private static VolumeReading Volume(char letter, double sizeGb, double freeGb) =>
        new(letter, null, (ulong)(sizeGb * GiB), (ulong)(freeGb * GiB));

    [Fact]
    public void A_healthy_drive_has_no_warnings()
    {
        var report = DriveHealth.Build(Drive(volumes: Volume('c', 500, 200)));

        Assert.Equal(DriveVerdict.Good, report.Verdict);
        Assert.Empty(report.Warnings);
        Assert.Equal("NVMe", report.Bus);
        Assert.Equal("SSD", report.Kind);
        Assert.Equal("Healthy", report.Health);
        Assert.Equal(45, report.TemperatureC);
        Assert.Equal(7, report.WearPercent);
        Assert.Equal(2_500UL, report.PowerOnHours);
        Assert.Equal("C:", Assert.Single(report.Volumes).Letter);
    }

    [Fact]
    public void Without_counters_the_figures_are_missing_and_nothing_is_guessed()
    {
        var report = DriveHealth.Build(Drive() with { Counters = null });

        Assert.Null(report.TemperatureC);
        Assert.Null(report.WearPercent);
        Assert.Null(report.PowerOnHours);
        Assert.Null(report.ReadErrors);
        Assert.Equal(DriveVerdict.Good, report.Verdict);
    }

    [Theory]
    [InlineData(79, DriveVerdict.Good)]
    [InlineData(80, DriveVerdict.Warn)]
    [InlineData(99, DriveVerdict.Warn)]
    [InlineData(100, DriveVerdict.Bad)]
    [InlineData(140, DriveVerdict.Bad)]
    public void Wear_warns_at_80_percent_and_is_bad_at_100(int wear, DriveVerdict expected)
    {
        Assert.Equal(expected, DriveHealth.Build(Drive(wear: wear)).Verdict);
    }

    [Theory]
    [InlineData(69, DriveVerdict.Good)]
    [InlineData(70, DriveVerdict.Warn)]
    [InlineData(80, DriveVerdict.Bad)]
    public void Temperature_warns_at_70_and_is_bad_at_80(int temperature, DriveVerdict expected)
    {
        Assert.Equal(expected, DriveHealth.Build(Drive(temperature: temperature)).Verdict);
    }

    [Fact]
    public void Uncorrected_errors_warn()
    {
        var report = DriveHealth.Build(Drive(readErrors: 1, writeErrors: 2));

        Assert.Equal(DriveVerdict.Warn, report.Verdict);
        Assert.Contains("3 read or write errors", report.Warnings[0].Text);
    }

    [Theory]
    [InlineData(2, DriveVerdict.Bad, "failing")]
    [InlineData(1, DriveVerdict.Warn, "a problem")]
    public void Windows_health_status_is_reported(int health, DriveVerdict expected, string text)
    {
        var report = DriveHealth.Build(Drive(health: health));

        Assert.Equal(expected, report.Verdict);
        Assert.Contains(text, report.Warnings[0].Text);
    }

    [Theory]
    [InlineData(500, 60, DriveVerdict.Good)]
    [InlineData(500, 45, DriveVerdict.Warn)]
    [InlineData(500, 10, DriveVerdict.Bad)]
    [InlineData(40, 1.5, DriveVerdict.Bad)]
    public void Free_space_warns_under_10_percent_and_is_bad_under_3_percent_or_2_GB(double sizeGb, double freeGb, DriveVerdict expected)
    {
        Assert.Equal(expected, DriveHealth.Judge(Volume('d', sizeGb, freeGb)).Verdict);
    }

    [Fact]
    public void A_full_volume_makes_the_drive_warn_and_names_the_letter()
    {
        var report = DriveHealth.Build(Drive(volumes: [Volume('d', 300, 200), Volume('c', 200, 15)]));

        Assert.Equal(DriveVerdict.Warn, report.Verdict);
        Assert.Equal(["C:", "D:"], report.Volumes.Select(v => v.Letter));
        Assert.Equal("C: is getting full: 15.0 GB free (8%).", Assert.Single(report.Warnings).Text);
    }

    [Fact]
    public void Bad_findings_come_before_warnings()
    {
        var report = DriveHealth.Build(Drive(health: 1, wear: 100));

        Assert.Equal([DriveVerdict.Bad, DriveVerdict.Warn], report.Warnings.Select(w => w.Level));
    }

    [Theory]
    [InlineData(17, true)]
    [InlineData(11, true)]
    [InlineData(7, false)]
    [InlineData(12, false)]
    [InlineData(15, false)]
    public void Usb_card_and_virtual_drives_are_not_internal(int bus, bool expected)
    {
        Assert.Equal(expected, DriveHealth.IsInternal(bus));
    }
}

public class DeviceTextTests
{
    [Theory]
    [InlineData("32.0.15.6094", "560.94")]
    [InlineData("31.0.15.3623", "536.23")]
    [InlineData("30.0.14.9649", "496.49")]
    [InlineData("1.2.3", null)]
    [InlineData("32.0.x.1", null)]
    [InlineData(null, null)]
    public void Nvidia_version_comes_from_the_last_five_digits(string? windows, string? expected)
    {
        Assert.Equal(expected, DeviceText.NvidiaVersion(windows));
    }

    [Theory]
    [InlineData("  Sample   Laptop  15 ", "Sample Laptop 15")]
    [InlineData("Default string", null)]
    [InlineData("To be filled by O.E.M.", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Clean_trims_and_drops_firmware_placeholders(string? text, string? expected)
    {
        Assert.Equal(expected, DeviceText.Clean(text));
    }

    [Fact]
    public void Memory_adds_modules_and_runs_at_the_slowest_speed()
    {
        const ulong eight = 8UL * 1024 * 1024 * 1024;
        var memory = DeviceText.Memory(
            [
                new MemoryModule("DIMM A", eight, "Maker A", "PART-A", 4800, 5600),
                new MemoryModule("DIMM B", eight, "Maker B", "PART-B", 5200, 5600),
            ],
            slotsTotal: 2);

        Assert.Equal(2 * eight, memory.TotalBytes);
        Assert.Equal(2, memory.SlotsUsed);
        Assert.Equal(2, memory.SlotsTotal);
        Assert.Equal(4800, memory.SpeedMts);
        Assert.Equal(5600, memory.RatedMts);
    }

    [Fact]
    public void Memory_without_modules_falls_back_to_what_windows_sees()
    {
        var memory = DeviceText.Memory([], slotsTotal: 0, totalVisibleBytes: 1234);

        Assert.Equal(1234UL, memory.TotalBytes);
        Assert.Null(memory.SlotsTotal);
        Assert.Null(memory.SpeedMts);
    }
}
