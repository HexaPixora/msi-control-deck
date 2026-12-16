using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Ipc;

namespace ControlDeck.Core.Tests;

/// <summary>
/// A controller that holds a fan table and 0xD4 and applies writes to them.
/// The starting table is the reply read on the real laptop on 2026-12-12.
/// </summary>
internal sealed class FanController : IFirmwareTransport
{
    public const string FactoryReply = "01 3C 26 28 2D 36 3C 44 4E";

    private readonly RecordedTransport _inner = RecordedTransport.Extreme();
    private byte[] _table;

    public FanController(string table = FactoryReply, byte fanMode = 0x0D)
    {
        _table = Bytes(table);
        _inner.With("Get_Data", FirmwareMap.FanModeAddress, $"01 {fanMode:X2}");
    }

    /// <summary>Only the writes, in order, as "Set_Fan 45,50,..." or "D4=8D".</summary>
    public List<string> Log { get; } = [];

    public List<byte[]> TableWrites { get; } = [];

    /// <summary>Called for each write with its log line: true lets the controller apply it, false makes it ignore it.</summary>
    public Func<string, bool> Applies { get; init; } = _ => true;

    /// <summary>The shift mode register moves 0xD4 to this, as a mode change on some firmwares does.</summary>
    public byte? ModeChangeResetsFanModeTo { get; init; }

    public int[] Speeds => [.. _table.Skip(2).Take(6).Select(b => (int)b)];

    public byte FanMode => Invoke("Get_Data", Package(FirmwareMap.FanModeAddress))[1];

    public FanController With(string method, byte sub, string hex)
    {
        _inner.With(method, sub, hex);
        return this;
    }

    public byte[] Invoke(string method, byte[] package)
    {
        switch (method)
        {
            case "Get_Fan" when package[0] == 1:
                return [.. _table];

            case "Set_Fan":
                TableWrites.Add([.. package]);
                if (Record($"Set_Fan {FanCurve.Format(package.Skip(2).Take(6).Select(b => (int)b))}"))
                {
                    _table = [1, .. package.Skip(1)];
                }

                return Package(1);

            case "Set_Data":
                if (Record($"{package[0]:X2}={package[1]:X2}"))
                {
                    _inner.With("Get_Data", package[0], $"01 {package[1]:X2}");
                    if (package[0] == FirmwareMap.ShiftModeAddress && ModeChangeResetsFanModeTo is { } reset)
                    {
                        _inner.With("Get_Data", FirmwareMap.FanModeAddress, $"01 {reset:X2}");
                    }
                }

                return Package(1);

            default:
                return _inner.Invoke(method, package);
        }
    }

    private bool Record(string line)
    {
        Log.Add(line);
        return Applies(line);
    }

    private static byte[] Package(byte first)
    {
        var package = new byte[FirmwareMap.PackageSize];
        package[0] = first;
        return package;
    }

    public static byte[] Bytes(string hex)
    {
        var bytes = new byte[FirmwareMap.PackageSize];
        var parts = hex.Split(' ');
        for (var i = 0; i < parts.Length; i++)
        {
            bytes[i] = Convert.ToByte(parts[i], 16);
        }

        return bytes;
    }
}

public class FanCurveTests
{
    private static readonly int[] Cooler = [45, 50, 58, 68, 76, 85];
    private const string CoolerText = "45,50,58,68,76,85";
    private const string CoolerReply = "01 3C 2D 32 3A 44 4C 55 4E";
    private const string FactoryText = "38,40,45,54,60,68";

    private static FirmwareWriter Writer(IFirmwareTransport transport) =>
        new(transport, new FirmwareReader(transport, _ => { }), new FirmwareWritePolicy(), _ => { });

    private static FirmwareState State(IFirmwareTransport transport) => new FirmwareReader(transport, _ => { }).ReadState();

    // The rules for the six speeds

