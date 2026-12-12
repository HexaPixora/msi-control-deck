using System.ServiceProcess;
using ControlDeck.Core.Firmware;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace ControlDeck.Agent;

/// <summary>
/// The Windows service, also told by Windows when the laptop wakes and when
/// somebody signs in: both are moments MSI's software writes its own settings,
/// so the kept choices are checked again (see <see cref="PutBackWindow"/>).
/// </summary>
#pragma warning disable CA1416 // The agent only runs on Windows.
public sealed class AgentLifetime : WindowsServiceLifetime
{
    private readonly PutBackWindow _putBack;

    public AgentLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> hostOptions,
        IOptions<WindowsServiceLifetimeOptions> serviceOptions,
        PutBackWindow putBack)
        : base(environment, applicationLifetime, loggerFactory, hostOptions, serviceOptions)
    {
        _putBack = putBack;
        CanHandlePowerEvent = true;
        CanHandleSessionChangeEvent = true;
    }

    protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
    {
        if (powerStatus is PowerBroadcastStatus.ResumeAutomatic or PowerBroadcastStatus.ResumeSuspend or PowerBroadcastStatus.ResumeCritical)
        {
            _putBack.Woke(DateTimeOffset.UtcNow);
        }

        return base.OnPowerEvent(powerStatus);
    }

    protected override void OnSessionChange(SessionChangeDescription changeDescription)
    {
        if (changeDescription.Reason == SessionChangeReason.SessionLogon)
        {
            _putBack.Started(DateTimeOffset.UtcNow);
        }

        base.OnSessionChange(changeDescription);
    }
}
#pragma warning restore CA1416
