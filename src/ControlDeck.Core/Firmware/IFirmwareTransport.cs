namespace ControlDeck.Core.Firmware;

/// <summary>
/// Raw channel to the MSI_ACPI firmware class. One call at a time; the firmware
/// method is not thread-safe. Implementations must not retry on their own.
/// </summary>
public interface IFirmwareTransport
{
    /// <summary>
    /// Invokes a firmware method with a 32-byte package and returns the 32-byte reply.
    /// </summary>
    byte[] Invoke(string method, byte[] package);
}

public sealed class FirmwareException(string message) : Exception(message);
