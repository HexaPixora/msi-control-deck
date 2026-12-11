using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Tests;

/// <summary>Replays byte packages captured from the real laptop on 2026-12-11.</summary>
internal sealed class RecordedTransport : IFirmwareTransport
{
    private readonly Dictionary<(string Method, byte Sub), byte[]> _replies = [];

    public List<string> Calls { get; } = [];

    public RecordedTransport With(string method, byte sub, string hex)
    {
        var bytes = new byte[FirmwareMap.PackageSize];
        var parts = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            bytes[i] = Convert.ToByte(parts[i], 16);
        }

        _replies[(method, sub)] = bytes;
        return this;
    }

    public byte[] Invoke(string method, byte[] package)
    {
        Calls.Add(method);
        return _replies[(method, package[0])];
    }

    /// <summary>"Silent + Cooler Boost on" snapshot, 10:37:35.</summary>
    public static RecordedTransport SilentWithCoolerBoost() => new RecordedTransport()
        .With("Get_WMI", 0x00, "01 02 08")
        .With("Get_EC", 0x00, "01 81 31 35 4B 31 49 4D 53 31 2E 31 31 33 30 38 31 39 32 30 32 34 31 35 3A 31 33 3A 32 32")
        .With("Get_Temperature", 0x00, "01 59 51")
        .With("Get_Fan", 0x00, "01 00 43")
        .With("Get_Data", 0xD2, "01 C2")
        .With("Get_Data", 0xD4, "01 0D")
        .With("Get_Data", 0x98, "01 86")
        .With("Get_Data", 0xEB, "01 0F")
        .With("Get_Data", 0xD7, "01 E4");

    /// <summary>"Extreme" snapshot, 10:34:44.</summary>
    public static RecordedTransport Extreme() => SilentWithCoolerBoost()
        .With("Get_Temperature", 0x00, "01 60 55")
        .With("Get_Fan", 0x00, "01 00 67")
        .With("Get_Data", 0xD2, "01 C4")
        .With("Get_Data", 0x98, "01 06")
        .With("Get_Data", 0xEB, "01 00");
}

public class FirmwareReaderTests
{
    private static FirmwareState Read(RecordedTransport transport) =>
        new FirmwareReader(transport, _ => { }).ReadState();

    [Fact]
    public void Decodes_extreme_snapshot()
    {
        var state = Read(RecordedTransport.Extreme());

        Assert.Equal((2, 8), (state.InterfaceMajor, state.InterfaceMinor));
        Assert.Equal("15K1IMS1.113", state.ControllerVersion);
        Assert.True(state.IsVerifiedController);
        Assert.Equal(96, state.CpuTemperatureC);
        Assert.Equal(85, state.GpuTemperatureC);
        Assert.Equal(4660, state.FanRpm);
        Assert.Equal(PerformanceMode.Highest, state.PerformanceMode);
        Assert.Equal(FanMode.Auto, state.FanMode);
        Assert.False(state.CoolerBoost);
        Assert.False(state.SuperBattery);
        Assert.Equal(100, state.ChargeLimitPercent);
    }

    [Fact]
    public void Decodes_silent_with_cooler_boost_snapshot()
    {
        var state = Read(RecordedTransport.SilentWithCoolerBoost());

        Assert.Equal(PerformanceMode.LowPower, state.PerformanceMode);
        Assert.True(state.CoolerBoost);
        Assert.True(state.SuperBattery);
        Assert.Equal(7164, state.FanRpm);
    }

    [Fact]
    public void Only_issues_read_methods()
    {
        var transport = RecordedTransport.Extreme();
        Read(transport);

        Assert.All(transport.Calls, call => Assert.StartsWith("Get_", call));
    }

