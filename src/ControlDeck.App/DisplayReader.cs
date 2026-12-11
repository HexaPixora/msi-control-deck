using System.Runtime.InteropServices;

namespace ControlDeck.App;

/// <summary>One screen in use: its desktop resolution and refresh rate.</summary>
internal sealed record DisplayInfo(string Name, bool BuiltIn, int Width, int Height, double RefreshHz);

/// <summary>
/// Reads the screens in use through the Windows display configuration API
/// (QueryDisplayConfig, read-only). It runs in the tray app because the agent
/// is a service in session 0 and cannot see the user's screens.
/// </summary>
internal static class DisplayReader
{
    private const uint OnlyActivePaths = 0x2;
    private const uint ModeSource = 1;
    private const uint DeviceInfoTargetName = 2;
    private const uint InvalidIndex = 0xFFFFFFFF;

    // DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY values for screens built into the laptop.
    private const uint OutputInternal = 0x80000000;
    private const uint OutputDisplayPortEmbedded = 11;
    private const uint OutputUdiEmbedded = 13;

    public static IReadOnlyList<DisplayInfo> Read()
    {
        try
        {
            if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0)
            {
                return [];
            }

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            if (QueryDisplayConfig(OnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
            {
                return [];
            }

            var screens = new List<DisplayInfo>();
            foreach (var path in paths.Take((int)pathCount))
            {
                var builtIn = path.TargetOutputTechnology is OutputInternal or OutputDisplayPortEmbedded or OutputUdiEmbedded;
                var (width, height) = path.SourceModeIndex < modeCount && modes[path.SourceModeIndex].InfoType == ModeSource
                    ? ((int)modes[path.SourceModeIndex].Width, (int)modes[path.SourceModeIndex].Height)
                    : (0, 0);
                var hz = path.RefreshDenominator == 0 ? 0 : Math.Round((double)path.RefreshNumerator / path.RefreshDenominator, 2);
                screens.Add(new DisplayInfo(Name(path) ?? (builtIn ? "Built-in display" : "External display"), builtIn, width, height, hz));
            }

            return screens.OrderByDescending(s => s.BuiltIn).ToArray();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            return [];
        }
    }

    private static string? Name(PathInfo path)
    {
        var request = new TargetDeviceName
        {
            Type = DeviceInfoTargetName,
            Size = (uint)Marshal.SizeOf<TargetDeviceName>(),
            AdapterLow = path.TargetAdapterLow,
            AdapterHigh = path.TargetAdapterHigh,
            Id = path.TargetId,
        };
        return DisplayConfigGetDeviceInfo(ref request) == 0 && !string.IsNullOrWhiteSpace(request.FriendlyName)
            ? request.FriendlyName.Trim()
            : null;
    }

    /// <summary>DISPLAYCONFIG_PATH_INFO, flattened (72 bytes).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public uint SourceAdapterLow;
        public int SourceAdapterHigh;
        public uint SourceId;
        public uint SourceModeIndex;
        public uint SourceStatus;
        public uint TargetAdapterLow;
        public int TargetAdapterHigh;
        public uint TargetId;
        public uint TargetModeIndex;
        public uint TargetOutputTechnology;
        public uint TargetRotation;
        public uint TargetScaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint TargetScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatus;
        public uint Flags;
    }

    /// <summary>DISPLAYCONFIG_MODE_INFO (64 bytes); only the source-mode view of the union is read.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct ModeInfo
    {
        [FieldOffset(0)] public uint InfoType;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public uint AdapterLow;
        [FieldOffset(12)] public int AdapterHigh;
        [FieldOffset(16)] public uint Width;
        [FieldOffset(20)] public uint Height;
    }

    /// <summary>DISPLAYCONFIG_TARGET_DEVICE_NAME (420 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public uint Type;
        public uint Size;
        public uint AdapterLow;
        public int AdapterHigh;
        public uint Id;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);
}
