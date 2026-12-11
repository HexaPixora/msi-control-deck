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
    public void Low_power_writes_C2_to_D2_and_highest_writes_C4()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme()); // 0xD2 reads C4

        var low = Writer(transport).SetPerformanceMode(PerformanceMode.LowPower);
        var high = Writer(transport).SetPerformanceMode(PerformanceMode.Highest);

        Assert.True(low.Applied);
        Assert.Equal(PerformanceMode.LowPower, low.State!.PerformanceMode);
        Assert.True(high.Applied);
        Assert.Equal(PerformanceMode.Highest, high.State!.PerformanceMode);
        Assert.Equal(2, transport.Writes.Count);
        Assert.Equal(new byte[] { 0xD2, 0xC2 }, transport.Writes[0][..2]);
        Assert.Equal(new byte[] { 0xD2, 0xC4 }, transport.Writes[1][..2]);
    }

    [Fact]
    public void Same_mode_and_unoffered_modes_send_nothing()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme());

        Assert.True(Writer(transport).SetPerformanceMode(PerformanceMode.Highest).Applied);
        Assert.False(Writer(transport).SetPerformanceMode(PerformanceMode.Unknown).Applied);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public void Balanced_writes_C1_to_D2()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme());

        var result = Writer(transport).SetPerformanceMode(PerformanceMode.Middle);

        Assert.True(result.Applied);
        Assert.Equal(PerformanceMode.Middle, result.State!.PerformanceMode);
        Assert.Equal(new byte[] { 0xD2, 0xC1 }, Assert.Single(transport.Writes)[..2]);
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

    [Fact]
    public void Charge_limit_80_writes_D0_to_D7_once()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme()); // 0xD7 reads E4

        var result = Writer(transport).SetChargeLimit(80);

        Assert.True(result.Applied);
        Assert.Equal(80, result.State!.ChargeLimitPercent);
        var write = Assert.Single(transport.Writes);
        Assert.Equal(0xD7, write[0]);
        Assert.Equal(0xD0, write[1]);
        Assert.All(write.Skip(2), b => Assert.Equal(0, b));
    }

    [Fact]
    public void Charge_limit_back_to_100_writes_E4()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme().With("Get_Data", 0xD7, "01 BC"));

        var result = Writer(transport).SetChargeLimit(100);

        Assert.True(result.Applied);
        Assert.Equal(0xE4, Assert.Single(transport.Writes)[1]);
    }

    [Fact]
    public void Charge_limit_already_set_sends_nothing()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme());

        Assert.True(Writer(transport).SetChargeLimit(100).Applied);
        Assert.Empty(transport.Writes);
    }

    [Theory]
    [InlineData(70)]
    [InlineData(50)]
    [InlineData(101)]
    public void Charge_limit_outside_msi_values_sends_nothing(int percent)
    {
        var transport = new WritableTransport(RecordedTransport.Extreme());

        Assert.False(Writer(transport).SetChargeLimit(percent).Applied);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public void Charge_limit_the_controller_ignores_is_reported()
    {
        var transport = new WritableTransport(RecordedTransport.Extreme(), applies: false);

        var result = Writer(transport).SetChargeLimit(60);

        Assert.False(result.Applied);
        Assert.Equal(100, result.State!.ChargeLimitPercent);
    }
}
