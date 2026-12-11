using System.ComponentModel;
using System.Runtime.InteropServices;
using ControlDeck.Windows.Control;

namespace ControlDeck.Windows.Firmware;

/// <summary>
/// What the BIOS reports about the GPU switch. Raw values are included so the
/// layout can be checked on the machine before any write is ever built.
/// </summary>
public sealed record GpuSwitchInfo(
    bool Available,
    string? Error,
    int VariableLength,
    uint Attributes,
    string? FirstBytesHex,
    bool SwitchSupported,
    bool IntegratedSupported,
    bool DiscreteSupported,
    int CurrentMode,
    int RequestedMode);

/// <summary>
/// Reads (never writes) the BIOS variable MSI's software uses for the GPU
/// switch: "MsiDCVarData", byte 5. Bit meanings are taken from MSI's own
/// service (OmApSvcBroker): 0x10 switch supported, 0x20 integrated-only
/// supported, 0x40 clear = discrete-only supported, bits 2-3 current mode,
/// bits 0-1 mode requested for the next restart.
/// </summary>
public static class GpuSwitchReader
{
    private const string VariableName = "MsiDCVarData";
    private const string VariableGuid = "{DD96BAAF-145E-4F56-B1CF-193256298E99}";

    public static GpuSwitchInfo Read()
    {
        if (!Privileges.TryEnable("SeSystemEnvironmentPrivilege"))
        {
            return Unavailable("The agent needs Administrator rights to read BIOS settings.");
        }

        var buffer = new byte[4096];
        var length = GetFirmwareEnvironmentVariableEx(VariableName, VariableGuid, buffer, (uint)buffer.Length, out var attributes);
        if (length == 0)
        {
            return Unavailable($"The BIOS variable could not be read: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        }

        if (length < 8)
        {
            return Unavailable($"The BIOS variable is only {length} bytes long.");
        }

        var b = buffer[5];
        return new GpuSwitchInfo(
            Available: true,
            Error: null,
            VariableLength: (int)length,
            Attributes: attributes,
            FirstBytesHex: Convert.ToHexString(buffer, 0, (int)Math.Min(length, 16)),
            SwitchSupported: (b & 0x10) != 0,
            IntegratedSupported: (b & 0x20) != 0,
            DiscreteSupported: (b & 0x40) == 0,
            CurrentMode: (b & 0x0C) >> 2,
            RequestedMode: b & 0x03);
    }

    private static GpuSwitchInfo Unavailable(string error) =>
        new(false, error, 0, 0, null, false, false, false, -1, -1);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFirmwareEnvironmentVariableExW")]
    private static extern uint GetFirmwareEnvironmentVariableEx(string name, string guid, byte[] buffer, uint size, out uint attributes);
}
