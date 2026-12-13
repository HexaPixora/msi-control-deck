using System.Globalization;
using ControlDeck.Core.Device;

namespace ControlDeck.Core.Panel;

/// <summary>One screen in use, as the details page shows it.</summary>
public sealed record ScreenDetails(string Name, int Width, int Height, double RefreshHz);

/// <summary>The keyboard registers as the Fn keys page shows them. Read only.</summary>
public sealed record KeyRegisters(bool Available, string? Error, bool? FnLock, bool? MsiFlag, bool? MicLight, bool? SpeakerLight)
{
    public static string OnOff(bool? value) => value switch { null => "unknown", true => "on", false => "off" };
}

/// <summary>The laptop's details in words, the same as in ui/src/lib/device.ts.</summary>
public static class LaptopDetails
{
    /// <summary>Drive sizes the way makers print them: 512 GB, 1 TB (powers of ten).</summary>
    public static string DriveSize(ulong bytes)
    {
        var tb = bytes / 1e12;
        return tb < 1 ? $"{Math.Round(bytes / 1e9):0} GB"
            : tb >= 10 || tb % 1 < 0.05 ? tb.ToString("0", CultureInfo.InvariantCulture) + " TB"
            : tb.ToString("0.0", CultureInfo.InvariantCulture) + " TB";
    }

    /// <summary>"1.3 years", "40 days", "9 h".</summary>
    public static string Hours(ulong hours) =>
        hours >= 24 * 365 ? (hours / (24d * 365)).ToString("0.0", CultureInfo.InvariantCulture) + " years"
        : hours >= 48 ? $"{Math.Round(hours / 24d, MidpointRounding.AwayFromZero):0} days"
        : $"{hours} h";

    public static string Screen(ScreenDetails d)
    {
        var size = d.Width > 0 && d.Height > 0 ? $"{d.Width} × {d.Height}" : "Size unknown";
        return d.RefreshHz > 0 ? $"{size} at {Math.Round(d.RefreshHz, MidpointRounding.AwayFromZero):0} Hz" : size;
    }

    public static string Memory(MemoryInfo m)
    {
        var slots = m.SlotsTotal is { } total ? $"{m.SlotsUsed} of {total} slots" : $"{m.SlotsUsed} {(m.SlotsUsed == 1 ? "module" : "modules")}";
        var speed = m.SpeedMts is { } mts ? $", {mts} MT/s{(m.RatedMts > mts ? $" (rated {m.RatedMts})" : "")}" : "";
        return $"{PanelText.Bytes(m.TotalBytes)}, {slots}{speed}";
    }

    public static string Driver(GpuInfo g) => g.VendorVersion is { } own ? $"{own} ({g.DriverVersion})" : g.DriverVersion ?? "unknown";

    public static string Join(string separator, params string?[] parts) => string.Join(separator, parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>Plain text for a support request. Serial numbers only when the user chose to show them.</summary>
    public static string Text(DeviceInfoReport? device, IReadOnlyList<ScreenDetails> screens, string appVersion, bool withSerials)
    {
        var lines = new List<string>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                lines.Add($"{label}: {value}");
            }
        }

        var a = device?.About;
        if (a is not null)
        {
            Add("Laptop", Join(" ", a.Manufacturer, a.Model));
            Add("Board", Join(", ", a.Board, a.Sku is { } sku ? $"SKU {sku}" : null));
            Add("BIOS", Join(", ", a.BiosVersion, a.BiosDate));
            Add("EC firmware", a.ControllerVersion);
            Add("CPU", a.Cpu is { } cpu ? $"{cpu.Name} ({cpu.Cores} cores, {cpu.Threads} threads)" : null);
            Add("Memory", a.Memory is { } memory ? Memory(memory) : null);
            foreach (var m in a.Memory?.Modules ?? [])
            {
                Add($"  {m.Slot ?? "Module"}", Join(", ", PanelText.Bytes(m.SizeBytes), m.Maker, m.PartNumber));
            }

            foreach (var g in a.Gpus)
            {
                Add("Graphics", $"{g.Name}, driver {Driver(g)}{(g.DriverDate is { } date ? $" from {date}" : "")}");
            }
        }

        foreach (var d in screens)
        {
            Add("Display", $"{d.Name}, {Screen(d)}");
        }

        Add("Windows", a?.Windows is { } w ? $"{Join(" ", w.Edition, w.Release)}, build {w.Build}" : null);
        Add("Battery", a?.BatteryDesignWh is { } design ? $"{PanelText.Number(design, 1)} Wh design{(a.BatteryFullWh is { } full ? $", holds {PanelText.Number(full, 1)} Wh" : "")}" : null);
        foreach (var d in device?.Drives ?? [])
        {
            var figures = Join(", ", d.Health, d.TemperatureC is { } c ? $"{c} °C" : null, d.WearPercent is { } wear ? $"{wear}% worn" : null, d.PowerOnHours is { } h ? $"{PanelText.Number(h, 0)} h on" : null);
            Add("Drive", $"{d.Model}, {DriveSize(d.SizeBytes)} {d.Bus} {d.Kind}: {figures}");
            lines.AddRange(d.Volumes.Select(v => $"  {v.Letter} {PanelText.Bytes(v.FreeBytes)} free of {PanelText.Bytes(v.SizeBytes)}"));
        }

        Add("Control Deck", $"app {appVersion}, service {a?.AgentVersion ?? "offline"}");
        if (withSerials)
        {
            Add("Serial number", a?.Serials.System);
            Add("Board serial", a?.Serials.Board);
        }

        return string.Join("\n", lines);
    }
}
