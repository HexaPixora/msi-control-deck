namespace ControlDeck.Core.Firmware;

public sealed record WriteDecision(bool Allowed, string Reason)
{
    public static WriteDecision Allow() => new(true, "allowed");

    public static WriteDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Decides whether a single-byte firmware write may be sent. Nothing in the
/// codebase writes yet; this is the gate every future write must pass.
/// </summary>
public sealed class FirmwareWritePolicy(bool allowDocumentedOnlyValues = false)
{
    private static readonly IReadOnlyDictionary<byte, byte[]> Observed = new Dictionary<byte, byte[]>
    {
        [FirmwareMap.ShiftModeAddress] = [FirmwareMap.ShiftHighest, FirmwareMap.ShiftLowPower],
        [FirmwareMap.FanModeAddress] = [FirmwareMap.FanAuto],
        [FirmwareMap.SuperBatteryAddress] = [FirmwareMap.SuperBatteryOff, FirmwareMap.SuperBatteryOn],

        // Resting values read on this unit; only used to undo a GPU switch request.
        [FirmwareMap.GpuSwitchRequestAddress] = [FirmwareMap.GpuSwitchIdle],
        [FirmwareMap.GpuSwitchWakeAddress] = [FirmwareMap.GpuSwitchWakeOff],
    };

    /// <summary>
    /// Not observed on this unit, but defined by the vendor's own software for
    /// this machine and listed for this board by msi-ec. See FirmwareMap.
    /// </summary>
    private static readonly IReadOnlyDictionary<byte, byte[]> VendorDefined = new Dictionary<byte, byte[]>
    {
        [FirmwareMap.ShiftModeAddress] = [FirmwareMap.ShiftMiddle],

        // The two GPU switch writes MSI's software makes (read from its code, 2026-12-11).
        [FirmwareMap.GpuSwitchRequestAddress] = [FirmwareMap.GpuSwitchRequested],
        [FirmwareMap.GpuSwitchWakeAddress] = [FirmwareMap.GpuSwitchWakeOn],
    };

    private static readonly IReadOnlyDictionary<byte, byte[]> DocumentedOnly = new Dictionary<byte, byte[]>
    {
        [FirmwareMap.FanModeAddress] = [FirmwareMap.FanSilent],
    };

    public WriteDecision Evaluate(FirmwareState current, byte address, byte value)
    {
        if (!current.IsVerifiedController)
        {
            return WriteDecision.Deny(
                $"controller reports '{current.ControllerVersion}', verified version is '{FirmwareMap.VerifiedControllerVersion}'");
        }

        if (address == FirmwareMap.CoolerBoostAddress)
        {
            // Only bit 7 may differ from what the controller currently holds.
            var changed = (byte)(current.CoolerBoostRaw ^ value);
            return changed is 0 or FirmwareMap.CoolerBoostBit
                ? WriteDecision.Allow()
                : WriteDecision.Deny("cooler boost write would change bits other than bit 7");
        }

        if (address == FirmwareMap.ChargeLimitAddress)
        {
            // As MSI does: bit 7 stays as the controller holds it; the rest is one of MSI's three ceilings.
            if (((current.ChargeLimitRaw ^ value) & FirmwareMap.ChargeLimitFlag) != 0)
            {
                return WriteDecision.Deny("charge limit write would change bit 7");
            }

            return FirmwareMap.ChargeLimitPercents.Contains(value & 0x7F)
                ? WriteDecision.Allow()
                : WriteDecision.Deny($"{value & 0x7F}% is not one of the charge limits MSI offers");
        }

        if (Observed.TryGetValue(address, out var observed) && observed.Contains(value))
        {
            return WriteDecision.Allow();
        }

        if (VendorDefined.TryGetValue(address, out var vendor) && vendor.Contains(value))
        {
            return WriteDecision.Allow();
        }

        if (DocumentedOnly.TryGetValue(address, out var documented) && documented.Contains(value))
        {
            return allowDocumentedOnlyValues
                ? WriteDecision.Allow()
                : WriteDecision.Deny("value is documented for this board but has not been observed on this unit");
        }

        return WriteDecision.Deny($"0x{address:X2} = 0x{value:X2} is not on the allowlist");
    }

    /// <summary>
    /// A mute light write: allowed only on the verified controller, only at
    /// 0x2C or 0x2D, and only if bit 1 is the one bit that differs from what
    /// the controller holds right now.
    /// </summary>
    public WriteDecision EvaluateMuteLight(FirmwareState current, MuteLight light, byte currentRaw, byte value)
    {
        if (!current.IsVerifiedController)
        {
            return WriteDecision.Deny(
                $"controller reports '{current.ControllerVersion}', verified version is '{FirmwareMap.VerifiedControllerVersion}'");
        }

        var changed = (byte)(currentRaw ^ value);
        return changed is 0 or FirmwareMap.MuteLightBit
            ? WriteDecision.Allow()
            : WriteDecision.Deny($"{light} light write would change bits other than bit 1");
    }

    public static byte WithMuteLight(byte currentRaw, bool lit) =>
        lit ? (byte)(currentRaw | FirmwareMap.MuteLightBit) : (byte)(currentRaw & ~FirmwareMap.MuteLightBit);

    /// <summary>MSI's formula: keep bit 7 of the current value, replace the low seven bits with the percentage.</summary>
    public static byte WithChargeLimit(byte currentRaw, int percent) =>
        (byte)((currentRaw & FirmwareMap.ChargeLimitFlag) | (percent & 0x7F));

    public static byte WithCoolerBoost(byte currentRaw, bool on) =>
        on ? (byte)(currentRaw | FirmwareMap.CoolerBoostBit) : (byte)(currentRaw & ~FirmwareMap.CoolerBoostBit);
}
