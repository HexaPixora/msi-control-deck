using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Tests;

/// <summary>Captured reads plus a controller that either applies or ignores Set_Data.</summary>
internal sealed class WritableTransport(RecordedTransport inner, bool applies = true, bool reportsSuccess = true) : IFirmwareTransport
{
    public List<byte[]> Writes { get; } = [];

    public byte[] Invoke(string method, byte[] package)
    {
        if (method != "Set_Data")
        {
            return inner.Invoke(method, package);
        }

        Writes.Add(package);
        if (applies)
        {
            inner.With("Get_Data", package[0], $"01 {package[1]:X2}");
        }

        var reply = new byte[FirmwareMap.PackageSize];
        reply[0] = reportsSuccess ? (byte)1 : (byte)0;
        return reply;
    }
}

public class FirmwareWriterTests
{
    private static FirmwareWriter Writer(WritableTransport transport) =>
        new(transport, new FirmwareReader(transport, _ => { }), new FirmwareWritePolicy(), _ => { });

    [Fact]
    public void Turning_on_sends_one_write_of_address_98_with_only_bit_7_changed()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme()); // 0x98 reads 06

        var result = Writer(transport).SetCoolerBoost(true);

        Assert.True(result.Applied);
        Assert.True(result.State!.CoolerBoost);
        var write = Assert.Single(transport.Writes);
        Assert.Equal(FirmwareMap.PackageSize, write.Length);
        Assert.Equal(0x98, write[0]);
        Assert.Equal(0x86, write[1]);
        Assert.All(write.Skip(2), b => Assert.Equal(0, b));
    }

    [Fact]
    public void Turning_off_clears_only_bit_7()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme().With("Get_Data", 0x98, "01 86"));

        var result = Writer(transport).SetCoolerBoost(false);

        Assert.True(result.Applied);
        Assert.False(result.State!.CoolerBoost);
        Assert.Equal(0x06, Assert.Single(transport.Writes)[1]);
    }

    [Fact]
    public void Already_in_requested_state_sends_nothing()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme());

        var result = Writer(transport).SetCoolerBoost(false);

        Assert.True(result.Applied);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public void Unverified_controller_sends_nothing()
    {
        // Same machine, but the controller reports a different firmware version.
        var transport = new WritableTransport(
            RecordedTransport.Extreme().With("Get_EC", 0x00, "01 00 31 35 4B 31 49 4D 53 31 2E 39 39 39"));

        var result = Writer(transport).SetCoolerBoost(true);

        Assert.False(result.Applied);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public void Write_the_controller_ignores_is_reported_as_not_applied()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme(), applies: false);

        var result = Writer(transport).SetCoolerBoost(true);

        Assert.False(result.Applied);
        Assert.False(result.State!.CoolerBoost);
        Assert.Single(transport.Writes);
    }

    [Fact]
    public void Failure_status_is_reported_and_state_is_read_back()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme(), applies: false, reportsSuccess: false);

        var result = Writer(transport).SetCoolerBoost(true);

        Assert.False(result.Applied);
        Assert.Contains("failure", result.Message);
    }
}