    [Theory]
    [InlineData(FactoryText)]
    [InlineData(CoolerText)]
    [InlineData("100,100,100,100,100,100")]
    public void Speeds_from_factory_to_100_that_never_fall_are_allowed(string text) =>
        Assert.Equal(text, FanCurve.Format(FanCurve.Parse(text)!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("off")]
    [InlineData("45,50,58,68,76")] // five
    [InlineData("45,50,58,68,76,85,90")] // seven
    [InlineData("37,40,45,54,60,68")] // first step below factory
    [InlineData("38,40,45,54,60,67")] // last step below factory
    [InlineData("38,40,45,54,60,101")]
    [InlineData("38,40,45,54,60,150")] // MSI's slider maximum
    [InlineData("60,50,58,68,76,85")] // falls
    [InlineData("45,50,58,68,76,-85")]
    [InlineData("45, 50,58,68,76,85")]
    [InlineData("0x2D,50,58,68,76,85")]
    [InlineData("45,50,58,68,76,4294967381")] // 85 once cut to a byte
    public void Any_other_speeds_are_refused(string? text) => Assert.Null(FanCurve.Parse(text));

    // The write policy

    private readonly FirmwareWritePolicy _policy = new();
    private readonly FanTable _factory = new(FanController.Bytes(FanController.FactoryReply));

    [Fact]
    public void The_package_is_the_table_just_read_with_only_the_six_speeds_changed()
    {
        var package = _factory.PackageFor(Cooler);

        Assert.Equal(FanController.Bytes("01 3C 2D 32 3A 44 4C 55 4E"), package);
        Assert.True(_policy.EvaluateFanTable(State(new FanController()), _factory, package).Allowed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(31)]
    public void A_package_that_changes_any_other_byte_is_denied(int index)
    {
        var package = _factory.PackageFor(Cooler);
        package[index]++;

        Assert.False(_policy.EvaluateFanTable(State(new FanController()), _factory, package).Allowed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)] // the GPU table
    public void Only_the_cpu_table_may_be_written(byte table)
    {
        var package = _factory.PackageFor(Cooler);
        package[0] = table;

        Assert.False(_policy.EvaluateFanTable(State(new FanController()), _factory, package).Allowed);
    }

    [Theory]
    [InlineData("01 3C 25 28 2D 36 3C 44 4E")] // 37% where the factory has 38%
    [InlineData("01 3C 26 28 2D 36 3C 65 4E")] // 101%
    [InlineData("01 3C 32 28 2D 36 3C 44 4E")] // falls after the first step
    public void Speeds_outside_the_rules_are_denied_at_the_last_gate_too(string package) =>
        Assert.False(_policy.EvaluateFanTable(State(new FanController()), _factory, FanController.Bytes(package)).Allowed);

    [Fact]
    public void An_unverified_controller_is_denied()
    {
        var other = new FanController().With("Get_EC", 0x00, "01 00 31 35 4B 31 49 4D 53 31 2E 39 39 39");

        Assert.False(_policy.EvaluateFanTable(State(other), _factory, _factory.PackageFor(Cooler)).Allowed);
        Assert.False(Writer(other).SetFanCurve(Cooler, []).Write.Applied);
        Assert.False(Writer(other).SetFanAutomatic().Write.Applied);
        Assert.Empty(other.Log);
    }

    [Theory]
    [InlineData(0x0D, 0x8D, true)]
    [InlineData(0x8D, 0x0D, true)]
    [InlineData(0x1D, 0x9D, false)]
    [InlineData(0x1D, 0x8D, false)]
    [InlineData(0x9D, 0x0D, false)]
    [InlineData(0x0D, 0x1D, false)]
    public void The_fan_mode_may_only_flip_bit_seven_of_0D(byte now, byte value, bool allowed) =>
        Assert.Equal(allowed, _policy.Evaluate(State(new FanController(fanMode: now)), FirmwareMap.FanModeAddress, value).Allowed);

    // Turning it on

    [Fact]
    public void Turning_on_writes_the_speeds_and_then_the_fan_mode()
    {
        var controller = new FanController();

        var result = Writer(controller).SetFanCurve(Cooler, []);

        Assert.Equal(FanCurveOutcome.CurveOn, result.Outcome);
        Assert.True(result.Write.Applied);
        Assert.Equal([$"Set_Fan {CoolerText}", "D4=8D"], controller.Log);
        Assert.Equal(FanController.Bytes(CoolerReply), Assert.Single(controller.TableWrites));
        Assert.Equal(FanMode.Advanced, result.Write.State!.FanMode);
    }

    [Fact]
    public void Changing_a_running_curve_writes_the_speeds_only()
    {
        var controller = new FanController(CoolerReply, 0x8D);

        var result = Writer(controller).SetFanCurve([60, 68, 76, 85, 92, 100], [CoolerText]);

        Assert.Equal(FanCurveOutcome.CurveOn, result.Outcome);
        Assert.Equal(["Set_Fan 60,68,76,85,92,100"], controller.Log);
    }

    [Fact]
    public void A_curve_already_in_place_is_not_written_again()
    {
        var controller = new FanController(CoolerReply, 0x8D);

        Assert.Equal(FanCurveOutcome.CurveOn, Writer(controller).SetFanCurve(Cooler, [CoolerText]).Outcome);
        Assert.Empty(controller.Log);
    }

    [Fact]
    public void A_table_nobody_here_wrote_is_left_alone()
    {
        var controller = new FanController("01 3C 2D 32 3A 44 4C 64 4E");

        var result = Writer(controller).SetFanCurve(Cooler, [CoolerText]);

        Assert.Equal(FanCurveOutcome.Unchanged, result.Outcome);
        Assert.Contains("45,50,58,68,76,100", result.Write.Message);
        Assert.Empty(controller.Log);
    }

    [Fact]
    public void An_unexpected_fan_mode_stops_it_before_the_speeds_are_written()
    {
        var controller = new FanController(fanMode: 0x1D);

        Assert.Equal(FanCurveOutcome.Unchanged, Writer(controller).SetFanCurve(Cooler, []).Outcome);
        Assert.Empty(controller.Log);
    }

    [Fact]
    public void Speeds_below_factory_never_reach_the_controller()
    {
        var controller = new FanController();

        Assert.Equal(FanCurveOutcome.Unchanged, Writer(controller).SetFanCurve([30, 40, 45, 54, 60, 68], []).Outcome);
        Assert.Empty(controller.Log);
    }

    // When a step fails

    [Fact]
    public void Speeds_the_controller_ignores_end_on_automatic()
    {
        var controller = new FanController { Applies = line => line != $"Set_Fan {CoolerText}" };

        var result = Writer(controller).SetFanCurve(Cooler, []);

        Assert.Equal(FanCurveOutcome.Automatic, result.Outcome);
        Assert.False(result.Write.Applied);
        Assert.Contains("back on factory speeds", result.Write.Message);
        Assert.Equal([$"Set_Fan {CoolerText}"], controller.Log); // the factory table never left
    }

    [Fact]
    public void A_fan_mode_that_does_not_take_puts_the_factory_speeds_back()
    {
        var controller = new FanController { Applies = line => line != "D4=8D" };

        var result = Writer(controller).SetFanCurve(Cooler, []);

        Assert.Equal(FanCurveOutcome.Automatic, result.Outcome);
        Assert.Equal([$"Set_Fan {CoolerText}", "D4=8D", $"Set_Fan {FactoryText}"], controller.Log);
        Assert.Equal(FanCurve.Factory, controller.Speeds);
        Assert.Equal(0x0D, controller.FanMode);
    }

    [Fact]
    public void A_call_that_throws_midway_puts_everything_back()
    {
        var thrown = false;
        var controller = new FanController
        {
            Applies = line => line == "D4=8D" && !thrown ? throw Throwing(ref thrown) : true,
        };

        var result = Writer(controller).SetFanCurve(Cooler, []);

        Assert.Equal(FanCurveOutcome.Automatic, result.Outcome);
        Assert.Contains("channel lost", result.Write.Message);
        Assert.Equal(FanCurve.Factory, controller.Speeds);
        Assert.Equal(0x0D, controller.FanMode);
    }

    private static FirmwareException Throwing(ref bool thrown)
    {
        thrown = true;
        return new FirmwareException("channel lost.");
    }

    [Fact]
    public void A_running_curve_that_fails_to_change_goes_back_to_factory_first_then_automatic()
    {
        var controller = new FanController(CoolerReply, 0x8D) { Applies = line => !line.Contains("100") };

        var result = Writer(controller).SetFanCurve([60, 68, 76, 85, 92, 100], [CoolerText]);

        Assert.Equal(FanCurveOutcome.Automatic, result.Outcome);
        Assert.Equal(["Set_Fan 60,68,76,85,92,100", $"Set_Fan {FactoryText}", "D4=0D"], controller.Log);
    }

    [Fact]
    public void A_way_back_that_fails_is_said_out_loud()
    {
        var controller = new FanController { Applies = line => line == $"Set_Fan {CoolerText}" };

        var result = Writer(controller).SetFanCurve(Cooler, []);

        Assert.Equal(FanCurveOutcome.Unconfirmed, result.Outcome);
        Assert.Contains("did not finish", result.Write.Message);
    }

    // Back to automatic

    [Fact]
    public void Automatic_restores_the_factory_speeds_before_the_fan_mode()
    {
        var controller = new FanController(CoolerReply, 0x8D);

        var result = Writer(controller).SetFanAutomatic();

        Assert.Equal(FanCurveOutcome.Automatic, result.Outcome);
        Assert.Equal([$"Set_Fan {FactoryText}", "D4=0D"], controller.Log);
        Assert.Equal(FanController.Bytes(FanController.FactoryReply), Assert.Single(controller.TableWrites));
        Assert.Equal(FanMode.Auto, result.Write.State!.FanMode);
    }

    [Fact]
    public void Automatic_still_turns_the_curve_off_when_the_factory_speeds_do_not_take()
    {
        var controller = new FanController(CoolerReply, 0x8D) { Applies = line => line.StartsWith("D4", StringComparison.Ordinal) };

        var result = Writer(controller).SetFanAutomatic();

        Assert.Equal(FanCurveOutcome.Unconfirmed, result.Outcome);
        Assert.Equal(0x0D, controller.FanMode);
    }

    [Fact]
    public void Automatic_already_in_place_writes_nothing()
    {
        var controller = new FanController();

        Assert.True(Writer(controller).SetFanAutomatic().Write.Applied);
        Assert.Empty(controller.Log);
    }

    // With the modes

    private static readonly KeptSettings KeptCooler = KeptSettings.Empty.WithFanCurve(CoolerText);

    [Fact]
    public void A_mode_change_that_resets_the_fan_mode_gets_the_curve_back()
    {
        var controller = new FanController(CoolerReply, 0x8D) { ModeChangeResetsFanModeTo = 0x0D };

        var result = Writer(controller).SetPerformanceMode(PerformanceMode.LowPower, KeptCooler);

        Assert.True(result.Applied);
        Assert.Equal(["D2=C2", "D4=8D"], controller.Log);
        Assert.Equal(PerformanceMode.LowPower, result.State!.PerformanceMode);
        Assert.Equal(FanMode.Advanced, result.State.FanMode);
    }

    [Fact]
    public void A_mode_change_leaves_a_surviving_curve_and_an_automatic_fan_alone()
    {
        var curve = new FanController(CoolerReply, 0x8D);
        var automatic = new FanController();

        Writer(curve).SetPerformanceMode(PerformanceMode.LowPower, KeptCooler);
        Writer(automatic).SetPerformanceMode(PerformanceMode.LowPower, KeptCooler with { FanCurve = null });

        Assert.Equal(["D2=C2"], curve.Log);
        Assert.Equal(["D2=C2"], automatic.Log);
    }

    [Fact]
    public void A_mode_change_counts_even_when_the_curve_cannot_be_put_back()
    {
        var controller = new FanController { ModeChangeResetsFanModeTo = 0x1D };

        var result = Writer(controller).SetPerformanceMode(PerformanceMode.LowPower, KeptCooler);

        Assert.True(result.Applied);
        Assert.Contains("The fan curve was not changed", result.Message);
    }

    // Kept for the next start and wake

    private sealed class MemoryFile(KeptSettings start) : IKeptSettingsFile
    {
        public KeptSettings Saved { get; private set; } = start;

        public KeptSettings Load() => Saved;

        public void Save(KeptSettings settings) => Saved = settings;
    }

    private static FanCurveResult Ended(FanCurveOutcome outcome) =>
        new(outcome, new FirmwareWriteResult(outcome == FanCurveOutcome.CurveOn, "", null));

    [Fact]
    public void A_curve_that_is_on_is_part_of_the_put_back_and_automatic_is_not()
    {
        var now = State(new FanController());

        Assert.Equal(Cooler, ReapplyPlan.For(now, KeptCooler).FanCurve);
        Assert.False(ReapplyPlan.For(now, KeptCooler).IsEmpty);
        Assert.True(ReapplyPlan.For(now, KeptCooler with { FanCurve = null }).IsEmpty);
        Assert.True(ReapplyPlan.For(now, KeptSettings.Empty with { FanCurve = "10,10,10,10,10,10" }).IsEmpty);
    }

    [Fact]
    public void The_curve_is_recorded_as_ours_before_it_is_written()
    {
        var file = new MemoryFile(KeptSettings.Empty);
        KeptSettings? during = null;

        new KeptChoices(file).ChangeFanCurve(Cooler, _ =>
        {
            during = file.Saved;
            return Ended(FanCurveOutcome.CurveOn);
        });

        Assert.Equal(CoolerText, during!.FanCurve);
        Assert.Equal([CoolerText], during.KnownFanTables);
        Assert.Equal(during, file.Saved);
    }

    [Fact]
    public void A_refused_curve_is_not_claimed_as_ours_and_the_running_one_stays_kept()
    {
        var kept = new KeptChoices(new MemoryFile(KeptCooler));
        IReadOnlyList<string>? known = null;

        kept.ChangeFanCurve([60, 68, 76, 85, 92, 100], tables =>
        {
            known = tables;
            return Ended(FanCurveOutcome.Unchanged);
        });

        Assert.Equal([CoolerText], known); // what the writer checks the live table against
        Assert.Equal(KeptCooler, kept.Current);
    }

    [Theory]
    [InlineData(FanCurveOutcome.Automatic)]
    [InlineData(FanCurveOutcome.Unconfirmed)]
    public void A_curve_that_was_rolled_back_is_not_put_back_later(FanCurveOutcome outcome)
    {
        var kept = new KeptChoices(new MemoryFile(KeptCooler));

        kept.ChangeFanCurve([60, 68, 76, 85, 92, 100], _ => Ended(outcome));

        Assert.Null(kept.Current.FanCurve);
        Assert.Equal(2, kept.Current.KnownFanTables.Count); // either may still be in the controller
    }

    [Theory]
    [InlineData(FanCurveOutcome.Automatic)]
    [InlineData(FanCurveOutcome.Unchanged)]
    [InlineData(FanCurveOutcome.Unconfirmed)]
    public void Turned_off_stays_off_whatever_the_controller_said(FanCurveOutcome outcome)
    {
        var kept = new KeptChoices(new MemoryFile(KeptCooler));

        kept.ChangeFanCurve(null, _ => Ended(outcome));

        Assert.Null(kept.Current.FanCurve);
        Assert.Equal([CoolerText], kept.Current.KnownFanTables);
    }

    [Fact]
    public void A_failed_mode_change_does_not_undo_a_curve_chosen_meanwhile()
    {
        var kept = new KeptChoices(new MemoryFile(new KeptSettings("highest", true, 80)));

        kept.ChangeMode(PerformanceMode.LowPower, true, () =>
        {
            kept.ChangeFanCurve(Cooler, _ => Ended(FanCurveOutcome.CurveOn));
            return new FirmwareWriteResult(false, "not set", null);
        });

        Assert.Equal("highest", kept.Current.Mode);
        Assert.Equal(CoolerText, kept.Current.FanCurve);
    }

    [Fact]
    public void Only_the_last_four_tables_are_remembered()
    {
        var kept = KeptSettings.Empty;
        for (var top = 90; top < 96; top++)
        {
            kept = kept.WithFanCurve($"45,50,58,68,76,{top}");
        }

        Assert.Equal(4, kept.KnownFanTables.Count);
        Assert.Equal("45,50,58,68,76,95", kept.KnownFanTables[0]);
    }

    [Fact]
    public void A_settings_file_from_before_the_curve_still_loads()
    {
        var old = JsonSerializer.Deserialize<KeptSettings>(
            "{\"mode\":\"low-power\",\"pairWindowsPowerMode\":true,\"chargeLimit\":80}", new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(new KeptSettings("low-power", true, 80), old);
    }

    [Fact]
    public void A_settings_file_with_a_curve_loads_as_it_was_saved()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        Assert.Equal(KeptCooler, JsonSerializer.Deserialize<KeptSettings>(JsonSerializer.Serialize(KeptCooler, json), json));
    }

    // What the panel is told

    [Theory]
    [InlineData(FanController.FactoryReply, "factory")]
    [InlineData(CoolerReply, "control-deck")]
    [InlineData("01 3C 2D 32 3A 44 4C 64 4E", "unknown")]
    public void The_status_says_whose_table_is_live(string reply, string owner) =>
        Assert.Equal(owner, FanCurveStatus.For(new FanTable(FanController.Bytes(reply)), 0x8D, KeptCooler).Table);

    [Fact]
    public void Reading_is_open_and_setting_is_for_the_tray_app_only()
    {
        Assert.Contains(AgentProtocol.FanCurve, AgentProtocol.ReadCommands);
        Assert.Contains(AgentProtocol.FanCurveSet, AgentProtocol.ChangeCommands);
        Assert.DoesNotContain(AgentProtocol.FanCurveSet, AgentProtocol.ReadCommands);
    }

    [Theory]
    [InlineData(20, 0)]
    [InlineData(50, 0)]
    [InlineData(59, 0)]
    [InlineData(60, 1)]
    [InlineData(99, 2)]
    public void The_step_in_use_is_the_last_one_reached(int celsius, int step) =>
        Assert.Equal(step, FanCurveDraft.StepAt([50, 60, 70], celsius));
}
