namespace ControlDeck.Core.Firmware;

public sealed record WriteDecision(bool Allowed, string Reason)
{
    public static WriteDecision Allow() => new(true, "allowed");

    public static WriteDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Decides whether a firmware write may be sent. Every write Control Deck
/// makes passes through here first.
/// </summary>
public sealed class FirmwareWritePolicy
{
    private static readonly IReadOnlyDictionary<byte, byte[]> Observed = new Dictionary<byte, byte[]>
    {
        [FirmwareMap.ShiftModeAddress] = [FirmwareMap.ShiftHighest, FirmwareMap.ShiftLowPower],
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

        if (address == FirmwareMap.FanModeAddress)
        {
            // Only bit 7 may differ, and the rest must be the automatic mode seen on this unit (0D).
            const byte rest = unchecked((byte)~FirmwareMap.FanCurveBit);
            return (current.FanModeRaw & rest) == FirmwareMap.FanAuto && (value & rest) == FirmwareMap.FanAuto
                ? WriteDecision.Allow()
                : WriteDecision.Deny($"the fan mode reads 0x{current.FanModeRaw:X2}; only 0D and 8D are ever changed into each other");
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

        return WriteDecision.Deny($"0x{address:X2} = 0x{value:X2} is not on the allowlist");
    }

    /// <summary>
    /// A fan speed table write (Set_Fan): allowed only on the verified
    /// controller, only for the CPU fan table, only with speeds
    /// <see cref="FanCurve.Problem"/> accepts, and only if nothing but the six
    /// speeds differs from the table just read.
    /// </summary>
    public WriteDecision EvaluateFanTable(FirmwareState current, FanTable live, byte[] package)
    {
        if (!current.IsVerifiedController)
        {
            return WriteDecision.Deny(
                $"controller reports '{current.ControllerVersion}', verified version is '{FirmwareMap.VerifiedControllerVersion}'");
        }

        if (package.Length != FirmwareMap.PackageSize || package[0] != FirmwareMap.CpuFanTable)
        {
            return WriteDecision.Deny("only the CPU fan table is ever written");
        }

        for (var i = 1; i < package.Length; i++)
        {
            var isSpeed = i is >= FanTable.FirstSpeed and < FanTable.FirstSpeed + FanCurve.Steps;
            if (!isSpeed && package[i] != live[i])
            {
                return WriteDecision.Deny($"the fan table write would change byte {i}, which is not a speed");
            }
        }

        return FanCurve.Problem(new FanTable(package).Speeds) is { } problem
            ? WriteDecision.Deny(problem)
            : WriteDecision.Allow();
    }

    /// <summary>
    /// A curve is turned on only over a table Control Deck can account for: the
    /// factory one, or one it wrote itself. Anything else belongs to another
    /// program, or to a controller state never seen here.
    /// </summary>
    public WriteDecision EvaluateFanTableOwner(FanTable live, IReadOnlyList<string> writtenByControlDeck) =>
        live.IsFactory || writtenByControlDeck.Contains(FanCurve.Format(live.Speeds))
            ? WriteDecision.Allow()
            : WriteDecision.Deny(
                $"the fan table holds {FanCurve.Format(live.Speeds)}, which is neither the factory curve nor one Control Deck wrote");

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

    /// <summary>
    /// A keyboard light write: allowed only on the verified controller, only
    /// over a value of the known form, and only to one of the four levels.
    /// </summary>
    public WriteDecision EvaluateKeyboardLight(FirmwareState current, byte? currentRaw, byte value)
    {
        if (!current.IsVerifiedController)
        {
            return WriteDecision.Deny(
                $"controller reports '{current.ControllerVersion}', verified version is '{FirmwareMap.VerifiedControllerVersion}'");
        }

        if (currentRaw is not { } raw || KeyboardLight.LevelOf(raw) is null)
        {
            return WriteDecision.Deny($"the keyboard light reads {(currentRaw is { } odd ? $"0x{odd:X2}" : "nothing")}, which is not a known level");
        }

        return KeyboardLight.LevelOf(value) is not null
            ? WriteDecision.Allow()
            : WriteDecision.Deny($"0x{value:X2} is not a keyboard light level");
    }

    public static byte WithMuteLight(byte currentRaw, bool lit) =>
        lit ? (byte)(currentRaw | FirmwareMap.MuteLightBit) : (byte)(currentRaw & ~FirmwareMap.MuteLightBit);

    /// <summary>MSI's formula: keep bit 7 of the current value, replace the low seven bits with the percentage.</summary>
    public static byte WithChargeLimit(byte currentRaw, int percent) =>
        (byte)((currentRaw & FirmwareMap.ChargeLimitFlag) | (percent & 0x7F));

    public static byte WithCoolerBoost(byte currentRaw, bool on) =>
        on ? (byte)(currentRaw | FirmwareMap.CoolerBoostBit) : (byte)(currentRaw & ~FirmwareMap.CoolerBoostBit);
}