    [Fact]
    public void Pauses_after_every_call()
    {
        var pauses = new List<TimeSpan>();
        var transport = RecordedTransport.Extreme();
        new FirmwareReader(transport, pauses.Add).ReadState();

        Assert.Equal(transport.Calls.Count, pauses.Count);
        Assert.All(pauses, p => Assert.True(p >= TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public void Failure_status_throws()
    {
        var transport = RecordedTransport.Extreme().With("Get_Temperature", 0x00, "00 00 00");

        Assert.Throws<FirmwareException>(() => Read(transport));
    }

    [Fact]
    public void Zero_tachometer_reading_is_zero_rpm() =>
        Assert.Equal(0, FirmwareReader.DecodeRpm(0, 0));
}

public class FirmwareWritePolicyTests
{
    private static readonly FirmwareState Extreme =
        new FirmwareReader(RecordedTransport.Extreme(), _ => { }).ReadState();

    private readonly FirmwareWritePolicy _policy = new();

    [Theory]
    [InlineData(FirmwareMap.ShiftModeAddress, FirmwareMap.ShiftHighest)]
    [InlineData(FirmwareMap.ShiftModeAddress, FirmwareMap.ShiftLowPower)]
    [InlineData(FirmwareMap.FanModeAddress, FirmwareMap.FanAuto)]
    [InlineData(FirmwareMap.SuperBatteryAddress, FirmwareMap.SuperBatteryOn)]
    public void Observed_values_are_allowed(byte address, byte value) =>
        Assert.True(_policy.Evaluate(Extreme, address, value).Allowed);

    [Fact]
    public void Vendor_defined_balanced_value_is_allowed() =>
        Assert.True(_policy.Evaluate(Extreme, FirmwareMap.ShiftModeAddress, FirmwareMap.ShiftMiddle).Allowed);

    [Theory]
    [InlineData(FirmwareMap.FanModeAddress, FirmwareMap.FanSilent)]
    public void Documented_only_values_need_opt_in(byte address, byte value)
    {
        Assert.False(_policy.Evaluate(Extreme, address, value).Allowed);
        Assert.True(new FirmwareWritePolicy(allowDocumentedOnlyValues: true).Evaluate(Extreme, address, value).Allowed);
    }

    [Theory]
    [InlineData(0xD2, 0xC3)] // user mode: not on the list
    [InlineData(0xD4, 0x8D)] // advanced fan curve mode
    [InlineData(0x50, 0x40)] // power limit
    [InlineData(0x72, 0x00)] // fan curve table
    [InlineData(0xD7, 0xC6)] // charge limit 70%: MSI does not offer it
    [InlineData(0xD7, 0x50)] // charge limit 80% with bit 7 cleared
    [InlineData(0x60, 0x99)] // GPU Dynamic Boost: MSI does not enable it for this board
    [InlineData(0x51, 0x40)] // power limit 2
    public void Everything_else_is_denied(byte address, byte value) =>
        Assert.False(new FirmwareWritePolicy(allowDocumentedOnlyValues: true).Evaluate(Extreme, address, value).Allowed);

    [Fact]
    public void Cooler_boost_may_only_flip_bit_seven()
    {
        Assert.True(_policy.Evaluate(Extreme, FirmwareMap.CoolerBoostAddress, 0x86).Allowed);
        Assert.True(_policy.Evaluate(Extreme, FirmwareMap.CoolerBoostAddress, 0x06).Allowed);
        Assert.False(_policy.Evaluate(Extreme, FirmwareMap.CoolerBoostAddress, 0x87).Allowed);
        Assert.False(_policy.Evaluate(Extreme, FirmwareMap.CoolerBoostAddress, 0x80).Allowed);
    }

    [Theory]
    [InlineData(0xE4)] // 100%
    [InlineData(0xD0)] // 80%
    [InlineData(0xBC)] // 60%
    public void Charge_limit_allows_msi_values_with_bit_seven_kept(byte value) =>
        Assert.True(_policy.Evaluate(Extreme, FirmwareMap.ChargeLimitAddress, value).Allowed);

    [Fact]
    public void Charge_limit_helper_keeps_bit_seven_as_read()
    {
        Assert.Equal(0xD0, FirmwareWritePolicy.WithChargeLimit(0xE4, 80));
        Assert.Equal(0xBC, FirmwareWritePolicy.WithChargeLimit(0xE4, 60));
        Assert.Equal(0x50, FirmwareWritePolicy.WithChargeLimit(0x64, 80));
    }

    [Fact]
    public void Unverified_controller_blocks_every_write()
    {
        var other = Extreme with { ControllerVersion = "15K1IMS1.114" };

        Assert.False(_policy.Evaluate(other, FirmwareMap.ShiftModeAddress, FirmwareMap.ShiftHighest).Allowed);
    }

    [Fact]
    public void Cooler_boost_helper_preserves_other_bits()
    {
        Assert.Equal(0x86, FirmwareWritePolicy.WithCoolerBoost(0x06, on: true));
        Assert.Equal(0x06, FirmwareWritePolicy.WithCoolerBoost(0x86, on: false));
    }
}

public class GpuSwitchRegisterTests
{
    [Fact]
    public void Reads_status_and_both_registers_without_any_write()
    {
        var transport = RecordedTransport.Extreme()
            .With("Get_AP", 0x00, "01 00 12")
            .With("Get_Data", 0xD1, "01 30")
            .With("Get_Data", 0xBE, "01 00");

        var registers = new FirmwareReader(transport, _ => { }).ReadGpuSwitchRegisters();

        Assert.Equal(0x12, registers.ApStatus);
        Assert.True(registers.SwitchArmed);
        Assert.Equal(0x30, registers.SwitchRegister);
        Assert.Equal(0x00, registers.WakeRegister);
        Assert.All(transport.Calls, call => Assert.StartsWith("Get_", call));
    }
}
