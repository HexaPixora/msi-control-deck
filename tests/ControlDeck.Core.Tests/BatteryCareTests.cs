using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

public class BatteryHistoryTests
{
    private const string Report = """
        <?xml version="1.0" encoding="utf-8"?>
        <BatteryReport xmlns="http://schemas.microsoft.com/battery/2012">
          <Batteries><Battery><DesignCapacity>52007</DesignCapacity></Battery></Batteries>
          <History>
            <HistoryEntry LocalStartDate="2026-03-30T09:54:17" LocalEndDate="2026-04-06T13:22:45" DesignCapacity="52007" FullChargeCapacity="34389" CycleCount="0" BatteryChanged="0" />
            <HistoryEntry LocalStartDate="2026-04-06T13:22:45" LocalEndDate="2026-04-17T20:10:54" DesignCapacity="0" FullChargeCapacity="0" CycleCount="0" BatteryChanged="0" />
            <HistoryEntry LocalStartDate="2026-12-15T00:00:00" LocalEndDate="2026-12-15T23:59:59" DesignCapacity="52007" FullChargeCapacity="30951" CycleCount="0" BatteryChanged="0" />
          </History>
        </BatteryReport>
        """;

    [Fact]
    public void Reads_windows_own_record_and_skips_days_without_a_battery()
    {
        var history = BatteryHistory.Parse(Report)!;

        Assert.Equal(2, history.Readings.Count);
        Assert.Equal(new CapacityReading(new DateOnly(2026, 3, 30), new DateOnly(2026, 4, 6), 34.389, 52.007), history.Readings[0]);
        Assert.Equal("Holds 31.0 Wh, 60% of new. That is 3.4 Wh less than on 30 Mar 2026.", history.Summary());
    }

    [Fact]
    public void An_earlier_battery_is_left_out()
    {
        var history = BatteryHistory.Parse(Report.Replace("FullChargeCapacity=\"30951\" CycleCount=\"0\" BatteryChanged=\"0\"", "FullChargeCapacity=\"51800\" CycleCount=\"0\" BatteryChanged=\"1\""))!;

        Assert.Equal(51.8, Assert.Single(history.Readings).FullWh);
        Assert.Equal("Holds 51.8 Wh, 100% of new.", history.Summary());
    }

