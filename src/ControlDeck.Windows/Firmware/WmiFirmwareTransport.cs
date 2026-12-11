using System.Management;
using System.Runtime.Versioning;
using ControlDeck.Core.Firmware;

namespace ControlDeck.Windows.Firmware;

/// <summary>
/// Talks to the firmware through Windows' own ACPI-WMI mapper (class MSI_ACPI
/// in root\WMI). No kernel driver is loaded. Requires Administrator rights.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WmiFirmwareTransport : IFirmwareTransport, IDisposable
{
    private const string Scope = @"root\WMI";
    private readonly ManagementObject _acpi;

    public WmiFirmwareTransport()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, "SELECT * FROM MSI_ACPI");
            _acpi = searcher.Get().Cast<ManagementObject>().FirstOrDefault()
                ?? throw new FirmwareException("MSI_ACPI instance not found. This is not a supported MSI laptop.");
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            throw new FirmwareException("Access denied to MSI_ACPI. Run as Administrator.");
        }
    }

    public byte[] Invoke(string method, byte[] package)
    {
        using var input = _acpi.GetMethodParameters(method);

        // Get_WMI and Get_EC declare the package as output only.
        var takesInput = input is not null &&
            input.Properties.Cast<PropertyData>().Any(p => p.Name == "Data");

        if (takesInput)
        {
            using var packageClass = new ManagementClass(Scope, "Package_32", null);
            using var data = packageClass.CreateInstance();
            data["Bytes"] = package;
            input!["Data"] = data;
        }

        using var result = _acpi.InvokeMethod(method, takesInput ? input : null, null);
        if (result?["Data"] is not ManagementBaseObject reply || reply["Bytes"] is not byte[] bytes)
        {
            throw new FirmwareException($"{method} returned no data package.");
        }

        return bytes;
    }

    public void Dispose() => _acpi.Dispose();
}
