namespace ControlDeck.Core.Firmware;

public sealed record FirmwareWriteResult(bool Applied, string Message, FirmwareState? State);

/// <summary>
/// The only place that sends a firmware write. Every write is: read the
/// current state, ask <see cref="FirmwareWritePolicy"/>, send one byte, read
/// the state back and confirm the byte took. The caller must hold the firmware
/// channel exclusively; the firmware method is not thread-safe.
///
/// The Set_Data layout (byte 0 = controller address, byte 1 = value, reply
/// byte 0 non-zero on success) is not in the public documentation. It was
/// taken from MSI's own software on the target laptop (MSIWMIACPI2.dll and the
/// MSI Center Base Module, read on 2026-12-11), whose Cooler Boost code does
/// exactly this read-modify-write of bit 7 at address 0x98.
/// </summary>
public sealed class FirmwareWriter(
    IFirmwareTransport transport,
    FirmwareReader reader,
    FirmwareWritePolicy policy,
    Action<TimeSpan>? pause = null)
{
    private const string SetDataMethod = "Set_Data";
    private readonly Action<TimeSpan> _pause = pause ?? Thread.Sleep;

    public FirmwareWriteResult SetCoolerBoost(bool on)
    {
        var before = reader.ReadState();
        if (before.CoolerBoost == on)
        {
            return new FirmwareWriteResult(true, $"Cooler Boost is already {(on ? "on" : "off")}.", before);
        }

        var value = FirmwareWritePolicy.WithCoolerBoost(before.CoolerBoostRaw, on);
        var decision = policy.Evaluate(before, FirmwareMap.CoolerBoostAddress, value);
        if (!decision.Allowed)
        {
            return new FirmwareWriteResult(false, $"Write refused: {decision.Reason}.", before);
        }

        var accepted = SetData(FirmwareMap.CoolerBoostAddress, value);

        // Always read back, whatever the call reported: the state shown must be the real one.
        var after = reader.ReadState();
        if (after.CoolerBoostRaw == value)
        {
            return new FirmwareWriteResult(true, $"Cooler Boost is {(on ? "on" : "off")}.", after);
        }

        var reason = accepted
            ? $"the controller reads 0x{after.CoolerBoostRaw:X2}, expected 0x{value:X2}"
            : "the firmware reported a failure";
        return new FirmwareWriteResult(false, $"Cooler Boost did not change: {reason}.", after);
    }

    /// <summary>
    /// Lights or clears a mute light the way MSI's broker does: read the
    /// register, change bit 1 only, write once, read back. The address is
    /// fixed by <paramref name="light"/>; no other register can be reached.
    /// <paramref name="state"/> is the latest full read, used for the
    /// controller check, so a key press costs three calls instead of twenty.
    /// </summary>
    public FirmwareWriteResult SetMuteLight(MuteLight light, bool lit, FirmwareState state)
    {
        var before = reader.ReadMuteLightRegister(light);
        var value = FirmwareWritePolicy.WithMuteLight(before, lit);
        var name = light == MuteLight.Mic ? "microphone" : "speaker";
        if (before == value)
        {
            return new FirmwareWriteResult(true, $"The {name} light is already {(lit ? "on" : "off")}.", state);
        }

        var decision = policy.EvaluateMuteLight(state, light, before, value);
        if (!decision.Allowed)
        {
            return new FirmwareWriteResult(false, $"Write refused: {decision.Reason}.", state);
        }

        var address = light == MuteLight.Mic ? FirmwareMap.MicLightAddress : FirmwareMap.SpeakerLightAddress;
        var accepted = SetData(address, value);
        var after = reader.ReadMuteLightRegister(light);
        if (after == value)
        {
            return new FirmwareWriteResult(true, $"The {name} light is {(lit ? "on" : "off")}.", state);
        }

        var reason = accepted ? $"the controller reads 0x{after:X2}, expected 0x{value:X2}" : "the firmware reported a failure";
        return new FirmwareWriteResult(false, $"The {name} light did not change: {reason}.", state);
    }

    /// <summary>
    /// Switches the firmware performance mode by writing 0xD2, as MSI's own
    /// software does. Only the two values recorded on this laptop are offered:
    /// C4 (MSI Center "Extreme" and "Balanced") and C2 (MSI Center "Silent").
    /// </summary>
    public FirmwareWriteResult SetPerformanceMode(PerformanceMode mode)
    {
        byte value;
        switch (mode)
        {
            case PerformanceMode.Highest: value = FirmwareMap.ShiftHighest; break;
            case PerformanceMode.Middle: value = FirmwareMap.ShiftMiddle; break;
            case PerformanceMode.LowPower: value = FirmwareMap.ShiftLowPower; break;
            default: return new FirmwareWriteResult(false, $"Performance mode {mode} is not available on this laptop.", null);
        }

        var before = reader.ReadState();
        if (before.ShiftModeRaw == value)
        {
            return new FirmwareWriteResult(true, "That performance mode is already active.", before);
        }

        var decision = policy.Evaluate(before, FirmwareMap.ShiftModeAddress, value);
        if (!decision.Allowed)
        {
            return new FirmwareWriteResult(false, $"Write refused: {decision.Reason}.", before);
        }

        var accepted = SetData(FirmwareMap.ShiftModeAddress, value);
        var after = reader.ReadState();
        if (after.ShiftModeRaw == value)
        {
            return new FirmwareWriteResult(true, "Performance mode changed.", after);
        }

        var reason = accepted
            ? $"the controller reads 0x{after.ShiftModeRaw:X2}, expected 0x{value:X2}"
            : "the firmware reported a failure";
        return new FirmwareWriteResult(false, $"Performance mode did not change: {reason}.", after);
    }

    /// <summary>
    /// Sets the battery charge ceiling at 0xD7 the way MSI's battery tool does:
    /// read the register, keep bit 7, put the percentage in the low seven bits,
    /// write once, read back. Only MSI's three values are accepted.
    /// </summary>
    public FirmwareWriteResult SetChargeLimit(int percent)
    {
        if (!FirmwareMap.ChargeLimitPercents.Contains(percent))
        {
            return new FirmwareWriteResult(false, $"{percent}% is not offered. Choose 100, 80 or 60.", null);
        }

        var before = reader.ReadState();
        var value = FirmwareWritePolicy.WithChargeLimit(before.ChargeLimitRaw, percent);
        if (before.ChargeLimitRaw == value)
        {
            return new FirmwareWriteResult(true, $"The charge limit is already {percent}%.", before);
        }

        var decision = policy.Evaluate(before, FirmwareMap.ChargeLimitAddress, value);
        if (!decision.Allowed)
        {
            return new FirmwareWriteResult(false, $"Write refused: {decision.Reason}.", before);
        }

        var accepted = SetData(FirmwareMap.ChargeLimitAddress, value);
        var after = reader.ReadState();
        if (after.ChargeLimitRaw == value)
        {
            return new FirmwareWriteResult(true, $"The battery now stops charging at {percent}%.", after);
        }

        var reason = accepted
            ? $"the controller reads 0x{after.ChargeLimitRaw:X2}, expected 0x{value:X2}"
            : "the firmware reported a failure";
        return new FirmwareWriteResult(false, $"The charge limit did not change: {reason}.", after);
    }

    /// <summary>
    /// The firmware half of a GPU mode switch, in the order MSI's software uses:
    /// request the switch at 0xD1, wait, check that the firmware reports it as
    /// armed (status bit 1), then set 0xBE so the laptop powers back on after
    /// the shutdown. If the firmware does not arm, 0xD1 is put back.
    /// </summary>
    public GpuSwitchArmResult ArmGpuSwitch(FirmwareState current)
    {
        var before = reader.ReadGpuSwitchRegisters();
        var request = (byte)((before.ApStatus & 0xFC) | FirmwareMap.GpuSwitchRequested);

        var decision = policy.Evaluate(current, FirmwareMap.GpuSwitchRequestAddress, request);
        if (!decision.Allowed)
        {
            return new GpuSwitchArmResult(false, false, $"Write refused: {decision.Reason}.");
        }

        var accepted = SetData(FirmwareMap.GpuSwitchRequestAddress, request);
        _pause(GpuSwitchSettle);

        var after = reader.ReadGpuSwitchRegisters();
        if (!after.SwitchArmed)
        {
            var restored = policy.Evaluate(current, FirmwareMap.GpuSwitchRequestAddress, before.SwitchRegister).Allowed
                           && SetData(FirmwareMap.GpuSwitchRequestAddress, before.SwitchRegister);
            var why = accepted
                ? $"the firmware did not confirm the request (status 0x{after.ApStatus:X2})"
                : "the firmware reported a failure";
            return new GpuSwitchArmResult(
                false,
                false,
                $"The graphics switch was not armed: {why}. The request was {(restored ? "withdrawn" : "not withdrawn")}.");
        }

        var wakeDecision = policy.Evaluate(current, FirmwareMap.GpuSwitchWakeAddress, FirmwareMap.GpuSwitchWakeOn);
        var wake = wakeDecision.Allowed && SetData(FirmwareMap.GpuSwitchWakeAddress, FirmwareMap.GpuSwitchWakeOn);
        return new GpuSwitchArmResult(true, wake, "The graphics switch is armed.");
    }

    /// <summary>MSI's software waits two seconds between the request and the check.</summary>
    public static readonly TimeSpan GpuSwitchSettle = TimeSpan.FromSeconds(2);

    private bool SetData(byte address, byte value)
    {
        var package = new byte[FirmwareMap.PackageSize];
        package[0] = address;
        package[1] = value;
        var reply = transport.Invoke(SetDataMethod, package);
        _pause(FirmwareReader.CallGap);
        return reply.Length == FirmwareMap.PackageSize && reply[0] != 0;
    }
}
