using System.Globalization;

namespace ControlDeck.Core.Performance;

/// <summary>
/// The bits of nvidia-smi's <c>clocks_event_reasons.active</c>: why the GPU is
/// running below its top clock right now. Several can be set at once.
/// </summary>
[Flags]
public enum GpuClockReasons : ulong
{
    None = 0,
    Idle = 0x1,
    ApplicationClocks = 0x2,
    SoftwarePowerCap = 0x4,
    HardwareSlowdown = 0x8,
    SyncBoost = 0x10,
    SoftwareThermal = 0x20,
    HardwareThermal = 0x40,
    HardwarePowerBrake = 0x80,
    DisplayClocks = 0x100,
}

public static class GpuClockReasonsExtensions
{
    /// <summary>Held back by its power limit (software cap or the hardware power brake).</summary>
    public const GpuClockReasons PowerMask = GpuClockReasons.SoftwarePowerCap | GpuClockReasons.HardwarePowerBrake;

    /// <summary>Held back by heat. Hardware slowdown is set by overheating (or a power brake, which has its own bit).</summary>
    public const GpuClockReasons ThermalMask =
        GpuClockReasons.SoftwareThermal | GpuClockReasons.HardwareThermal | GpuClockReasons.HardwareSlowdown;

    public static bool IsPowerCapped(this GpuClockReasons reasons) => (reasons & PowerMask) != 0;

    public static bool IsThermalCapped(this GpuClockReasons reasons) => (reasons & ThermalMask) != 0;

    /// <summary>Plain names for the set bits, in bit order.</summary>
    public static IReadOnlyList<string> Describe(this GpuClockReasons reasons)
    {
        var names = new List<string>();
        foreach (var (bit, name) in Names)
        {
            if ((reasons & bit) != 0)
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static readonly (GpuClockReasons Bit, string Name)[] Names =
    [
        (GpuClockReasons.Idle, "idle"),
        (GpuClockReasons.ApplicationClocks, "application clock setting"),
        (GpuClockReasons.SoftwarePowerCap, "power cap"),
        (GpuClockReasons.HardwareSlowdown, "hardware slowdown"),
        (GpuClockReasons.SyncBoost, "sync boost"),
        (GpuClockReasons.SoftwareThermal, "thermal limit"),
        (GpuClockReasons.HardwareThermal, "hardware thermal slowdown"),
        (GpuClockReasons.HardwarePowerBrake, "hardware power brake"),
        (GpuClockReasons.DisplayClocks, "display clock setting"),
    ];
}

/// <summary>One line of nvidia-smi output for <see cref="QueryFields"/>.</summary>
public sealed record GpuReading(
    double? TemperatureC,
    double? PowerW,
    int? ClockMhz,
    int? UtilizationPercent,
    GpuClockReasons? Reasons)
{
    /// <summary>Pass to <c>--query-gpu=</c> together with <c>--format=csv,noheader,nounits</c>.</summary>
    public const string QueryFields = "temperature.gpu,power.draw,clocks.gr,utilization.gpu,clocks_event_reasons.active";

    /// <summary>
    /// Reads a line such as <c>80.17, 12.52, 1605, 29, 0x0000000000000024</c>.
    /// Fields the driver does not report (<c>[N/A]</c>) come back as null.
    /// Returns null when the line is not in that shape at all.
    /// </summary>
    public static GpuReading? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var parts = line.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 5)
        {
            return null;
        }

        var temperature = Number(parts[0]);
        var power = Number(parts[1]);
        var clock = Number(parts[2]);
        var utilization = Number(parts[3]);
        var reasons = ParseReasons(parts[4]);
        if (temperature is null && power is null && clock is null && utilization is null && reasons is null)
        {
            return null;
        }

        return new GpuReading(
            temperature,
            power,
            clock is { } c ? (int)Math.Round(c) : null,
            utilization is { } u ? (int)Math.Round(u) : null,
            reasons);
    }

    /// <summary>Reads <c>0x0000000000000024</c> (or <c>24</c>) as a bit set.</summary>
    public static GpuClockReasons? ParseReasons(string? text)
    {
        var value = text?.Trim() ?? "";
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..];
        }

        return value.Length is > 0 and <= 16 &&
               ulong.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits)
            ? (GpuClockReasons)bits
            : null;
    }

    private static double? Number(string text)
    {
        // With "nounits" the values are bare; strip a unit anyway in case a driver adds one.
        var value = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number
            : null;
    }
}
