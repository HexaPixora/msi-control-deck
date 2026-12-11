using System.Runtime.InteropServices;
using System.Text.Json;
using ControlDeck.Core.Display;
using Microsoft.Win32;

namespace ControlDeck.App;

/// <summary>What the panel shows about the screen colour.</summary>
internal sealed record ScreenColourStatus(string Mode, bool Available, string? Message);

/// <summary>
/// Sets the built-in screen's gamma ramp for the Screen colour choice. Runs in
/// the tray app because a gamma ramp belongs to the signed-in user's desktop.
/// Only the built-in screen is changed; an external monitor keeps its own profile.
/// Windows drops the ramp when the display changes (sleep, a new monitor, a
/// driver reset), so Warm is put back after each of those. Quitting the app
/// puts the earlier colours back.
/// </summary>
internal sealed class ScreenColourService : IDisposable
{
    private readonly Lock _gate = new();
    private ScreenColourMode _mode = ScreenColourMode.Default;
    private ushort[]? _restore;
    private string? _problem;
    private CancellationTokenSource? _pending;

    public ScreenColourService()
    {
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public ScreenColourStatus Status
    {
        get
        {
            lock (_gate)
            {
                var available = BuiltInScreen.Find() is not null;
                var message = available ? _problem : "The built-in screen is off or closed.";
                return new ScreenColourStatus(ScreenColour.Name(_mode), available, message);
            }
        }
    }

    /// <summary>Applies the choice saved in the panel's settings, if it is not Default.</summary>
    public void ApplySaved()
    {
        var settings = SettingsStore.Load();
        if (settings.TryGetProperty("screenColour", out var value) && value.ValueKind == JsonValueKind.String
            && ScreenColour.TryParse(value.GetString(), out var mode) && mode != ScreenColourMode.Default)
        {
            lock (_gate)
            {
                if (Set(mode) is not null)
                {
                    // Started with the lid closed: keep the choice, so it is applied when the screen comes on.
                    _mode = mode;
                }
            }
        }
    }

    /// <summary>Sets a mode. Returns null when it took, or what went wrong.</summary>
    public string? Set(ScreenColourMode mode)
    {
        lock (_gate)
        {
            var screen = BuiltInScreen.Find();
            if (screen is null)
            {
                _problem = "The built-in screen is off or closed.";
                return _problem;
            }

            if (mode != ScreenColourMode.Default && _restore is null)
            {
                // Keep what the screen had, to put back for Default.
                _restore = ScreenColour.RestoreRamp(Gamma.Read(screen));
            }

            var ramp = mode == ScreenColourMode.Default ? _restore ?? ScreenColour.Identity() : ScreenColour.Build(mode);
            if (!Gamma.Write(screen, ramp))
            {
                _problem = "Windows did not accept the new screen colours.";
                return _problem;
            }

            if (mode == ScreenColourMode.Default)
            {
                _restore = null;
            }

            _mode = mode;
            _problem = null;
            return null;
        }
    }

    /// <summary>Puts the earlier colours back, for when the app quits.</summary>
    public void Restore()
    {
        lock (_gate)
        {
            // Null: Warm was never applied, so there is nothing to put back.
            if (_mode != ScreenColourMode.Default && _restore is not null)
            {
                Set(ScreenColourMode.Default);
            }
        }
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => ReapplySoon();

    private void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            ReapplySoon();
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
        {
            ReapplySoon();
        }
    }

    /// <summary>Waits for the display to settle, then sets Warm again. Several events in a row apply it once.</summary>
    private void ReapplySoon()
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_mode == ScreenColourMode.Default)
            {
                return;
            }

            _pending?.Cancel();
            _pending = new CancellationTokenSource();
            token = _pending.Token;
        }

        _ = Task.Delay(TimeSpan.FromSeconds(1.5), token).ContinueWith(
            _ =>
            {
                lock (_gate)
                {
                    if (_mode != ScreenColourMode.Default)
                    {
                        Set(_mode);
                    }
                }
            },
            token,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _pending?.Cancel();
    }

    /// <summary>Reads and writes a display's gamma ramp through its GDI device name, such as \\.\DISPLAY2.</summary>
    private static class Gamma
    {
        public static ushort[]? Read(string device)
        {
            var dc = CreateDC("DISPLAY", device, null, IntPtr.Zero);
            if (dc == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var ramp = new ushort[ScreenColour.Length];
                return GetDeviceGammaRamp(dc, ramp) ? ramp : null;
            }
            finally
            {
                DeleteDC(dc);
            }
        }

        public static bool Write(string device, ushort[] ramp)
        {
            var dc = CreateDC("DISPLAY", device, null, IntPtr.Zero);
            if (dc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return SetDeviceGammaRamp(dc, ramp);
            }
            finally
            {
                DeleteDC(dc);
            }
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDC(string driver, string device, string? output, IntPtr initData);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern bool GetDeviceGammaRamp(IntPtr dc, [Out] ushort[] ramp);

        [DllImport("gdi32.dll")]
        private static extern bool SetDeviceGammaRamp(IntPtr dc, [In] ushort[] ramp);
    }

    /// <summary>
    /// Finds the built-in screen among the active displays: the one Windows reports as
    /// connected inside the laptop (embedded DisplayPort, LVDS or "internal").
    /// </summary>
    private static class BuiltInScreen
    {
        private const uint OnlyActivePaths = 0x2;
        private const uint GetSourceName = 1;
        private const uint TechLvds = 6;
        private const uint TechDisplayPortEmbedded = 11;
        private const uint TechUdiEmbedded = 13;
        private const uint TechInternal = 0x80000000;

        public static string? Find()
        {
            if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0)
            {
                return null;
            }

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            if (QueryDisplayConfig(OnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
            {
                return null;
            }

            for (var i = 0; i < pathCount; i++)
            {
                var tech = paths[i].TargetOutputTechnology;
                if (tech is not (TechLvds or TechDisplayPortEmbedded or TechUdiEmbedded or TechInternal))
                {
                    continue;
                }

                var name = new SourceDeviceName
                {
                    Type = GetSourceName,
                    Size = (uint)Marshal.SizeOf<SourceDeviceName>(),
                    AdapterLow = paths[i].SourceAdapterLow,
                    AdapterHigh = paths[i].SourceAdapterHigh,
                    Id = paths[i].SourceId,
                };
                if (DisplayConfigGetDeviceInfo(ref name) == 0 && !string.IsNullOrEmpty(name.GdiDeviceName))
                {
                    return name.GdiDeviceName;
                }
            }

            return null;
        }

        // DISPLAYCONFIG_PATH_INFO, 72 bytes: source info, target info, flags.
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
            public uint TargetRefreshNumerator;
            public uint TargetRefreshDenominator;
            public uint TargetScanLineOrdering;
            public int TargetAvailable;
            public uint TargetStatus;
            public uint Flags;
        }

        // DISPLAYCONFIG_MODE_INFO, 64 bytes; only its size matters here.
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        private struct ModeInfo
        {
            public uint InfoType;
        }

        // DISPLAYCONFIG_SOURCE_DEVICE_NAME: header, then the GDI name such as \\.\DISPLAY1.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SourceDeviceName
        {
            public uint Type;
            public uint Size;
            public uint AdapterLow;
            public int AdapterHigh;
            public uint Id;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string GdiDeviceName;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out int pathCount, out int modeCount);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref int pathCount, [Out] PathInfo[] paths, ref int modeCount, [Out] ModeInfo[] modes, IntPtr topology);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName request);
    }
}
