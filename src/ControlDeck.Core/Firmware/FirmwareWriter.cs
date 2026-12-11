namespace ControlDeck.Core.Firmware;

public sealed record FirmwareWriteResult(bool Applied, string Message, FirmwareState? State);

/// <summary>
/// The only place that sends a firmware write. Every write is: read the
/// current state, ask <see cref="FirmwareWritePolicy"/>, send one byte, read
/// the state back and confirm the byte took. The caller must hold the firmware
/// channel exclusively; the firmware method is not thread-safe.
/// </summary>
public sealed class FirmwareWriter(
    IFirmwareTransport transport,
    FirmwareReader reader,
    FirmwareWritePolicy policy,
    Action<TimeSpan>? pause = null)
{
    /// <summary>
    /// The byte layout of the firmware's Set_Data call is not in the public
    /// documentation. Until it has been confirmed for this machine, no write is
    /// sent: everything up to the send step runs, then the request is refused.
    /// </summary>
    public const bool SetDataLayoutConfirmed = false;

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

        if (!SetDataLayoutConfirmed)
        {
            return new FirmwareWriteResult(false, "Cooler Boost switching is not enabled yet: the firmware write call has not been confirmed for this machine.", before);
        }

        SetData(FirmwareMap.CoolerBoostAddress, value);

        var after = reader.ReadState();
        return after.CoolerBoostRaw == value
            ? new FirmwareWriteResult(true, $"Cooler Boost is {(on ? "on" : "off")}.", after)
            : new FirmwareWriteResult(false, $"The controller did not accept the change (0x98 reads 0x{after.CoolerBoostRaw:X2}, expected 0x{value:X2}).", after);
    }

    private void SetData(byte address, byte value)
    {
        // Deliberately unimplemented until the layout is confirmed; see SetDataLayoutConfirmed.
        _ = (transport, address, value, _pause);
        throw new FirmwareException("Set_Data layout is not confirmed.");
    }
}