    [Fact]
    public void Two_readings_that_end_on_one_day_count_once()
    {
        var history = BatteryHistory.Parse(Report.Replace("LocalStartDate=\"2026-03-30T09:54:17\" LocalEndDate=\"2026-04-06T13:22:45\"", "LocalStartDate=\"2026-12-08T05:50:00\" LocalEndDate=\"2026-12-15T05:50:00\""))!;

        Assert.Equal(30.951, Assert.Single(history.Readings).FullWh);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<Other/>")]
    public void Anything_else_is_no_report(string text) => Assert.Null(BatteryHistory.Parse(text));

    [Fact]
    public void A_report_without_history_says_so()
    {
        var history = BatteryHistory.Parse("<BatteryReport/>")!;

        Assert.Empty(history.Readings);
        Assert.Null(history.Nearest(0.5));
        Assert.Contains("no record", history.Summary());
    }

    [Fact]
    public void The_graph_counts_days_and_leaves_room()
    {
        var day = new DateOnly(2026, 1, 1);
        var history = new BatteryHistory([new(day, day, 34, 52), new(day, day.AddDays(1), 33, 52), new(day, day.AddDays(10), 31, 52)]);

        Assert.Equal((20, 40), (history.Low, history.High));
        Assert.Equal(0, history.X(history.Readings[0]));
        Assert.Equal(0.1, history.X(history.Readings[1]), 6);
        Assert.Equal(1, history.X(history.Readings[2]));
        Assert.Equal(0.5, history.Y(30), 6);
        Assert.Equal(history.Readings[1], history.Nearest(0.2));
    }

    [Fact]
    public void One_reading_is_enough_for_a_graph()
    {
        var day = new DateOnly(2026, 1, 1);
        var history = new BatteryHistory([new(day, day, 31, 52)]);

        Assert.Equal(1, history.X(history.Readings[0]));
        Assert.True(history.High > history.Low);
    }
}

public class BatteryCalibrationTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 16, 12, 0, 0, TimeSpan.FromHours(5));

    private static BatteryReport Battery(double percent, bool pluggedIn, bool charging = false, double full = 31) =>
        new(true, "LION", 52, full, full * percent / 100, 40, null, pluggedIn, charging, !pluggedIn, null, null, null, null);

    private static CalibrationRun Run(CalibrationStep step, DateTimeOffset? toldAt = null) => new(step, Start, 31, 8, ToldAt: toldAt);

    [Fact]
    public void A_whole_calibration_asks_twice_and_ends()
    {
        var run = new CalibrationRun(CalibrationStep.Charge, Start, 31, 8);
        var at = Start;
        var events = new List<CalibrationEvent>();

        Feed(Battery(80, true, charging: true));
        Feed(Battery(99, true, charging: true));
        Feed(Battery(100, true), 3);
        Assert.Equal(CalibrationStep.Drain, run!.Step);
        Feed(Battery(100, true));
        Feed(Battery(60, false));
        Feed(Battery(9, false));
        Assert.Equal(CalibrationStep.Drain, run!.Step);
        Feed(Battery(8, false));
        Assert.Equal(CalibrationStep.Recharge, run!.Step);
        Feed(Battery(8, true));
        Feed(Battery(50, true, charging: true));
        Feed(Battery(100, true, full: 32.5), 3);

        Assert.Null(run);
        Assert.Equal([CalibrationEvent.Unplug, CalibrationEvent.PlugIn, CalibrationEvent.Finished], events);

        void Feed(BatteryReport battery, int times = 1)
        {
            for (var i = 0; i < times; i++)
            {
                at += TimeSpan.FromSeconds(30);
                (run, var happened) = run!.Next(battery, 100, at);
                if (happened != CalibrationEvent.None)
                {
                    events.Add(happened);
                }
            }
        }
    }

    [Fact]
    public void A_moment_of_not_charging_is_not_full()
    {
        CalibrationRun? run = Run(CalibrationStep.Charge);
        (run, _) = run!.Next(Battery(96, true), 100, Start);
        (run, _) = run!.Next(Battery(96, true), 100, Start);
        (run, _) = run!.Next(Battery(96, true, charging: true), 100, Start);

        Assert.Equal(0, run!.FullReadings);
        Assert.Equal(CalibrationStep.Charge, run!.Step);
    }

    [Fact]
    public void A_battery_that_stops_at_97_counts_as_full()
    {
        var run = Run(CalibrationStep.Recharge);
        CalibrationEvent happened = default;
        for (var i = 0; i < CalibrationRun.FullReadingsNeeded; i++)
        {
            (run, happened) = run!.Next(Battery(97, true), 100, Start);
        }

        Assert.Null(run);
        Assert.Equal(CalibrationEvent.Finished, happened);
    }

    [Fact]
    public void Not_charging_at_80_is_never_full()
    {
        var run = Run(CalibrationStep.Charge);
        for (var i = 0; i < 10; i++)
        {
            (run, _) = run!.Next(Battery(80, true), 100, Start);
        }

        Assert.Equal(CalibrationStep.Charge, run!.Step);
    }

    [Fact]
    public void An_empty_battery_is_reminded_every_five_minutes()
    {
        var run = Run(CalibrationStep.Recharge, toldAt: Start);

        Assert.Equal(CalibrationEvent.None, run.Next(Battery(7, false), 100, Start.AddMinutes(4)).Event);
        var (next, happened) = run.Next(Battery(6, false), 100, Start.AddMinutes(5));
        Assert.Equal(CalibrationEvent.PlugIn, happened);
        Assert.Equal(Start.AddMinutes(5), next!.ToldAt);
    }

    [Fact]
    public void Unplugging_for_a_moment_while_recharging_says_nothing() =>
        Assert.Equal(CalibrationEvent.None, Run(CalibrationStep.Recharge).Next(Battery(50, false), 100, Start).Event);

    [Fact]
    public void A_limit_set_meanwhile_ends_it()
    {
        var (run, happened) = Run(CalibrationStep.Drain).Next(Battery(50, false), 80, Start);
        Assert.Null(run);
        Assert.Equal(CalibrationEvent.LimitChanged, happened);
    }

    [Fact]
    public void A_forgotten_one_ends_after_a_week() =>
        Assert.Equal((null, CalibrationEvent.Expired), Run(CalibrationStep.Drain).Next(Battery(50, true), 100, Start.AddDays(7).AddSeconds(1)));

    [Fact]
    public void No_reading_changes_nothing()
    {
        var run = Run(CalibrationStep.Drain);
        Assert.Equal((run, CalibrationEvent.None), run.Next(null, null, Start));
        Assert.Equal((run, CalibrationEvent.None), run.Next(BatteryReport.Missing("no"), null, Start));
    }

    [Theory]
    [InlineData(null, 8)]
    [InlineData(2, 8)]
    [InlineData(5, 8)]
    [InlineData(10, 13)]
    [InlineData(60, 20)]
    public void Draining_ends_before_windows_puts_the_laptop_to_sleep(int? critical, int low) =>
        Assert.Equal(low, CalibrationRun.LowPercentFor(critical));

    [Theory]
    [InlineData(CalibrationStep.Charge, true, true)]
    [InlineData(CalibrationStep.Charge, false, false)]
    [InlineData(CalibrationStep.Drain, false, true)]
    [InlineData(CalibrationStep.Drain, true, false)]
    [InlineData(CalibrationStep.Recharge, true, true)]
    [InlineData(CalibrationStep.Recharge, false, false)] // almost empty: it must be free to sleep
    public void Sleep_is_held_back_only_while_the_battery_moves(CalibrationStep step, bool pluggedIn, bool awake) =>
        Assert.Equal(awake, Run(step).KeepsAwake(Battery(50, pluggedIn)));

    [Fact]
    public void What_is_saved_comes_back_the_same()
    {
        var memory = new CalibrationMemory(Run(CalibrationStep.Drain, Start), 80, new CalibrationResult(Start, 6.5, 31, 32.5));
        Assert.Equal(memory, JsonSerializer.Deserialize<CalibrationMemory>(JsonSerializer.Serialize(memory, AgentProtocol.Json), AgentProtocol.Json));
    }

    [Fact]
    public void The_words_say_what_to_do()
    {
        Assert.Equal(("Unplug the charger", "Then use the laptop as usual until 8%. It is at 100%.", true), CalibrationText.Now(Run(CalibrationStep.Drain), Battery(100, true)));
        Assert.Equal(("Draining to 8%", "Leave the charger out and use the laptop as usual. It is at 41%.", false), CalibrationText.Now(Run(CalibrationStep.Drain), Battery(41, false)));
        Assert.Equal("Step 3 of 3", CalibrationText.StepName(CalibrationStep.Recharge));
        Assert.Contains("31.0 Wh before and 32.5 Wh after", CalibrationText.Last(new CalibrationResult(Start, 6.5, 31, 32.5)));
        Assert.Equal("The battery reported 31.0 Wh before and 32.5 Wh after.", CalibrationText.Notice(CalibrationEvent.Finished, Run(CalibrationStep.Recharge), new CalibrationResult(Start, 6.5, 31, 32.5))!.Text);
        Assert.Null(CalibrationText.Notice(CalibrationEvent.None, Run(CalibrationStep.Drain), null));
    }
}

