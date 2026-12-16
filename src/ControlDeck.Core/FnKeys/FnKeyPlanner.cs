using System.Text.Json;

namespace ControlDeck.Core.FnKeys;

/// <summary>What Control Deck does for a key.</summary>
public enum FnAction
{
    None,

    /// <summary>Mute or unmute the default Windows microphone, then show it.</summary>
    ToggleMic,

    /// <summary>Switch to the next mode through the agent, then show it.</summary>
    NextMode,

    /// <summary>The firmware already did the work: only show what happened.</summary>
    Show,
}

/// <summary>Which of MSI's own key handlers are running right now.</summary>
/// <param name="Broker">OmApSvcBroker: mutes the microphone and shows MSI's popups.</param>
/// <param name="Center">MSI Center's background service: switches MSI's mode on the mode key.</param>
public sealed record MsiPresence(bool Broker, bool Center)
{
    public static MsiPresence None { get; } = new(false, false);

    public bool Any => Broker || Center;
}

/// <summary>
/// The "fnKeys" part of the panel settings file, read defensively: anything
/// missing or damaged falls back to the default.
/// </summary>
/// <param name="Enabled">Control Deck handles the keys.</param>
/// <param name="Popups">Control Deck shows its own popup for each key.</param>
/// <param name="MuteLights">Keep the F1 and F5 lights in step with the mute state (a firmware write; off until the user turns it on).</param>
/// <param name="EvenWithMsi">Act even while MSI's own handlers run (both then react to each key).</param>
/// <param name="OwnPictures">Show the pictures in the user's key-icons folder in place of the app's own tile.</param>
/// <param name="PairWindowsPowerMode">The panel's "Set Windows power mode with each mode" setting.</param>
public sealed record FnKeySettings(bool Enabled, bool Popups, bool MuteLights, bool EvenWithMsi, bool PairWindowsPowerMode, bool OwnPictures = false)
{
    public static FnKeySettings Default { get; } = new(true, true, false, false, true);

    /// <summary>Reads the whole settings object (the root of settings.json).</summary>
    public static FnKeySettings Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Default;
        }

        var pair = Flag(root, "pairWindowsPowerMode", Default.PairWindowsPowerMode);
        if (!root.TryGetProperty("fnKeys", out var keys) || keys.ValueKind != JsonValueKind.Object)
        {
            return Default with { PairWindowsPowerMode = pair };
        }

        return new FnKeySettings(
            Flag(keys, "enabled", Default.Enabled),
            Flag(keys, "popups", Default.Popups),
            Flag(keys, "muteLights", Default.MuteLights),
            Flag(keys, "evenWithMsi", Default.EvenWithMsi),
            pair,
            Flag(keys, "ownPictures", Default.OwnPictures));
    }

    private static bool Flag(JsonElement parent, string name, bool fallback) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}

/// <summary>Decides what Control Deck does with a key, so MSI and Control Deck never both act on it by accident.</summary>
public static class FnKeyPlanner
{
    public static FnAction Plan(FnKeyEvent key, FnKeySettings settings, MsiPresence msi)
    {
        if (!settings.Enabled)
        {
            return FnAction.None;
        }

        switch (key.Key)
        {
            // With MSI's broker running both would toggle the microphone and it would end up unchanged.
            case FnKey.MicMute:
                return msi.Broker && !settings.EvenWithMsi ? FnAction.None : FnAction.ToggleMic;

            case FnKey.ModeKey:
                return msi.Center && !settings.EvenWithMsi ? FnAction.None : FnAction.NextMode;

            case FnKey.Camera:
            case FnKey.KeyboardBacklight:
            case FnKey.FnLock:
            case FnKey.TouchpadOn:
            case FnKey.TouchpadOff:
                return ShowsPopup(settings, msi) ? FnAction.Show : FnAction.None;

            default:
                return FnAction.None;
        }
    }

    /// <summary>
    /// Popups for things Windows or the firmware switch by themselves (touchpad,
    /// Caps Lock, Num Lock, camera, backlight, Fn lock). MSI's broker shows its
    /// own, so Control Deck stays quiet while it runs unless asked not to.
    /// </summary>
    public static bool ShowsPopup(FnKeySettings settings, MsiPresence msi) =>
        settings.Enabled && settings.Popups && (!msi.Broker || settings.EvenWithMsi);

    /// <summary>The mute lights follow the mute state whenever the user turned them on, MSI or not: both write the same bit.</summary>
    public static bool SyncsLights(FnKeySettings settings) => settings.Enabled && settings.MuteLights;
}

