using System.Text;

namespace ControlDeck.Core.Firmware;

/// <summary>
/// Read-only access to firmware state. This class can only issue methods that
/// start with "Get_"; there is no write path in it by construction.
/// </summary>
public sealed class FirmwareReader(IFirmwareTransport transport, Action<TimeSpan>? pause = null)
{
    /// <summary>Minimum gap between firmware calls. The controller can lock up if polled too fast.</summary>
    public static readonly TimeSpan CallGap = TimeSpan.FromMilliseconds(500);

    private readonly Action<TimeSpan> _pause = pause ?? Thread.Sleep;
    private readonly Lock _gate = new();

    public FirmwareState ReadState()
    {
        lock (_gate)
        {
            var wmi = Get("Get_WMI", 0);
            var ec = Get("Get_EC", 0);
            var temperature = Get("Get_Temperature", 0);
            var fan = Get("Get_Fan", 0);

            return new FirmwareState(
                InterfaceMajor: wmi[1],
                InterfaceMinor: wmi[2],
                ControllerVersion: DecodeControllerVersion(ec),
                CpuTemperatureC: temperature[1],
                GpuTemperatureC: temperature[2],
                FanRpm: DecodeRpm(fan[1], fan[2]),
                ShiftModeRaw: GetData(FirmwareMap.ShiftModeAddress),
                FanModeRaw: GetData(FirmwareMap.FanModeAddress),
                CoolerBoostRaw: GetData(FirmwareMap.CoolerBoostAddress),
                SuperBatteryRaw: GetData(FirmwareMap.SuperBatteryAddress),
                ChargeLimitRaw: GetData(FirmwareMap.ChargeLimitAddress));
        }
    }

    /// <summary>Temperatures and fan only: three calls instead of nine, for the monitoring loop.</summary>
    public (int CpuC, int GpuC, int FanRpm) ReadSensors()
    {
        lock (_gate)
        {
            var temperature = Get("Get_Temperature", 0);
            var fan = Get("Get_Fan", 0);
            return (temperature[1], temperature[2], DecodeRpm(fan[1], fan[2]));
        }
    }

    /// <summary>
    /// The three firmware values MSI's software touches for a GPU switch: the
    /// status byte from Get_AP (reply byte 2) and controller addresses 0xD1 and
    /// 0xBE. Reads only.
    /// </summary>
    public GpuSwitchRegisters ReadGpuSwitchRegisters()
    {
        lock (_gate)
        {
            var ap = Get("Get_AP", 0);
            return new GpuSwitchRegisters(
                ApReplyHex: Convert.ToHexString(ap, 0, 8),
                ApStatus: ap[2],
                SwitchRegister: GetData(FirmwareMap.GpuSwitchRequestAddress),
                WakeRegister: GetData(FirmwareMap.GpuSwitchWakeAddress));
        }
    }

    /// <summary>The keyboard registers: Fn lock and MSI's flag (0xD9) and the two mute lights (0x2C, 0x2D). Reads only.</summary>
    public KeyRegisters ReadKeyRegisters()
    {
        lock (_gate)
        {
            return new KeyRegisters(
                GetData(FirmwareMap.KeyFlagsAddress),
                GetData(FirmwareMap.MicLightAddress),
                GetData(FirmwareMap.SpeakerLightAddress));
        }
    }

    /// <summary>One mute light register only, for the write path's read-back.</summary>
    public byte ReadMuteLightRegister(MuteLight light)
    {
        lock (_gate)
        {
            return GetData(light == MuteLight.Mic ? FirmwareMap.MicLightAddress : FirmwareMap.SpeakerLightAddress);
        }
    }

    /// <summary>
    /// The keyboard light register, the way MSI reads it: byte 4 of the Get_AP
    /// reply, right after the mode. Null when the reply does not have that shape.
    /// </summary>
    public byte? ReadKeyboardLight()
    {
        lock (_gate)
        {
            var ap = Get("Get_AP", 0);
            return (ap[3] & 0xF0) == 0xC0 ? ap[4] : null;
        }
    }

    /// <summary>The CPU fan speed table (Get_Fan, sub-feature 1). Reads only.</summary>
    public FanTable ReadFanTable()
    {
        lock (_gate)
        {
            return new FanTable(Get("Get_Fan", FirmwareMap.CpuFanTable));
        }
    }

    /// <summary>The fan mode register (0xD4) only, for the fan curve's read-back.</summary>
    public byte ReadFanMode()
    {
        lock (_gate)
        {
            return GetData(FirmwareMap.FanModeAddress);
        }
    }

    public static string DecodeControllerVersion(byte[] reply)
    {
        // Byte 0 is status, byte 1 a flag; the text follows: 12 characters of
        // version, then build date and time with no separator.
        var text = Encoding.ASCII.GetString(reply, 2, reply.Length - 2).TrimEnd('\0');
        return text.Length >= 12 ? text[..12] : text;
    }

    public static int DecodeRpm(byte high, byte low)
    {
        var reading = (high << 8) | low;
        return reading == 0 ? 0 : FirmwareMap.TachometerDivisor / reading;
    }

    private byte GetData(byte address) => Get("Get_Data", address)[1];

    private byte[] Get(string method, byte subFeature)
    {
        if (!method.StartsWith("Get_", StringComparison.Ordinal))
        {
            throw new FirmwareException($"FirmwareReader refuses non-read method '{method}'.");
        }

        var package = new byte[FirmwareMap.PackageSize];
        package[0] = subFeature;
        var reply = transport.Invoke(method, package);
        _pause(CallGap);

        if (reply.Length != FirmwareMap.PackageSize)
        {
            throw new FirmwareException($"{method} returned {reply.Length} bytes, expected {FirmwareMap.PackageSize}.");
        }

        if (reply[0] != 1)
        {
            throw new FirmwareException($"{method}(0x{subFeature:X2}) reported failure status 0x{reply[0]:X2}.");
        }

        return reply;
    }
}