public class KeyboardLightTests
{
    /// <summary>The reply seen on the laptop on 2026-12-16: Balanced, light at its brightest.</summary>
    private const string Seen = "01 00 00 C1 83 D0 00 00";

    /// <summary>Keeps 0xD3 where the controller keeps it: in the Get_AP reply.</summary>
    private sealed class Laptop(string reply = Seen, bool applies = true) : IFirmwareTransport
    {
        private readonly RecordedTransport _inner = RecordedTransport.Extreme().With("Get_AP", 0x00, reply);

        public List<(byte Address, byte Value)> Writes { get; } = [];

        public byte[] Invoke(string method, byte[] package)
        {
            if (method != "Set_Data")
            {
                return _inner.Invoke(method, package);
            }

            Writes.Add((package[0], package[1]));
            if (applies)
            {
                _inner.With("Get_AP", 0x00, $"01 00 00 C1 {package[1]:X2} D0 00 00");
            }

            return [1, .. new byte[FirmwareMap.PackageSize - 1]];
        }
    }

    private static (FirmwareWriteResult Result, Laptop Laptop) Set(int level, Laptop laptop, string? controller = null)
    {
        var reader = new FirmwareReader(laptop, _ => { });
        var state = reader.ReadState();
        state = controller is null ? state : state with { ControllerVersion = controller };
        return (new FirmwareWriter(laptop, reader, new FirmwareWritePolicy(), _ => { }).SetKeyboardLight(level, state), laptop);
    }

