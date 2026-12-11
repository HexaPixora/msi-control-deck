using System.ComponentModel;
using System.Runtime.InteropServices;
using ControlDeck.Core.Firmware;
using ControlDeck.Windows.Control;

namespace ControlDeck.Windows.Firmware;

/// <summary>
/// The "MsiDCVarData" BIOS variable, through the standard Windows firmware
/// variable functions. A write stores the whole variable back with the same
/// length and attributes it was read with.
/// </summary>
public sealed class GpuSwitchVariable : IGpuSwitchVariable
{
    private const string Name = "MsiDCVarData";
    private const string Guid = "{DD96BAAF-145E-4F56-B1CF-193256298E99}";

    private uint _attributes;
    private int _length;

    public byte[] Read()
    {
        if (!Privileges.TryEnable("SeSystemEnvironmentPrivilege"))
        {
            throw new FirmwareException("The agent needs Administrator rights to read BIOS settings.");
        }

        var buffer = new byte[4096];
        var length = GetFirmwareEnvironmentVariableEx(Name, Guid, buffer, (uint)buffer.Length, out var attributes);
        if (length == 0)
        {
            throw new FirmwareException($"The BIOS setting could not be read: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        }

        _attributes = attributes;
        _length = (int)length;
        return buffer[.._length];
    }

    public void Write(byte[] data)
    {
        if (_length == 0 || data.Length != _length)
        {
            throw new FirmwareException("The BIOS setting must be read first and written back with the same size.");
        }

        if (!SetFirmwareEnvironmentVariableEx(Name, Guid, data, (uint)data.Length, _attributes))
        {
            throw new FirmwareException($"The BIOS setting could not be written: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFirmwareEnvironmentVariableExW")]
    private static extern uint GetFirmwareEnvironmentVariableEx(string name, string guid, byte[] buffer, uint size, out uint attributes);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetFirmwareEnvironmentVariableExW")]
    private static extern bool SetFirmwareEnvironmentVariableEx(string name, string guid, byte[] buffer, uint size, uint attributes);
}
