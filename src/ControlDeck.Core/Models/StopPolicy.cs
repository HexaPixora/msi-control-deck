namespace ControlDeck.Core.Models;

public sealed record StopDecision(bool Allowed, string Reason)
{
    public static StopDecision Allow() => new(true, "allowed");

    public static StopDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Decides what may be stopped. The agent applies this itself on every
/// request, so a protected item cannot be stopped whatever the UI sends.
/// </summary>
public static class StopPolicy
{
    public static StopDecision ForApp(AppInfo app) =>
        app.IsProtected
            ? StopDecision.Deny($"{app.Name} is protected (Windows, security software or Control Deck itself) and cannot be stopped.")
            : StopDecision.Allow();

    public static StopDecision ForService(ServiceInfo service, string windowsDirectory)
    {
        if (service.ExePath is null)
        {
            return StopDecision.Deny($"{service.DisplayName}: its program could not be identified, so it is treated as protected.");
        }

        var windowsPrefix = windowsDirectory.TrimEnd('\\') + "\\";
        if (service.ExePath.StartsWith(windowsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return StopDecision.Deny($"{service.DisplayName} is part of Windows and cannot be stopped from here.");
        }

        if (service.ExePath.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase) ||
            service.ExePath.Contains(@"\Microsoft\Windows Defender", StringComparison.OrdinalIgnoreCase))
        {
            return StopDecision.Deny($"{service.DisplayName} is security software and cannot be stopped.");
        }

        return StopDecision.Allow();
    }
}