    [Theory]
    [InlineData(0, 0x80)]
    [InlineData(1, 0x81)]
    [InlineData(2, 0x82)]
    public void A_level_is_one_write_to_D3(int level, byte value)
    {
        var (result, laptop) = Set(level, new Laptop());

        Assert.True(result.Applied);
        Assert.Equal((FirmwareMap.KeyboardLightAddress, value), Assert.Single(laptop.Writes));
        Assert.Equal(0xD3, FirmwareMap.KeyboardLightAddress);
    }

    [Fact]
    public void The_level_it_has_is_not_written_again()
    {
        var (result, laptop) = Set(3, new Laptop());
        Assert.True(result.Applied);
        Assert.Empty(laptop.Writes);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Other_levels_are_refused(int level)
    {
        var (result, laptop) = Set(level, new Laptop());
        Assert.False(result.Applied);
        Assert.Empty(laptop.Writes);
    }

    [Theory]
    [InlineData("01 00 00 C1 03 D0 00 00")] // not the known form
    [InlineData("01 00 00 C1 84 D0 00 00")]
    [InlineData("01 00 00 00 83 D0 00 00")] // the byte before is not a mode, so this is another reply
    public void Nothing_is_written_over_a_value_not_understood(string reply)
    {
        var (result, laptop) = Set(0, new Laptop(reply));
        Assert.False(result.Applied);
        Assert.Empty(laptop.Writes);
    }

    [Fact]
    public void Another_controller_is_refused()
    {
        var (result, laptop) = Set(0, new Laptop(), "15K1IMS1.120");
        Assert.False(result.Applied);
        Assert.Empty(laptop.Writes);
    }

    [Fact]
    public void A_write_that_does_not_stick_is_reported()
    {
        var (result, _) = Set(0, new Laptop(applies: false));
        Assert.False(result.Applied);
        Assert.Contains("0x83", result.Message);
    }

    [Fact]
    public void The_policy_allows_the_four_levels_only()
    {
        var state = new FirmwareReader(new Laptop(), _ => { }).ReadState();
        var allowed = Enumerable.Range(0, 256).Where(v => new FirmwareWritePolicy().EvaluateKeyboardLight(state, 0x83, (byte)v).Allowed);
        Assert.Equal([0x80, 0x81, 0x82, 0x83], allowed);
    }

    [Theory]
    [InlineData(true, false, 3, null, 0, 3)] // unplugged: off, and remembered
    [InlineData(true, false, 0, null, null, null)] // it was off already
    [InlineData(false, false, 3, null, null, null)] // not wanted
    [InlineData(true, true, 0, 3, 3, null)] // plugged in: back as it was
    [InlineData(true, true, 1, 3, null, null)] // switched on by hand meanwhile
    [InlineData(false, true, 0, 2, 2, null)] // turned off in the settings while on battery
    [InlineData(true, true, 0, null, null, null)] // off before the unplug, so it stays off
    public void Off_on_battery(bool wanted, bool pluggedIn, int level, int? back, int? set, int? keep) =>
        Assert.Equal((set, keep), KeyboardLight.OnPowerChange(wanted, pluggedIn, level, back));

    [Fact]
    public void Only_the_tray_app_may_change_it()
    {
        Assert.Contains(AgentProtocol.KeyboardLight, AgentProtocol.ReadCommands);
        Assert.Contains(AgentProtocol.KeyboardLightSet, AgentProtocol.ChangeCommands);
    }

    [Fact]
    public void Off_on_battery_is_off_until_asked_for()
    {
        Assert.False(PanelSettings.Parse(JsonSerializer.SerializeToElement(new { })).KeyboardLightOffOnBattery);
        Assert.True(PanelSettings.Parse(JsonSerializer.SerializeToElement(new { keyboardLight = new { offOnBattery = true } })).KeyboardLightOffOnBattery);
    }
}
