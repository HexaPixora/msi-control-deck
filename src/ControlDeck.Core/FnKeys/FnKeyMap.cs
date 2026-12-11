using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.FnKeys;

/// <summary>The MSI-specific keys the firmware reports through the <c>MSI_Event</c> WMI event.</summary>
public enum FnKey
{
    Unknown,

    /// <summary>Fn itself, sent now and then; MSI only shows an "Fn" hint for it.</summary>
    FnPressed,
    MicMute,
    Camera,
    ModeKey,
    KeyboardBacklight,
    FnLock,
    TouchpadOn,
    TouchpadOff,
}

/// <summary>One decoded event. <see cref="On"/> is set only when the event itself carries a state (the camera).</summary>
public sealed record FnKeyEvent(FnKey Key, int Code, bool? On);

/// <summary>
/// Event codes from the low byte of <c>MSI_Event.MSIEvt</c>. Recorded on the
/// Cyborg 15 A13VE on 2026-12-11 (every event arrives as 0x0022xxxx) and
/// matched with MSI's own handlers (OmApSvcBroker <c>WMIEventMath</c>,
/// MSI Center Base Module <c>PluginClass.WMIEventMath</c>).
/// </summary>
public static class FnKeyMap
{
    public const int FnPressedCode = 11;          // scan E0 40, MSI "FnKeyPress"
    public const int MicMuteCode = 25;            // Fn+F5, scan E0 71
    public const int ModeKeyCode = 29;            // Fn+F7, scan E0 11, MSI "ShiftingSpeed"
    public const int TouchpadOnCode = 67;         // MSI "Touchpad_OSD_On" (not sent on this unit; F4 is Windows' own shortcut)
    public const int TouchpadOffCode = 68;        // MSI "Touchpad_OSD_Off"
    public const int CameraCode = 87;             // Fn+F6, scan E0 6E; the firmware switches the camera itself
    public const int FnLockCode = 92;             // Fn+Esc, scan E0 75; the firmware switches Fn lock itself
    public const int KeyboardBacklightCode = 102; // Fn+F8, scan E0 0E; the firmware changes the light itself

    /// <summary>Camera events carry the new state in bit 1 of the second byte: 0x0B57 on, 0x0957 off.</summary>
    public const int CameraOnBit = 0x02;

    public static FnKeyEvent Decode(uint msiEvt)
    {
        var code = (int)(msiEvt & 0xFF);
        var detail = (int)((msiEvt >> 8) & 0xFF);
        return code switch
        {
            FnPressedCode => new(FnKey.FnPressed, code, null),
            MicMuteCode => new(FnKey.MicMute, code, null),
            ModeKeyCode => new(FnKey.ModeKey, code, null),
            TouchpadOnCode => new(FnKey.TouchpadOn, code, true),
            TouchpadOffCode => new(FnKey.TouchpadOff, code, false),
            CameraCode => new(FnKey.Camera, code, (detail & CameraOnBit) != 0),
            FnLockCode => new(FnKey.FnLock, code, null),
            KeyboardBacklightCode => new(FnKey.KeyboardBacklight, code, null),
            _ => new(FnKey.Unknown, code, null),
        };
    }

    /// <summary>
    /// The mode key steps through Control Deck's three modes in MSI's order:
    /// Extreme, Balanced, Super Battery, then back to Extreme. An unknown mode goes to Balanced.
    /// </summary>
    public static PerformanceMode NextMode(PerformanceMode current) => current switch
    {
        PerformanceMode.Highest => PerformanceMode.Middle,
        PerformanceMode.Middle => PerformanceMode.LowPower,
        PerformanceMode.LowPower => PerformanceMode.Highest,
        _ => PerformanceMode.Middle,
    };

    /// <summary>The names the panel uses for the three modes.</summary>
    public static string ModeName(PerformanceMode mode) => mode switch
    {
        PerformanceMode.Highest => "Extreme",
        PerformanceMode.Middle => "Balanced",
        PerformanceMode.LowPower => "Super Battery",
        _ => "Unknown",
    };
}
