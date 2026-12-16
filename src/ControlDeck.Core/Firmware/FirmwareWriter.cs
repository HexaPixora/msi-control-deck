namespace ControlDeck.Core.Firmware;

public sealed record FirmwareWriteResult(bool Applied, string Message, FirmwareState? State);

/// <summary>
/// The only place that sends a firmware write. Every write is: read the
/// current state, ask <see cref="FirmwareWritePolicy"/>, send one byte (or the
/// six fan speeds), read back and confirm it took. The caller must hold the firmware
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
    private const string SetFanMethod = "Set_Fan";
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
    /// Sets the keyboard light by writing 0xD3, as MSI's own software does:
    /// 80 (off) to 83 (brightest). Read first, written once, read back.
    /// </summary>
    /// <param name="state">The latest full read, used for the controller check.</param>
    public FirmwareWriteResult SetKeyboardLight(int level, FirmwareState state)
    {
        if (level is < 0 or > KeyboardLight.MaxLevel)
        {
            return new FirmwareWriteResult(false, $"The keyboard light has no level {level}.", state);
        }

        var before = reader.ReadKeyboardLight();
        var value = KeyboardLight.Raw(level);
        var decision = policy.EvaluateKeyboardLight(state, before, value);
        if (!decision.Allowed)
        {
            return new FirmwareWriteResult(false, $"Write refused: {decision.Reason}.", state);
        }

        if (before == value)
        {
            return new FirmwareWriteResult(true, $"The keyboard light is already {KeyboardLight.Name(level)}.", state);
        }

        var accepted = SetData(FirmwareMap.KeyboardLightAddress, value);
        var after = reader.ReadKeyboardLight();
        if (after == value)
        {
            return new FirmwareWriteResult(true, $"The keyboard light is {KeyboardLight.Name(level)}.", state);
        }

        var reason = accepted ? $"the controller reads 0x{after:X2}, expected 0x{value:X2}" : "the firmware reported a failure";
        return new FirmwareWriteResult(false, $"The keyboard light did not change: {reason}.", state);
    }

    /// <summary>
    /// Switches the firmware performance mode by writing 0xD2, as MSI's own
    /// software does: C4 (Extreme), C1 (Balanced) or C2 (Super Battery).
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
    /// The mode switch, then the user's fan curve again if the mode change
    /// reset it (<paramref name="kept"/> says whether one is on). The mode
    /// result stands either way; the message says what became of the curve.
    /// </summary>
    public FirmwareWriteResult SetPerformanceMode(PerformanceMode mode, KeptSettings kept)
    {
        var result = SetPerformanceMode(mode);
        if (!result.Applied || result.State is not { } state || kept.FanSpeeds is not { } speeds)
        {
            return result;
        }

        try
        {
            var fan = SetFanCurve(speeds, kept.KnownFanTables, state);
            return fan.Outcome == FanCurveOutcome.CurveOn
                ? result with { State = fan.Write.State }
                : result with { State = fan.Write.State, Message = $"{result.Message} {fan.Write.Message}" };
        }
        catch (Exception ex)
        {
            // Only the table read before any fan write can end here: the mode is set, the fan untouched.
            return result with { Message = $"{result.Message} The fan curve could not be checked: {ex.Message}" };
        }
    }

    /// <summary>
    /// Turns the custom fan curve on, or changes it, in MSI's order: the six
    /// speeds first (Set_Fan, sub-feature 1), then bit 7 of 0xD4. Each write is
    /// read back. If any step fails, the factory speeds and automatic control
    /// are put back. Nothing is written when the curve is already in place.
    /// </summary>
    /// <param name="speeds">Six speeds in percent; see <see cref="FanCurve.Problem"/>.</param>
    /// <param name="writtenByControlDeck">Tables Control Deck wrote before, so its own curve is recognised.</param>
    /// <param name="state">A full read made just now, or null to make one.</param>
    public FanCurveResult SetFanCurve(IReadOnlyList<int> speeds, IReadOnlyList<string> writtenByControlDeck, FirmwareState? state = null)
    {
        if (FanCurve.Problem(speeds) is { } wrong)
        {
            return new FanCurveResult(FanCurveOutcome.Unchanged, new FirmwareWriteResult(false, $"The fan curve was not changed: {wrong}.", state));
        }

        var before = state ?? reader.ReadState();
        var live = reader.ReadFanTable();
        var package = live.PackageFor(speeds);

        // Every answer is in before the first write goes out.
        WriteDecision[] decisions =
        [
            policy.EvaluateFanTable(before, live, package),
            policy.EvaluateFanTableOwner(live, writtenByControlDeck),
            policy.Evaluate(before, FirmwareMap.FanModeAddress, FirmwareMap.FanFollowsCurve),
        ];
        if (decisions.FirstOrDefault(d => !d.Allowed) is { } refused)
        {
            return new FanCurveResult(FanCurveOutcome.Unchanged, new FirmwareWriteResult(false, $"The fan curve was not changed: {refused.Reason}.", before));
        }

        var tableInPlace = live.Speeds.SequenceEqual(speeds);
        if (tableInPlace && before.FanModeRaw == FirmwareMap.FanFollowsCurve)
        {
            return new FanCurveResult(FanCurveOutcome.CurveOn, new FirmwareWriteResult(true, "The fan already follows this curve.", before));
        }

        var after = before;
        string? problem;
        try
        {
            problem = tableInPlace ? null : WriteFanTable(package, speeds);
            problem ??= WriteFanMode(ref after, FirmwareMap.FanFollowsCurve);

            // Once more with the curve on: the switch itself must not have changed the speeds.
            if (problem is null && !reader.ReadFanTable().Speeds.SequenceEqual(speeds))
            {
                problem = "the speeds changed when the curve was turned on";
            }
        }
        catch (Exception ex)
        {
            // Whatever went wrong, a half-made change must not stay behind.
            problem = ex.Message.TrimEnd('.');
        }

        if (problem is null)
        {
            return new FanCurveResult(FanCurveOutcome.CurveOn, new FirmwareWriteResult(true, "The fan follows your curve.", after));
        }

        var back = PutFanAutomatic(after);
        return back.Outcome == FanCurveOutcome.Automatic
            ? new FanCurveResult(FanCurveOutcome.Automatic, new FirmwareWriteResult(
                false, $"The fan curve was not turned on: {problem}. The fan is back on factory speeds and automatic control.", back.Write.State))
            : new FanCurveResult(FanCurveOutcome.Unconfirmed, new FirmwareWriteResult(
                false, $"The fan curve was not turned on: {problem}. {back.Write.Message}", back.Write.State));
    }

    /// <summary>
    /// Back to automatic, in MSI's order: the factory speeds first, then bit 7
    /// of 0xD4 off. The bit alone is not enough, because the controller still
    /// uses parts of the table in automatic mode.
    /// </summary>
    public FanCurveResult SetFanAutomatic()
    {
        var before = reader.ReadState();
        return before.IsVerifiedController
            ? PutFanAutomatic(before)
            : new FanCurveResult(FanCurveOutcome.Unchanged, new FirmwareWriteResult(
                false, $"Write refused: {policy.Evaluate(before, FirmwareMap.FanModeAddress, FirmwareMap.FanAuto).Reason}.", before));
    }

    /// <summary>Both halves are tried even if the first fails: automatic control with the wrong table beats a curve nobody asked for.</summary>
    private FanCurveResult PutFanAutomatic(FirmwareState state)
    {
        var problems = new List<string>();
        Try(() =>
        {
            var live = reader.ReadFanTable();
            if (live.IsFactory)
            {
                return null;
            }

            var package = live.PackageFor(FanCurve.Factory);
            var decision = policy.EvaluateFanTable(state, live, package);
            return decision.Allowed ? WriteFanTable(package, FanCurve.Factory) : decision.Reason;
        });
        Try(() => WriteFanMode(ref state, FirmwareMap.FanAuto));

        return problems.Count == 0
            ? new FanCurveResult(FanCurveOutcome.Automatic, new FirmwareWriteResult(true, "The fan is on factory speeds and automatic control.", state))
            : new FanCurveResult(FanCurveOutcome.Unconfirmed, new FirmwareWriteResult(
                false, $"Going back to automatic did not finish: {string.Join("; ", problems)}. Choose Back to automatic to try again.", state));

        void Try(Func<string?> step)
        {
            try
            {
                if (step() is { } problem)
                {
                    problems.Add(problem);
                }
            }
            catch (Exception ex)
            {
                problems.Add(ex.Message.TrimEnd('.'));
            }
        }
    }

    /// <summary>One Set_Fan and its read-back. The caller has passed <see cref="FirmwareWritePolicy.EvaluateFanTable"/>.</summary>
    private string? WriteFanTable(byte[] package, IReadOnlyList<int> speeds)
    {
        var reply = transport.Invoke(SetFanMethod, package);
        _pause(FirmwareReader.CallGap);
        var accepted = reply.Length == FirmwareMap.PackageSize && reply[0] != 0;

        var after = reader.ReadFanTable();
        return after.Speeds.SequenceEqual(speeds)
            ? null
            : accepted
                ? $"the fan table reads {FanCurve.Format(after.Speeds)}, expected {FanCurve.Format(speeds)}"
                : "the firmware refused the fan speeds";
    }

    /// <summary>
    /// Sets 0xD4 and reads it back, unless it already holds the value. Read
    /// again right before the write, because the fan table write before it may
    /// have moved it. <paramref name="state"/> ends up with the last value read.
    /// </summary>
    private string? WriteFanMode(ref FirmwareState state, byte value)
    {
        state = state with { FanModeRaw = reader.ReadFanMode() };
        if (state.FanModeRaw == value)
        {
            return null;
        }

        if (policy.Evaluate(state, FirmwareMap.FanModeAddress, value) is { Allowed: false } refused)
        {
            return refused.Reason;
        }

        var accepted = SetData(FirmwareMap.FanModeAddress, value);
        state = state with { FanModeRaw = reader.ReadFanMode() };
        return state.FanModeRaw == value
            ? null
            : accepted
                ? $"the fan mode reads 0x{state.FanModeRaw:X2}, expected 0x{value:X2}"
                : "the firmware refused the fan mode";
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
