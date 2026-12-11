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
