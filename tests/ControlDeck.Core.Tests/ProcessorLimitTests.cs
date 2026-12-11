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

    [Theory]
    [InlineData("0", 0)]
    [InlineData("4200", 4200)]
    [InlineData("3800", 3800)]
    [InlineData("3400", 3400)]
    public void Offered_clocks_parse(string arg, int expected) =>
        Assert.Equal(expected, ProcessorLimit.ParseClock(arg));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("100")]
    [InlineData("99")]
    [InlineData("3000")]
    [InlineData("5000")]
    [InlineData("4200 ")]
    [InlineData("-3400")]
    [InlineData("3400.0")]
    [InlineData("4294967295")]
    public void Any_other_clock_is_refused(string? arg) =>
        Assert.Null(ProcessorLimit.ParseClock(arg));

    [Fact]
    public void The_clock_command_changes_the_system_so_only_the_tray_app_may_send_it()
    {
        Assert.Contains(AgentProtocol.CpuClock, AgentProtocol.ChangeCommands);
        Assert.DoesNotContain(AgentProtocol.CpuClock, AgentProtocol.ReadCommands);
    }

    [Fact]
    public void A_percentage_caps_both_core_classes_and_removes_any_clock_cap()
    {
        var plan = ProcessorPlan.ForPercent(99);
        Assert.Equal(PlanValue.Both(99), plan.MaxState);
        Assert.Equal(PlanValue.Both(99), plan.MaxState1);
        Assert.Equal(PlanValue.Both(0), plan.MaxFrequency);
        Assert.Equal(PlanValue.Both(0), plan.MaxFrequency1);
    }

    [Fact]
    public void A_clock_cap_sets_both_core_classes_and_lifts_the_state_to_100()
    {
        var plan = ProcessorPlan.ForClock(3800);
        Assert.Equal(PlanValue.Both(100), plan.MaxState);
        Assert.Equal(PlanValue.Both(100), plan.MaxState1);
        Assert.Equal(PlanValue.Both(3800), plan.MaxFrequency);
        Assert.Equal(PlanValue.Both(3800), plan.MaxFrequency1);
    }

    [Fact]
    public void No_clock_cap_is_the_same_plan_as_turbo() =>
        Assert.Equal(ProcessorPlan.ForPercent(ProcessorLimit.Turbo), ProcessorPlan.ForClock(ProcessorLimit.NoClockCap));

    [Theory]
    [InlineData(100, "100")]
    [InlineData(99, "99")]
    [InlineData(80, "80")]
    [InlineData(60, "60")]
    public void Each_percentage_plan_reads_back_as_its_choice(int percent, string choice) =>
        Assert.Equal(choice, ProcessorPlan.ForPercent(percent).Choice);

    [Theory]
    [InlineData(4200, "4200")]
    [InlineData(3800, "3800")]
    [InlineData(3400, "3400")]
    [InlineData(0, "100")]
    public void Each_clock_plan_reads_back_as_its_choice(int mhz, string choice) =>
        Assert.Equal(choice, ProcessorPlan.ForClock(mhz).Choice);

    [Fact]
    public void Percentage_on_the_E_cores_only_matches_no_choice()
    {
        // What "No turbo" used to write: 99 on class 0, class 1 left at 100. The P-cores still boost.
        var plan = ProcessorPlan.ForPercent(99) with { MaxState1 = PlanValue.Both(100) };
        Assert.Null(plan.Choice);
    }

    [Fact]
    public void A_clock_cap_with_the_state_below_100_matches_no_choice()
    {
        var plan = ProcessorPlan.ForClock(3800) with { MaxState = PlanValue.Both(99), MaxState1 = PlanValue.Both(99) };
        Assert.Null(plan.Choice);
    }

    [Fact]
    public void Mains_and_battery_that_differ_match_no_choice()
    {
        var plan = ProcessorPlan.ForClock(3400) with { MaxFrequency1 = new PlanValue(3400, 0) };
        Assert.Null(plan.Choice);
    }

    [Fact]
    public void A_clock_that_is_not_offered_matches_no_choice() =>
        Assert.Null(ProcessorPlan.ForClock(3000).Choice);
}
