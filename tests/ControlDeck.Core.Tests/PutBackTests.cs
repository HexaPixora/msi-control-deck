using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Tests;

/// <summary>
/// The kept choices over restarts, sign-ins and wakes, with MSI Center writing
/// its own mode and charge limit at the times its log shows.
/// </summary>
public class PutBackTests
{
    private sealed class MemoryFile(KeptSettings start) : IKeptSettingsFile
    {
        public KeptSettings Saved { get; private set; } = start;

        public KeptSettings Load() => Saved;

        public void Save(KeptSettings settings) => Saved = settings;
    }

    private const string Extreme = "01 C4";
    private const string Balanced = "01 C1";
    private const string SuperBattery = "01 C2";
    private const string Charge100 = "01 E4";
    private const string Charge80 = "01 D0";
    private const string BoostOff = "01 06";
    private const string BoostOn = "01 86";

    private static readonly DateTimeOffset Start = new(2026, 12, 12, 2, 23, 47, TimeSpan.Zero);

    private static FirmwareState State(string shift, string charge = Charge80, string boost = BoostOff) =>
        new FirmwareReader(
            RecordedTransport.Extreme().With("Get_Data", 0xD2, shift).With("Get_Data", 0xD7, charge).With("Get_Data", 0x98, boost), _ => { }).ReadState();

    private static DateTimeOffset At(int seconds) => Start.AddSeconds(seconds);

    /// <summary>One full read of the agent: what it would write.</summary>
    private static ReapplyPlan Check(PutBackWindow window, KeptChoices kept, FirmwareState now, int second) =>
        window.Allow(kept.PlanReapply(now), now, At(second));

    private static KeptChoices Kept(KeptSettings settings) => new(new MemoryFile(settings));

    [Fact]
    public void A_restart_with_msi_center_ends_on_the_users_settings()
    {
        // 12 December, 02:23: the agent starts, MSI writes Extreme 35 s later and 100% at 59 s.
        var kept = Kept(new KeptSettings("balanced", true, 80));
        var window = new PutBackWindow();
        window.Started(At(0));

        Assert.True(window.FirstCheckDue(At(0)));
        Assert.True(Check(window, kept, State(Balanced), 0).IsEmpty);

        var afterMode = Check(window, kept, State(Extreme), 60);
        Assert.Equal(PerformanceMode.Middle, afterMode.Mode);
        Assert.Null(afterMode.ChargeLimit);

        var afterCharge = Check(window, kept, State(Balanced, Charge100), 90);
        Assert.Null(afterCharge.Mode);
        Assert.Equal(80, afterCharge.ChargeLimit);

        Assert.True(Check(window, kept, State(Balanced), 120).IsEmpty);
    }

    [Fact]
    public void The_first_check_does_not_use_up_the_later_one()
    {
        // The firmware lost the mode over the restart, and MSI then writes its own as well.
        var kept = Kept(new KeptSettings("low-power", true, null));
        var window = new PutBackWindow();
        window.Started(At(0));

        Assert.Equal(PerformanceMode.LowPower, Check(window, kept, State(Extreme), 0).Mode);
        Assert.Equal(PerformanceMode.LowPower, Check(window, kept, State(Extreme), 60).Mode);
    }

