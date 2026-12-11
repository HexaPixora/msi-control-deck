using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Tests;

internal sealed class FakeGpuVariable(byte modeByte, bool keepsWrites = true) : IGpuSwitchVariable
{
    private byte[] _data = [0x01, 0x01, 0x00, 0x04, 0x00, modeByte, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public List<byte> Writes { get; } = [];

    public byte ModeByte => _data[GpuSwitcher.ModeByte];

    public byte[] Read() => (byte[])_data.Clone();

    public void Write(byte[] data)
    {
        Writes.Add(data[GpuSwitcher.ModeByte]);
        if (keepsWrites)
        {
            _data = (byte[])data.Clone();
        }
    }
}

/// <summary>Firmware with the resting values read from the laptop; arms when 0xD1 is written, if told to.</summary>
internal sealed class GpuFirmware(bool arms) : IFirmwareTransport
{
    private readonly RecordedTransport _inner = RecordedTransport.Extreme()
        .With("Get_AP", 0x00, "01 00 00 C1 83 E4")
        .With("Get_Data", 0xD1, "01 00")
        .With("Get_Data", 0xBE, "01 00");

    public List<(byte Address, byte Value)> Writes { get; } = [];

    public byte[] Invoke(string method, byte[] package)
    {
        if (method != "Set_Data")
        {
            return _inner.Invoke(method, package);
        }

        Writes.Add((package[0], package[1]));
        _inner.With("Get_Data", package[0], $"01 {package[1]:X2}");
        if (package[0] == 0xD1 && package[1] == 0x01 && arms)
        {
            _inner.With("Get_AP", 0x00, "01 00 03 C1 83 E4");
        }

        var reply = new byte[FirmwareMap.PackageSize];
        reply[0] = 1;
        return reply;
    }
}

public class GpuSwitcherTests
{
    private const byte Resting = 0x70; // read from the laptop: Hybrid, Integrated supported, Discrete not

    private static (GpuSwitcher Switcher, FirmwareState State) Build(FakeGpuVariable variable, GpuFirmware firmware)
    {
        var reader = new FirmwareReader(firmware, _ => { });
        var writer = new FirmwareWriter(firmware, reader, new FirmwareWritePolicy(), _ => { });
        return (new GpuSwitcher(variable, writer), reader.ReadState());
    }

    [Fact]
    public void Integrated_writes_the_three_values_in_order()
    {
        var variable = new FakeGpuVariable(Resting);
        var firmware = new GpuFirmware(arms: true);
        var (switcher, state) = Build(variable, firmware);

        var result = switcher.Switch(GpuMode.Integrated, state);

        Assert.True(result.Applied);
        Assert.True(result.ShutdownNeeded);
        Assert.Equal(new byte[] { 0x72 }, variable.Writes);
        Assert.Equal([((byte)0xD1, (byte)0x01), ((byte)0xBE, (byte)0x02)], firmware.Writes);
    }

    [Fact]
    public void Back_to_hybrid_clears_the_request_bits()
    {
        var variable = new FakeGpuVariable(0x7A); // Integrated active and requested
        var firmware = new GpuFirmware(arms: true);
        var (switcher, state) = Build(variable, firmware);

        var result = switcher.Switch(GpuMode.Hybrid, state);

        Assert.True(result.Applied);
        Assert.True(result.ShutdownNeeded);
        Assert.Equal(0x78, variable.ModeByte);
        Assert.Contains(((byte)0xD1, (byte)0x01), firmware.Writes);
    }

    [Fact]
    public void Firmware_that_does_not_arm_is_rolled_back_with_no_wake_write()
    {
        var variable = new FakeGpuVariable(Resting);
        var firmware = new GpuFirmware(arms: false);
        var (switcher, state) = Build(variable, firmware);

        var result = switcher.Switch(GpuMode.Integrated, state);

        Assert.False(result.Applied);
        Assert.False(result.ShutdownNeeded);
        Assert.Equal(Resting, variable.ModeByte);
        Assert.Equal(new byte[] { 0x72, Resting }, variable.Writes);
        Assert.Equal([((byte)0xD1, (byte)0x01), ((byte)0xD1, (byte)0x00)], firmware.Writes);
    }

    [Fact]
    public void Bios_that_does_not_keep_the_value_stops_before_any_firmware_write()
    {
        var variable = new FakeGpuVariable(Resting, keepsWrites: false);
        var firmware = new GpuFirmware(arms: true);
        var (switcher, state) = Build(variable, firmware);

        Assert.False(switcher.Switch(GpuMode.Integrated, state).Applied);
        Assert.Empty(firmware.Writes);
    }

    [Theory]
    [InlineData(GpuMode.Discrete, Resting)]   // never offered
    [InlineData(GpuMode.Integrated, 0x50)]    // BIOS says integrated-only unsupported
    [InlineData(GpuMode.Integrated, 0x20)]    // BIOS says no switch at all
    public void Unsupported_requests_write_nothing(GpuMode mode, byte modeByte)
    {
        var variable = new FakeGpuVariable(modeByte);
        var firmware = new GpuFirmware(arms: true);
        var (switcher, state) = Build(variable, firmware);

        Assert.False(switcher.Switch(mode, state).Applied);
        Assert.Empty(variable.Writes);
        Assert.Empty(firmware.Writes);
    }

    [Fact]
    public void Mode_already_active_writes_nothing()
    {
        var variable = new FakeGpuVariable(Resting);
        var firmware = new GpuFirmware(arms: true);
        var (switcher, state) = Build(variable, firmware);

        var result = switcher.Switch(GpuMode.Hybrid, state);

        Assert.True(result.Applied);
        Assert.False(result.ShutdownNeeded);
        Assert.Empty(variable.Writes);
        Assert.Empty(firmware.Writes);
    }

    [Fact]
    public void Withdrawing_a_pending_switch_only_changes_the_bios_setting()
    {
        var variable = new FakeGpuVariable(0x72); // Hybrid active, Integrated requested
        var firmware = new GpuFirmware(arms: true);
        var (switcher, state) = Build(variable, firmware);

        var result = switcher.Switch(GpuMode.Hybrid, state);

        Assert.True(result.Applied);
        Assert.False(result.ShutdownNeeded);
        Assert.Equal(Resting, variable.ModeByte);
        Assert.Empty(firmware.Writes);
    }
}