/// <summary>The words in a popup. Kept here so they are tested with the rest of the mapping.</summary>
public sealed record FnPopup(FnPopupIcon Icon, string Title, string? Detail = null);

public enum FnPopupIcon
{
    MicOn,
    MicOff,
    CameraOn,
    CameraOff,
    ModeExtreme,
    ModeBalanced,
    ModeSuperBattery,
    KeyboardLight,
    FnLockOn,
    FnLockOff,
    TouchpadOn,
    TouchpadOff,
    CapsLockOn,
    CapsLockOff,
    NumLockOn,
    NumLockOff,
    Profile,
    CoolingNormal,
    CoolingAuto,
    CoolingMax,
    Memory,
    OverlayOn,
    OverlayOff,
    Problem,
}

public static class FnPopups
{
    public static FnPopup Mic(bool muted) =>
        muted ? new(FnPopupIcon.MicOff, "Microphone off") : new(FnPopupIcon.MicOn, "Microphone on");

    public static FnPopup Camera(bool on) =>
        on ? new(FnPopupIcon.CameraOn, "Camera on") : new(FnPopupIcon.CameraOff, "Camera off");

    public static FnPopup Mode(Firmware.PerformanceMode mode) => new(mode switch
    {
        Firmware.PerformanceMode.Highest => FnPopupIcon.ModeExtreme,
        Firmware.PerformanceMode.LowPower => FnPopupIcon.ModeSuperBattery,
        _ => FnPopupIcon.ModeBalanced,
    }, FnKeyMap.ModeName(mode), "Mode");

    public static FnPopup KeyboardLight() => new(FnPopupIcon.KeyboardLight, "Keyboard light");

    /// <summary>Fn lock's state comes from the firmware (0xD9 bit 1); null when it is not read yet.</summary>
    public static FnPopup FnLock(bool? on) => on switch
    {
        true => new(FnPopupIcon.FnLockOn, "Fn lock on"),
        false => new(FnPopupIcon.FnLockOff, "Fn lock off"),
        null => new(FnPopupIcon.FnLockOn, "Fn lock"),
    };

    public static FnPopup Touchpad(bool on) =>
        on ? new(FnPopupIcon.TouchpadOn, "Touchpad on") : new(FnPopupIcon.TouchpadOff, "Touchpad off");

    public static FnPopup CapsLock(bool on) =>
        new(on ? FnPopupIcon.CapsLockOn : FnPopupIcon.CapsLockOff, on ? "Caps Lock on" : "Caps Lock off");

    public static FnPopup NumLock(bool on) =>
        new(on ? FnPopupIcon.NumLockOn : FnPopupIcon.NumLockOff, on ? "Num Lock on" : "Num Lock off");

    /// <summary>A profile set from the tray menu or with a shortcut.</summary>
    public static FnPopup Profile(string name) => new(FnPopupIcon.Profile, name, "Profile");

    /// <summary>A cooling choice: "off", "auto" or "max".</summary>
    public static FnPopup Cooling(string cooling) => cooling switch
    {
        "max" => new(FnPopupIcon.CoolingMax, "Full fan speed", "Cooling"),
        "auto" => new(FnPopupIcon.CoolingAuto, "Auto cooling", "Cooling"),
        _ => new(FnPopupIcon.CoolingNormal, "Normal cooling", "Cooling"),
    };

    public static FnPopup Memory(long freedBytes) =>
        new(FnPopupIcon.Memory, freedBytes >= 50_000_000
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{freedBytes / (1024d * 1024 * 1024):0.0} GB freed")
            : "RAM already free", "Memory");

    /// <summary>The figures on top of a game, switched with a shortcut while no game is in front to show them.</summary>
    public static FnPopup Overlay(bool on) =>
        on ? new(FnPopupIcon.OverlayOn, "Game figures on") : new(FnPopupIcon.OverlayOff, "Game figures off");

    public static FnPopup Problem(string what) => new(FnPopupIcon.Problem, what);

    /// <summary>The file name a user's own picture for an icon goes by: <c>MicOff</c> → <c>mic-off.png</c>.</summary>
    public static string FileName(FnPopupIcon icon)
    {
        var name = icon.ToString();
        var text = new System.Text.StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]))
            {
                text.Append('-');
            }

            text.Append(char.ToLowerInvariant(name[i]));
        }

        return text.Append(".png").ToString();
    }
}