    [Fact]
    public void A_second_change_in_the_window_is_somebodys_choice()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80));
        var window = new PutBackWindow();
        window.Started(At(0));
        Check(window, kept, State(Balanced), 0);
        Check(window, kept, State(Extreme), 30);

        Assert.True(Check(window, kept, State(SuperBattery), 60).IsEmpty);
    }

    [Fact]
    public void A_change_long_after_the_start_is_left_alone()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80));
        var window = new PutBackWindow();
        window.Started(At(0));
        Check(window, kept, State(Balanced), 0);

        Assert.False(window.IsOpen(At(301)));
        Assert.True(Check(window, kept, State(SuperBattery), 301).IsEmpty);
    }

    [Fact]
    public void A_late_sign_in_opens_the_window_again()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80));
        var window = new PutBackWindow();
        window.Started(At(0));
        Check(window, kept, State(Balanced), 0);

        window.Started(At(1200));
        Check(window, kept, State(Balanced), 1200);

        Assert.Equal(PerformanceMode.Middle, Check(window, kept, State(Extreme), 1260).Mode);
    }

    [Fact]
    public void After_a_wake_the_check_waits_for_msis_write()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80));
        var window = new PutBackWindow();
        window.Woke(At(0));

        Assert.True(window.IsOpen(At(3)));
        Assert.False(window.FirstCheckDue(At(3)));
        Assert.True(Check(window, kept, State(Balanced), 3).IsEmpty); // must not use up the check
        Assert.True(window.FirstCheckDue(At(10)));
        Assert.Equal(PerformanceMode.Middle, Check(window, kept, State(Extreme), 10).Mode);

        // One check only: Fn+F7 pressed after it stays.
        Assert.False(window.IsOpen(At(15)));
        Assert.True(Check(window, kept, State(SuperBattery), 40).IsEmpty);
    }

    [Fact]
    public void Max_cooling_is_put_back_but_never_switched_off()
    {
        var max = new KeptSettings("balanced", true, 80, CoolerBoost: true);

        Assert.True(ReapplyPlan.For(State(Balanced), max).CoolerBoost);
        Assert.True(ReapplyPlan.For(State(Balanced, boost: BoostOn), max).IsEmpty);
        Assert.True(ReapplyPlan.For(State(Balanced, boost: BoostOn), max with { CoolerBoost = false }).IsEmpty);
    }

    [Fact]
    public void Max_cooling_is_kept_until_it_is_switched_off_or_left_to_the_rule()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80));
        kept.ChangeCoolerBoost(true, () => new FirmwareWriteResult(true, "on", null));
        Assert.True(kept.Current.CoolerBoost);

        kept.ChangeCoolerBoost(false, () => new FirmwareWriteResult(true, "off", null));
        Assert.False(kept.Current.CoolerBoost);

        kept.ChangeCoolerBoost(true, () => new FirmwareWriteResult(true, "on", null));
        kept.ForgetCoolerBoost();
        Assert.False(kept.Current.CoolerBoost);

        kept.ChangeCoolerBoost(true, () => new FirmwareWriteResult(false, "not set", null));
        Assert.False(kept.Current.CoolerBoost);
    }

    [Fact]
    public void Max_cooling_switched_off_elsewhere_is_forgotten_after_two_reads()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80, CoolerBoost: true));

        kept.NoteCoolerBoost(false);
        kept.NoteCoolerBoost(true);
        kept.NoteCoolerBoost(false);
        Assert.True(kept.Current.CoolerBoost);

        kept.NoteCoolerBoost(false);
        Assert.False(kept.Current.CoolerBoost);
    }

    [Fact]
    public void The_fan_curve_is_looked_at_again_only_when_something_moved()
    {
        var kept = Kept(new KeptSettings("balanced", true, 80).WithFanCurve("45,50,58,68,76,90"));
        var window = new PutBackWindow();
        window.Started(At(0));
        var onCurve = State(Balanced) with { FanModeRaw = FirmwareMap.FanFollowsCurve };

        Assert.NotNull(Check(window, kept, onCurve, 0).FanCurve);
        Assert.Null(Check(window, kept, onCurve, 30).FanCurve);
        Assert.NotNull(Check(window, kept, onCurve with { ShiftModeRaw = FirmwareMap.ShiftHighest }, 60).FanCurve);
    }

    [Fact]
    public void An_update_from_a_version_without_a_record_keeps_what_is_active()
    {
        var file = new MemoryFile(KeptSettings.Empty);

        new KeptChoices(file).AdoptMissing(State(Balanced, Charge80));

        Assert.Equal(new KeptSettings("balanced", false, 80), file.Saved);
    }

    [Fact]
    public void A_recorded_choice_is_never_replaced_by_what_the_laptop_holds()
    {
        var file = new MemoryFile(new KeptSettings("low-power", true, 60));

        new KeptChoices(file).AdoptMissing(State(Extreme, Charge100));

        Assert.Equal(new KeptSettings("low-power", true, 60), file.Saved);
    }

    [Fact]
    public void A_mode_chosen_with_msis_key_comes_back_after_a_restart()
    {
        var file = new MemoryFile(new KeptSettings("balanced", true, 80));
        new KeptChoices(file).RecordMode(PerformanceMode.LowPower);

        var afterRestart = new KeptChoices(file);
        Assert.Equal(PerformanceMode.LowPower, afterRestart.PlanReapply(State(Extreme)).Mode);

        new KeptChoices(file).RecordMode(PerformanceMode.Unknown);
        Assert.Equal("low-power", file.Saved.Mode);
    }

    [Fact]
    public void A_settings_file_is_replaced_whole()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "settings-file-test");
        var path = Path.Combine(folder, "kept.json");
        ControlDeck.Core.Storage.SettingsFile.Write(path, "a long first text");
        ControlDeck.Core.Storage.SettingsFile.Write(path, "new");

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(folder));
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Nothing_is_recorded_from_an_unknown_controller()
    {
        var file = new MemoryFile(KeptSettings.Empty);

        new KeptChoices(file).AdoptMissing(State(Balanced) with { ControllerVersion = "other" });

        Assert.Equal(KeptSettings.Empty, file.Saved);
    }
}
