namespace ControlDeck.Core.Firmware;

/// <summary>Mode numbers as stored in the BIOS variable. Discrete is never written by Control Deck.</summary>
public enum GpuMode
{
    Hybrid = 0,
    Discrete = 1,
    Integrated = 2,
}

/// <summary>The BIOS variable that holds the GPU mode ("MsiDCVarData"). Both calls throw FirmwareException on failure.</summary>
public interface IGpuSwitchVariable
{
    byte[] Read();

    void Write(byte[] data);
}

public sealed record GpuSwitchArmResult(bool Armed, bool WakeSet, string Message);

public sealed record GpuSwitchResult(bool Applied, bool ShutdownNeeded, string Message);

/// <summary>
/// Switches the graphics mode the way MSI's software does (read from its code
/// on 2026-12-11): set bits 0-1 of byte 5 of the BIOS variable to the mode,
/// arm the switch in the firmware, then the laptop must be shut down. Every
/// step is checked, and a failed step puts the BIOS variable back.
/// </summary>
public sealed class GpuSwitcher(IGpuSwitchVariable variable, FirmwareWriter writer)
{
    public const int ModeByte = 5;
    private const byte SwitchSupportedBit = 0x10;
    private const byte IntegratedSupportedBit = 0x20;
    private const byte RequestMask = 0x03;

    public GpuSwitchResult Switch(GpuMode mode, FirmwareState current)
    {
        if (mode is not (GpuMode.Hybrid or GpuMode.Integrated))
        {
            return Refused("That graphics mode is not offered on this laptop.");
        }

        if (!current.IsVerifiedController)
        {
            return Refused($"Write refused: controller reports '{current.ControllerVersion}'.");
        }

        byte[] original;
        try
        {
            original = variable.Read();
        }
        catch (FirmwareException ex)
        {
            return Refused(ex.Message);
        }

        if (original.Length <= ModeByte)
        {
            return Refused("The BIOS setting has an unexpected size.");
        }

        var flags = original[ModeByte];
        if ((flags & SwitchSupportedBit) == 0)
        {
            return Refused("The BIOS reports that the graphics switch is not supported.");
        }

        if (mode == GpuMode.Integrated && (flags & IntegratedSupportedBit) == 0)
        {
            return Refused("The BIOS reports that integrated-only graphics is not supported.");
        }

        var active = (GpuMode)((flags >> 2) & RequestMask);
        var requested = (GpuMode)(flags & RequestMask);
        if (active == mode && requested == mode)
        {
            return new GpuSwitchResult(true, false, "That graphics mode is already active.");
        }

        var wanted = (byte[])original.Clone();
        wanted[ModeByte] = (byte)((flags & ~RequestMask) | (int)mode);

        if (!TryStore(wanted, out var problem))
        {
            return Refused($"The BIOS setting did not change: {problem}.");
        }

        if (active == mode)
        {
            // A switch was pending and the user went back to the mode that is running.
            return new GpuSwitchResult(true, false, "The pending graphics switch was withdrawn.");
        }

        GpuSwitchArmResult armed;
        try
        {
            armed = writer.ArmGpuSwitch(current);
        }
        catch (FirmwareException ex)
        {
            armed = new GpuSwitchArmResult(false, false, $"The firmware could not be reached: {ex.Message}.");
        }

        if (!armed.Armed)
        {
            var restored = TryStore(original, out _);
            return Refused($"{armed.Message} The BIOS setting was {(restored ? "put back" : "NOT put back")}.");
        }

        return new GpuSwitchResult(
            true,
            true,
            armed.WakeSet
                ? "Shut down to finish. The laptop turns itself back on in the new graphics mode."
                : "Shut down to finish, then press the power button: the automatic power-on could not be set.");
    }

    private bool TryStore(byte[] data, out string problem)
    {
        try
        {
            variable.Write(data);
            var stored = variable.Read();
            if (stored.Length > ModeByte && stored[ModeByte] == data[ModeByte])
            {
                problem = "";
                return true;
            }

            problem = "the BIOS did not keep the new value";
            return false;
        }
        catch (FirmwareException ex)
        {
            problem = ex.Message;
            return false;
        }
    }

    private static GpuSwitchResult Refused(string message) => new(false, false, message);
}
