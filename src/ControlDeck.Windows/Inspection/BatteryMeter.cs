using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ControlDeck.Core.Power;
using Microsoft.Win32.SafeHandles;

namespace ControlDeck.Windows.Inspection;

/// <summary>
/// Reads every battery Windows lists, through the battery class driver
/// (IOCTL_BATTERY_QUERY_INFORMATION and IOCTL_BATTERY_QUERY_STATUS). Read-only:
/// the devices are opened for reading and only query requests are sent; the
/// embedded controller and MSI_ACPI are not involved. Readings are kept for a
/// few seconds so the status poll stays cheap, and the rate is averaged over
/// about half a minute so the watts and time left do not jump with every load change.
/// </summary>
public sealed class BatteryMeter
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RateAveragedOver = TimeSpan.FromSeconds(30);
    private static readonly Guid BatteryInterface = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

    private const uint DigcfPresent = 0x02;
    private const uint DigcfDeviceInterface = 0x10;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWrite = 0x3;
    private const uint OpenExisting = 3;
    private const uint IoctlBatteryQueryTag = 0x00294040;
    private const uint IoctlBatteryQueryInformation = 0x00294044;
    private const uint IoctlBatteryQueryStatus = 0x0029404C;
    private const int BatteryInformationLevel = 0;
    private const int BatteryEstimatedTimeLevel = 3;
    private const int MaxBatteries = 8;

    private readonly Lock _gate = new();
    private (IReadOnlyList<BatteryReading> Readings, string? Error) _last = ([], null);
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;
    private readonly RateSmoother[] _rates = Enumerable.Range(0, MaxBatteries).Select(_ => new RateSmoother(RateAveragedOver)).ToArray();

    /// <summary>Returns the readings, at most a few seconds old, and an error when none could be read.</summary>
    public (IReadOnlyList<BatteryReading> Readings, string? Error) Sample()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _readAt >= CacheFor)
            {
                var (readings, error) = ReadAll();
                _last = (readings.Select((r, i) => r with { Rate = Smooth(i, r.Rate, now) }).ToArray(), error);
                _readAt = now;
            }

            return _last;
        }
    }

    private int Smooth(int index, int rate, DateTimeOffset at) =>
        _rates[index].Add(rate == BatteryHealth.UnknownRate ? null : rate, at) ?? BatteryHealth.UnknownRate;

    private static (IReadOnlyList<BatteryReading>, string?) ReadAll()
    {
        var readings = new List<BatteryReading>();
        string? error = null;
        var guid = BatteryInterface;
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == new IntPtr(-1))
        {
            return ([], $"the battery list could not be read ({new Win32Exception().Message})");
        }

        try
        {
            for (uint index = 0; index < MaxBatteries; index++)
            {
                var data = new DeviceInterfaceData { Size = Marshal.SizeOf<DeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                {
                    break;
                }

                if (DevicePath(set, ref data) is not { } path)
                {
                    continue;
                }

                try
                {
                    if (ReadOne(path) is { } reading)
                    {
                        readings.Add(reading);
                    }
                }
                catch (Win32Exception ex)
                {
                    error = $"the battery could not be read ({ex.Message})";
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return (readings, readings.Count == 0 ? error : null);
    }

    private static string? DevicePath(IntPtr set, ref DeviceInterfaceData data)
    {
        SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out var size, IntPtr.Zero);
        if (size <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize is 8 on 64-bit, then the path.
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            return SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, size, out _, IntPtr.Zero)
                ? Marshal.PtrToStringUni(buffer + 4)
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static BatteryReading? ReadOne(string path)
    {
        using var handle = CreateFile(path, GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new Win32Exception();
        }

        uint wait = 0;
        if (!DeviceIoControl(handle, IoctlBatteryQueryTag, ref wait, sizeof(uint), out uint tag, sizeof(uint), out _, IntPtr.Zero) || tag == 0)
        {
            // No battery in this slot.
            return null;
        }

        var query = new QueryInformation { Tag = tag, Level = BatteryInformationLevel };
        if (!DeviceIoControl(handle, IoctlBatteryQueryInformation, ref query, Marshal.SizeOf<QueryInformation>(), out BatteryInformation info, Marshal.SizeOf<BatteryInformation>(), out _, IntPtr.Zero))
        {
            throw new Win32Exception();
        }

        var waitStatus = new WaitStatus { Tag = tag };
        if (!DeviceIoControl(handle, IoctlBatteryQueryStatus, ref waitStatus, Marshal.SizeOf<WaitStatus>(), out Status status, Marshal.SizeOf<Status>(), out _, IntPtr.Zero))
        {
            throw new Win32Exception();
        }

        // Estimated time is optional; many batteries only report it on battery power.
        query.Level = BatteryEstimatedTimeLevel;
        var seconds = DeviceIoControl(handle, IoctlBatteryQueryInformation, ref query, Marshal.SizeOf<QueryInformation>(), out uint estimate, sizeof(uint), out _, IntPtr.Zero)
            ? estimate
            : BatteryHealth.UnknownTime;

        var chemistry = Encoding.ASCII.GetString([info.Chemistry0, info.Chemistry1, info.Chemistry2, info.Chemistry3]);
        return new BatteryReading(
            info.Capabilities,
            chemistry,
            info.DesignedCapacity,
            info.FullChargedCapacity,
            info.CycleCount,
            status.PowerState,
            status.Capacity,
            status.Voltage,
            status.Rate,
            seconds);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClass;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInformation
    {
        public uint Tag;
        public int Level;
        public uint AtRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BatteryInformation
    {
        public uint Capabilities;
        public byte Technology;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public byte Chemistry0;
        public byte Chemistry1;
        public byte Chemistry2;
        public byte Chemistry3;
        public uint DesignedCapacity;
        public uint FullChargedCapacity;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
        public uint CriticalBias;
        public uint CycleCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaitStatus
    {
        public uint Tag;
        public uint Timeout;
        public uint PowerState;
        public uint LowCapacity;
        public uint HighCapacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Status
    {
        public uint PowerState;
        public uint Capacity;
        public uint Voltage;
        public int Rate;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr deviceInfo, ref Guid classGuid, uint index, ref DeviceInterfaceData data);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref DeviceInterfaceData data, IntPtr detail, int detailSize, out int requiredSize, IntPtr deviceInfo);

    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref uint input, int inputSize, out uint output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref QueryInformation input, int inputSize, out BatteryInformation output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref QueryInformation input, int inputSize, out uint output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref WaitStatus input, int inputSize, out Status output, int outputSize, out int returned, IntPtr overlapped);
}
