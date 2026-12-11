using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using ControlDeck.Core.Device;
using Microsoft.Win32;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// Reads what the laptop is, read-only, from Windows' CIM classes
/// (Win32_ComputerSystem, Win32_BaseBoard, Win32_BIOS, Win32_Processor,
/// Win32_PhysicalMemory, Win32_VideoController, Win32_OperatingSystem) and the
/// registry. The firmware controller version, battery and agent version are
/// added by the caller. Nothing here changes while Windows runs, except driver
/// versions after an update, so the caller keeps the result for a while.
/// </summary>
public static class AboutReader
{
    private const string DisplayAdapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>The parts Windows reports; the caller fills in the rest with <c>with</c>.</summary>
    public static AboutReport Read()
    {
        string? manufacturer = null, model = null, sku = null, board = null, systemSerial = null, boardSerial = null;
        ulong visibleMemory = 0;
        foreach (var system in Query("SELECT Manufacturer, Model, SystemSKUNumber, TotalPhysicalMemory FROM Win32_ComputerSystem"))
        {
            manufacturer = DeviceText.Clean(system["Manufacturer"] as string);
            model = DeviceText.Clean(system["Model"] as string);
            sku = DeviceText.Clean(system["SystemSKUNumber"] as string);
            visibleMemory = system["TotalPhysicalMemory"] is { } total ? Convert.ToUInt64(total) : 0;
        }

        foreach (var product in Query("SELECT IdentifyingNumber FROM Win32_ComputerSystemProduct"))
        {
            systemSerial = DeviceText.Clean(product["IdentifyingNumber"] as string);
        }

        foreach (var baseBoard in Query("SELECT Product, SerialNumber FROM Win32_BaseBoard"))
        {
            board = DeviceText.Clean(baseBoard["Product"] as string);
            boardSerial = DeviceText.Clean(baseBoard["SerialNumber"] as string);
        }

        string? biosVersion = null, biosDate = null, biosVendor = null;
        foreach (var bios in Query("SELECT SMBIOSBIOSVersion, ReleaseDate, Manufacturer, SerialNumber FROM Win32_BIOS"))
        {
            biosVersion = DeviceText.Clean(bios["SMBIOSBIOSVersion"] as string);
            biosDate = Date(bios["ReleaseDate"] as string);
            biosVendor = DeviceText.Clean(bios["Manufacturer"] as string);
            systemSerial ??= DeviceText.Clean(bios["SerialNumber"] as string);
        }

        CpuInfo? cpu = null;
        foreach (var processor in Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
        {
            cpu ??= new CpuInfo(
                DeviceText.Clean(processor["Name"] as string) ?? "Processor",
                Convert.ToInt32(processor["NumberOfCores"] ?? 0),
                Convert.ToInt32(processor["NumberOfLogicalProcessors"] ?? 0));
        }

        var modules = new List<MemoryModule>();
        foreach (var module in Query("SELECT DeviceLocator, BankLabel, Capacity, Manufacturer, PartNumber, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory"))
        {
            modules.Add(new MemoryModule(
                DeviceText.Clean(module["DeviceLocator"] as string) ?? DeviceText.Clean(module["BankLabel"] as string),
                module["Capacity"] is { } capacity ? Convert.ToUInt64(capacity) : 0,
                DeviceText.Clean(module["Manufacturer"] as string),
                DeviceText.Clean(module["PartNumber"] as string),
                PositiveInt(module["ConfiguredClockSpeed"]),
                PositiveInt(module["Speed"])));
        }

        int? slots = null;
        foreach (var array in Query("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray"))
        {
            slots = (slots ?? 0) + (PositiveInt(array["MemoryDevices"]) ?? 0);
        }

        var gpus = new List<GpuInfo>();
        var adapterMemory = AdapterMemory();
        foreach (var video in Query("SELECT Name, DriverVersion, DriverDate, AdapterRAM, PNPDeviceID FROM Win32_VideoController"))
        {
            var name = DeviceText.Clean(video["Name"] as string);
            if (name is null)
            {
                continue;
            }

            var driver = DeviceText.Clean(video["DriverVersion"] as string);
            var isNvidia = (video["PNPDeviceID"] as string)?.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) == true;
            // AdapterRAM is 32-bit, so it tops out at 4 GB; the driver's own figure is used when there is one.
            var memory = adapterMemory.TryGetValue(name, out var bytes) ? bytes : video["AdapterRAM"] is { } ram ? Convert.ToUInt64(ram) : (ulong?)null;
            gpus.Add(new GpuInfo(name, driver, isNvidia ? DeviceText.NvidiaVersion(driver) : null, Date(video["DriverDate"] as string), memory is > 0 ? memory : null));
        }

        WindowsInfo? windows = null;
        foreach (var os in Query("SELECT Caption, BuildNumber, OSArchitecture FROM Win32_OperatingSystem"))
        {
            var build = os["BuildNumber"] as string ?? "";
            string? release = null;
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                release = DeviceText.Clean(key?.GetValue("DisplayVersion") as string);
                if (key?.GetValue("UBR") is int ubr)
                {
                    build = $"{build}.{ubr}";
                }
            }

            windows = new WindowsInfo(
                DeviceText.Clean((os["Caption"] as string)?.Replace("Microsoft ", "", StringComparison.Ordinal)) ?? "Windows",
                release,
                build,
                DeviceText.Clean(os["OSArchitecture"] as string));
        }

        return new AboutReport(
            manufacturer, model, board, sku, biosVersion, biosDate, biosVendor,
            ControllerVersion: null,
            cpu,
            modules.Count > 0 || visibleMemory > 0 ? DeviceText.Memory(modules, slots, visibleMemory) : null,
            gpus,
            windows,
            BatteryDesignWh: null,
            BatteryFullWh: null,
            AgentVersion: "",
            new SerialNumbers(systemSerial, boardSerial));
    }

    /// <summary>The driver's own memory size per adapter name, from its registry key (HardwareInformation.qwMemorySize).</summary>
    private static Dictionary<string, ulong> AdapterMemory()
    {
        var sizes = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var adapters = Registry.LocalMachine.OpenSubKey(DisplayAdapters);
            foreach (var child in adapters?.GetSubKeyNames() ?? [])
            {
                if (!child.All(char.IsAsciiDigit))
                {
                    continue;
                }

                using var key = adapters!.OpenSubKey(child);
                if (key?.GetValue("DriverDesc") is string name && key.GetValue("HardwareInformation.qwMemorySize") is long size && size > 0)
                {
                    sizes[name.Trim()] = (ulong)size;
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Not readable: AdapterRAM is used instead.
        }

        return sizes;
    }

    private static IEnumerable<ManagementObject> Query(string wql)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(wql);
            using var results = searcher.Get();
            return results.Cast<ManagementObject>().ToArray();
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A CIM date ("20240910000000.000000+000") as yyyy-MM-dd.</summary>
    private static string? Date(string? cim) =>
        cim is { Length: >= 8 } && DateTime.TryParseExact(cim[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    private static int? PositiveInt(object? value) => value is null ? null : Convert.ToInt32(value) is > 0 and var n ? n : null;
}
