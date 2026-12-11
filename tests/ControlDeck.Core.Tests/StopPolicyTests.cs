using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;

namespace ControlDeck.Core.Tests;

public class StopPolicyTests
{
    private const string Windows = @"C:\WINDOWS";

    private static ServiceInfo Service(string? exePath) =>
        new("svc", "Some Service", "Auto", 100, exePath, null);

    private static AppInfo App(bool isProtected) =>
        new("key", "Some App", "Vendor", @"C:\Apps\app.exe", 1, 0, 0, isProtected, [1], []);

    [Fact]
    public void Protected_app_is_refused_and_ordinary_app_is_allowed()
    {
        Assert.False(StopPolicy.ForApp(App(isProtected: true)).Allowed);
        Assert.True(StopPolicy.ForApp(App(isProtected: false)).Allowed);
    }

    [Theory]
    [InlineData(@"C:\WINDOWS\System32\svchost.exe")]
    [InlineData(@"c:\windows\system32\spoolsv.exe")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe")]
    [InlineData(null)]
    public void Windows_security_and_unidentified_services_are_refused(string? exePath) =>
        Assert.False(StopPolicy.ForService(Service(exePath), Windows).Allowed);

    [Theory]
    [InlineData(@"C:\Program Files\Nahimic\NahimicService.exe")]
    [InlineData(@"C:\Program Files (x86)\MSI\MSI NBFoundation Service\MSIAPService.exe")]
    [InlineData(@"C:\WINDOWS-other\tool.exe")]
    public void Third_party_services_are_allowed(string exePath) =>
        Assert.True(StopPolicy.ForService(Service(exePath), Windows).Allowed);

    [Fact]
    public void Stop_commands_are_change_commands_and_reads_are_not()
    {
        Assert.Contains(AgentProtocol.StopApp, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.StopService, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.FreeMemory, AgentProtocol.ChangeCommands);
        Assert.Empty(AgentProtocol.ReadCommands.Intersect(AgentProtocol.ChangeCommands));
        Assert.False(AgentProtocol.IsKnown("shutdown"));
    }
}
