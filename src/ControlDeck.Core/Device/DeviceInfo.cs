using System.Text.RegularExpressions;

namespace ControlDeck.Core.Device;

/// <summary>Reply to the agent's read-only <c>device-info</c> command: the drives and the laptop's details.</summary>
public sealed record DeviceInfoReport(
    IReadOnlyList<DriveReport> Drives,
    string? DrivesError,
    AboutReport? About,
    string? AboutError,
    DateTimeOffset ReadAt);

/// <summary>
/// What the laptop is, for support requests and for replacing MSI Center's
/// System Info page. Null means Windows does not report that figure. Serial
/// numbers travel only to the panel, which hides them until asked.
/// </summary>
public sealed record AboutReport(
    string? Manufacturer,
    string? Model,
    string? Board,
    string? Sku,
    string? BiosVersion,
    string? BiosDate,
    string? BiosVendor,
    string? ControllerVersion,
    CpuInfo? Cpu,
    MemoryInfo? Memory,
    IReadOnlyList<GpuInfo> Gpus,
    WindowsInfo? Windows,
    double? BatteryDesignWh,
    double? BatteryFullWh,
    string AgentVersion,
    SerialNumbers Serials);

public sealed record CpuInfo(string Name, int Cores, int Threads);

/// <summary><see cref="SpeedMts"/> is the speed the memory runs at; <see cref="RatedMts"/> what the modules are made for.</summary>
public sealed record MemoryInfo(ulong TotalBytes, int SlotsUsed, int? SlotsTotal, int? SpeedMts, int? RatedMts, IReadOnlyList<MemoryModule> Modules);

public sealed record MemoryModule(string? Slot, ulong SizeBytes, string? Maker, string? PartNumber, int? SpeedMts, int? RatedMts);

/// <summary><see cref="VendorVersion"/> is the version the maker uses, such as NVIDIA's 621.01, when it differs from Windows'.</summary>
public sealed record GpuInfo(string Name, string? DriverVersion, string? VendorVersion, string? DriverDate, ulong? MemoryBytes);

public sealed record WindowsInfo(string Edition, string? Release, string Build, string? Architecture);

public sealed record SerialNumbers(string? System, string? Board);

/// <summary>Cleans up the text Windows and the firmware report.</summary>
public static partial class DeviceText
{
    /// <summary>Placeholders firmware leaves in fields the maker did not fill in.</summary>
    private static readonly string[] Placeholders =
    [
        "default string", "to be filled by o.e.m.", "to be filled by oem", "system serial number",
        "not specified", "not applicable", "none", "n/a", "0", "123456789", "chassis serial number",
    ];

    /// <summary>Trims and collapses spaces; null for blank text and firmware placeholders.</summary>
    public static string? Clean(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var tidy = Spaces().Replace(text.Replace('\0', ' '), " ").Trim();
        return tidy.Length == 0 || Placeholders.Contains(tidy.ToLowerInvariant()) ? null : tidy;
    }

    /// <summary>
    /// NVIDIA's own driver number from the Windows one: the last five digits
    /// of the last two parts, so 32.0.16.2101 is 621.01. Null for other makers
    /// or a version in another shape.
    /// </summary>
    public static string? NvidiaVersion(string? windowsVersion)
    {
        var parts = windowsVersion?.Split('.');
        if (parts is not [_, _, var third, var fourth] || !third.All(char.IsAsciiDigit) || !fourth.All(char.IsAsciiDigit) || fourth.Length > 4 || third.Length == 0)
        {
            return null;
        }

        var digits = third + fourth.PadLeft(4, '0');
        if (digits.Length < 5)
        {
            return null;
        }

        var last = digits[^5..];
        return $"{int.Parse(last[..3], System.Globalization.CultureInfo.InvariantCulture)}.{last[3..]}";
    }

    /// <summary>Adds up the memory modules. The speed is the slowest one, since all run at the slowest.</summary>
    public static MemoryInfo Memory(IReadOnlyList<MemoryModule> modules, int? slotsTotal, ulong? totalVisibleBytes = null)
    {
        var total = modules.Aggregate(0UL, (sum, m) => sum + m.SizeBytes);
        var speeds = modules.Select(m => m.SpeedMts).OfType<int>().Where(s => s > 0).ToArray();
        var rated = modules.Select(m => m.RatedMts).OfType<int>().Where(s => s > 0).ToArray();
        return new MemoryInfo(
            total > 0 ? total : totalVisibleBytes ?? 0,
            modules.Count,
            slotsTotal is > 0 ? Math.Max(slotsTotal.Value, modules.Count) : null,
            speeds.Length > 0 ? speeds.Min() : null,
            rated.Length > 0 ? rated.Min() : null,
            modules);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
