using ControlDeck.Core.Ipc;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

public class ProcessorLimitTests
{
    [Theory]
    [InlineData("100", 100)]
    [InlineData("99", 99)]
    [InlineData("80", 80)]
    [InlineData("60", 60)]
    public void Offered_values_parse(string arg, int expected) =>
        Assert.Equal(expected, ProcessorLimit.Parse(arg));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("50")]
    [InlineData("5")]
    [InlineData(" 80")]
    [InlineData("+80")]
    [InlineData("80.0")]
    [InlineData("1000")]
    public void Anything_else_is_refused(string? arg) =>
        Assert.Null(ProcessorLimit.Parse(arg));

    [Fact]
    public void Both_new_commands_change_the_system_so_only_the_tray_app_may_send_them()
    {
        Assert.Contains(AgentProtocol.ChargeLimit, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.CpuLimit, AgentProtocol.ChangeCommands);
        Assert.DoesNotContain(AgentProtocol.ChargeLimit, AgentProtocol.ReadCommands);
        Assert.DoesNotContain(AgentProtocol.CpuLimit, AgentProtocol.ReadCommands);
    }
}
