using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.FnKeys;

namespace ControlDeck.Core.Tests;

public class FnKeyMapTests
{
    // Every event recorded on the laptop on 2026-12-11 and 2026-12-12.
    [Theory]
    [InlineData(0x0022000Bu, FnKey.FnPressed)]
    [InlineData(0x00220019u, FnKey.MicMute)]
    [InlineData(0x0022001Du, FnKey.ModeKey)]
    [InlineData(0x00220957u, FnKey.Camera)]
    [InlineData(0x00220B57u, FnKey.Camera)]
    [InlineData(0x0022005Cu, FnKey.FnLock)]
    [InlineData(0x00220066u, FnKey.KeyboardBacklight)]
    [InlineData(0x00000043u, FnKey.TouchpadOn)]
    [InlineData(0x00000044u, FnKey.TouchpadOff)]
    [InlineData(0x00220004u, FnKey.Unknown)]
    [InlineData(0x0022006Fu, FnKey.Unknown)]
    public void Decodes_the_low_byte(uint raw, FnKey expected) =>
        Assert.Equal(expected, FnKeyMap.Decode(raw).Key);

    [Fact]
    public void Camera_state_comes_from_bit_1_of_the_second_byte()
    {
        Assert.False(FnKeyMap.Decode(0x00220957).On); // recorded when the camera went off
        Assert.True(FnKeyMap.Decode(0x00220B57).On);  // recorded when it came back
    }

    [Fact]
    public void Keys_without_a_state_carry_none()
    {
        Assert.Null(FnKeyMap.Decode(0x00220019).On);
        Assert.Null(FnKeyMap.Decode(0x0022005C).On);
    }

    [Theory]
    [InlineData(PerformanceMode.Highest, PerformanceMode.Middle)]
    [InlineData(PerformanceMode.Middle, PerformanceMode.LowPower)]
    [InlineData(PerformanceMode.LowPower, PerformanceMode.Highest)]
    [InlineData(PerformanceMode.Unknown, PerformanceMode.Middle)]
    public void Mode_key_steps_extreme_balanced_silent(PerformanceMode now, PerformanceMode next) =>
        Assert.Equal(next, FnKeyMap.NextMode(now));
}

public class FnKeyPlannerTests
{
    private static readonly FnKeySettings On = FnKeySettings.Default;
    private static FnKeyEvent Key(uint raw) => FnKeyMap.Decode(raw);

    [Fact]
    public void Without_msi_the_mic_and_mode_keys_are_handled()
    {
        Assert.Equal(FnAction.ToggleMic, FnKeyPlanner.Plan(Key(0x00220019), On, MsiPresence.None));
        Assert.Equal(FnAction.NextMode, FnKeyPlanner.Plan(Key(0x0022001D), On, MsiPresence.None));
    }

    [Fact]
    public void While_msi_runs_its_keys_are_left_to_it_so_the_mic_is_not_toggled_twice()
    {
        var msi = new MsiPresence(Broker: true, Center: true);
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x00220019), On, msi));
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x0022001D), On, msi));
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x00220957), On, msi));
    }

    [Fact]
    public void Broker_and_center_are_judged_separately()
    {
        var brokerOnly = new MsiPresence(Broker: true, Center: false);
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x00220019), On, brokerOnly));
        Assert.Equal(FnAction.NextMode, FnKeyPlanner.Plan(Key(0x0022001D), On, brokerOnly));
    }

    [Fact]
    public void Even_with_msi_acts_alongside_it()
    {
        var both = On with { EvenWithMsi = true };
        var msi = new MsiPresence(true, true);
        Assert.Equal(FnAction.ToggleMic, FnKeyPlanner.Plan(Key(0x00220019), both, msi));
        Assert.Equal(FnAction.NextMode, FnKeyPlanner.Plan(Key(0x0022001D), both, msi));
        Assert.Equal(FnAction.Show, FnKeyPlanner.Plan(Key(0x00220B57), both, msi));
    }

    [Theory]
    [InlineData(0x00220957u)]
    [InlineData(0x0022005Cu)]
    [InlineData(0x00220066u)]
    public void Firmware_keys_only_show_a_popup(uint raw)
    {
        Assert.Equal(FnAction.Show, FnKeyPlanner.Plan(Key(raw), On, MsiPresence.None));
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(raw), On with { Popups = false }, MsiPresence.None));
    }

    [Fact]
    public void Fn_on_its_own_and_unknown_codes_do_nothing()
    {
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x0022000B), On, MsiPresence.None));
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x00220004), On, MsiPresence.None));
    }

    [Fact]
    public void Switched_off_does_nothing_at_all()
    {
        var off = On with { Enabled = false, MuteLights = true };
        Assert.Equal(FnAction.None, FnKeyPlanner.Plan(Key(0x00220019), off, MsiPresence.None));
        Assert.False(FnKeyPlanner.ShowsPopup(off, MsiPresence.None));
        Assert.False(FnKeyPlanner.SyncsLights(off));
    }

    [Fact]
    public void Mute_lights_are_off_until_the_user_turns_them_on()
    {
        Assert.False(FnKeyPlanner.SyncsLights(FnKeySettings.Default));
        Assert.True(FnKeyPlanner.SyncsLights(On with { MuteLights = true }));
    }

    [Fact]
    public void Popups_say_what_happened()
    {
        Assert.Equal("Microphone off", FnPopups.Mic(muted: true).Title);
        Assert.Equal("Camera on", FnPopups.Camera(true).Title);
        Assert.Equal("Super Battery", FnPopups.Mode(PerformanceMode.LowPower).Title);
        Assert.Equal("Fn lock on", FnPopups.FnLock(true).Title);
        Assert.Equal("Fn lock", FnPopups.FnLock(null).Title);
    }

    [Theory]
    [InlineData(PerformanceMode.Highest, FnPopupIcon.ModeExtreme)]
    [InlineData(PerformanceMode.Middle, FnPopupIcon.ModeBalanced)]
    [InlineData(PerformanceMode.LowPower, FnPopupIcon.ModeSuperBattery)]
    public void Each_mode_has_its_own_icon(PerformanceMode mode, FnPopupIcon icon) =>
        Assert.Equal(icon, FnPopups.Mode(mode).Icon);

    [Theory]
    [InlineData(FnPopupIcon.MicOff, "mic-off.png")]
    [InlineData(FnPopupIcon.ModeExtreme, "mode-extreme.png")]
    [InlineData(FnPopupIcon.FnLockOn, "fn-lock-on.png")]
    [InlineData(FnPopupIcon.CapsLockOff, "caps-lock-off.png")]
    public void Picture_file_names_are_kebab_case(FnPopupIcon icon, string file) =>
        Assert.Equal(file, FnPopups.FileName(icon));

    [Fact]
    public void Off_states_have_their_own_icons()
    {
        Assert.Equal(FnPopupIcon.MicOff, FnPopups.Mic(muted: true).Icon);
        Assert.Equal(FnPopupIcon.CameraOff, FnPopups.Camera(false).Icon);
        Assert.Equal(FnPopupIcon.TouchpadOff, FnPopups.Touchpad(false).Icon);
        Assert.Equal(FnPopupIcon.FnLockOff, FnPopups.FnLock(false).Icon);
        Assert.Equal(FnPopupIcon.CapsLockOff, FnPopups.CapsLock(false).Icon);
    }
}

public class FnKeySettingsTests
{
    private static FnKeySettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return FnKeySettings.Parse(document.RootElement);
    }

    [Fact]
    public void Missing_section_means_the_defaults()
    {
        var settings = Parse("{}");
        Assert.Equal(FnKeySettings.Default, settings);
        Assert.True(settings.Enabled);
        Assert.False(settings.MuteLights);
        Assert.False(settings.EvenWithMsi);
    }

    [Fact]
    public void Reads_each_flag_and_the_power_mode_pairing()
    {
        var settings = Parse("""{"pairWindowsPowerMode":false,"fnKeys":{"enabled":false,"popups":false,"muteLights":true,"evenWithMsi":true,"ownPictures":true}}""");
        Assert.Equal(new FnKeySettings(false, false, true, true, false, OwnPictures: true), settings);
    }

    [Fact]
    public void Damaged_values_fall_back_one_by_one()
    {
        var settings = Parse("""{"fnKeys":{"enabled":"yes","muteLights":1,"popups":false}}""");
        Assert.True(settings.Enabled);
        Assert.False(settings.MuteLights);
        Assert.False(settings.Popups);
    }
}

public class MuteLightTests
{
    private static RecordedTransport Keyboard(string d9 = "01 1D", string mic = "01 48", string speaker = "01 00") =>
        RecordedTransport.Extreme()
            .With("Get_Data", 0xD9, d9)
            .With("Get_Data", 0x2C, mic)
            .With("Get_Data", 0x2D, speaker);

    private static FirmwareWriter Writer(WritableTransport transport) =>
        new(transport, new FirmwareReader(transport, _ => { }), new FirmwareWritePolicy(), _ => { });

    private static FirmwareState State(RecordedTransport transport) =>
        new FirmwareReader(transport, _ => { }).ReadState();

    [Fact]
    public void Reads_fn_lock_msi_flag_and_both_lights()
    {
        var registers = new FirmwareReader(Keyboard(d9: "01 03", mic: "01 4A", speaker: "01 02"), _ => { }).ReadKeyRegisters();

        Assert.True(registers.SoftwarePresent);
        Assert.False(registers.FnLock); // bit 1 set means Fn lock off, as MSI reads it
        Assert.True(registers.MicLight);
        Assert.True(registers.SpeakerLight);
    }

    [Fact]
    public void Lighting_the_mic_changes_only_bit_1_of_2C()
    {
        var recorded = Keyboard(mic: "01 48");
        var transport = new WritableTransport(recorded);

        var result = Writer(transport).SetMuteLight(MuteLight.Mic, true, State(recorded));

        Assert.True(result.Applied);
        var write = Assert.Single(transport.Writes);
        Assert.Equal(0x2C, write[0]);
        Assert.Equal(0x4A, write[1]);
        Assert.All(write.Skip(2), b => Assert.Equal(0, b));
    }

    [Fact]
    public void Clearing_the_speaker_light_writes_2D()
    {
        var recorded = Keyboard(speaker: "01 06");
        var transport = new WritableTransport(recorded);

        var result = Writer(transport).SetMuteLight(MuteLight.Speaker, false, State(recorded));

        Assert.True(result.Applied);
        var write = Assert.Single(transport.Writes);
        Assert.Equal((0x2D, 0x04), (write[0], write[1]));
    }

    [Fact]
    public void A_light_already_right_is_not_written()
    {
        var recorded = Keyboard(mic: "01 4A");
        var transport = new WritableTransport(recorded);

        var result = Writer(transport).SetMuteLight(MuteLight.Mic, true, State(recorded));

        Assert.True(result.Applied);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public void A_write_that_does_not_stick_is_reported()
    {
        var recorded = Keyboard(mic: "01 48");
        var transport = new WritableTransport(recorded, applies: false);

        var result = Writer(transport).SetMuteLight(MuteLight.Mic, true, State(recorded));

        Assert.False(result.Applied);
        Assert.Contains("0x48", result.Message);
    }

    [Fact]
    public void Another_controller_is_refused()
    {
        var recorded = Keyboard();
        var state = State(recorded) with { ControllerVersion = "15K1IMS1.120" };
        var transport = new WritableTransport(recorded);

        var result = Writer(transport).SetMuteLight(MuteLight.Mic, true, state);

        Assert.False(result.Applied);
        Assert.Empty(transport.Writes);
    }

    [Theory]
    [InlineData(0x48, 0x4A, true)]
    [InlineData(0x4A, 0x48, true)]
    [InlineData(0x48, 0x40, false)] // bit 3, the backlight auto-off flag
    [InlineData(0x48, 0x4B, false)]
    public void Policy_lets_only_bit_1_change(byte now, byte value, bool allowed)
    {
        var state = State(Keyboard());
        Assert.Equal(allowed, new FirmwareWritePolicy().EvaluateMuteLight(state, MuteLight.Mic, now, value).Allowed);
    }
}

public class KeptSettingsTests
{
    private static FirmwareState Now(string shift = "01 C4", string charge = "01 E4") =>
        new FirmwareReader(RecordedTransport.Extreme().With("Get_Data", 0xD2, shift).With("Get_Data", 0xD7, charge), _ => { }).ReadState();

    [Fact]
    public void Nothing_kept_means_nothing_to_write() =>
        Assert.True(ReapplyPlan.For(Now(), KeptSettings.Empty).IsEmpty);

    [Fact]
    public void A_mode_msi_or_the_firmware_changed_is_put_back()
    {
        var plan = ReapplyPlan.For(Now(shift: "01 C4"), new KeptSettings("low-power", false, null));

        Assert.Equal(PerformanceMode.LowPower, plan.Mode);
        Assert.False(plan.PairWindowsPowerMode);
        Assert.Null(plan.ChargeLimit);
    }

    [Fact]
    public void Values_already_in_place_are_not_written_again() =>
        Assert.True(ReapplyPlan.For(Now(shift: "01 C2", charge: "01 D0"), new KeptSettings("low-power", true, 80)).IsEmpty);

    [Fact]
    public void A_charge_limit_that_slipped_is_put_back() =>
        Assert.Equal(80, ReapplyPlan.For(Now(charge: "01 E4"), new KeptSettings(null, true, 80)).ChargeLimit);

    [Fact]
    public void Unknown_saved_values_are_ignored() =>
        Assert.True(ReapplyPlan.For(Now(), new KeptSettings("turbo", true, 55)).IsEmpty);

    [Fact]
    public void Only_the_choices_are_saved()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(
            new KeptSettings("highest", true, 80), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        Assert.Equal("{\"mode\":\"highest\",\"pairWindowsPowerMode\":true,\"chargeLimit\":80,\"fanCurve\":null,\"fanTables\":null,\"coolerBoost\":false}", json);
    }
}

public class KeptChoicesTests
{
    private sealed class MemoryFile(KeptSettings start) : IKeptSettingsFile
    {
        public KeptSettings Saved { get; private set; } = start;

        public KeptSettings Load() => Saved;

        public void Save(KeptSettings settings) => Saved = settings;
    }

    private static FirmwareState Firmware(string shift) =>
        new FirmwareReader(RecordedTransport.Extreme().With("Get_Data", 0xD2, shift), _ => { }).ReadState();

    private static readonly FirmwareState ShowsExtreme = Firmware("01 C4");
    private static readonly FirmwareState ShowsSuperBattery = Firmware("01 C2");

    private static FirmwareWriteResult Took(FirmwareState? state = null) => new(true, "done", state);

    private static FirmwareWriteResult Failed() => new(false, "not set", null);

    [Fact]
    public void A_put_back_just_after_the_write_leaves_the_new_mode_alone()
    {
        // Just after wake: the user picks Super Battery (or presses Fn+F7) while Extreme is kept.
        // The put-back runs once the write has landed but before the command returns.
        var kept = new KeptChoices(new MemoryFile(new KeptSettings("highest", true, null)));
        ReapplyPlan? during = null;

        kept.ChangeMode(PerformanceMode.LowPower, true, () =>
        {
            during = kept.PlanReapply(ShowsSuperBattery);
            return Took(ShowsSuperBattery);
        });

        Assert.NotNull(during);
        Assert.True(during!.IsEmpty); // before the fix this wrote Extreme back
        Assert.True(kept.PlanReapply(ShowsSuperBattery).IsEmpty);
    }

    [Fact]
    public void A_put_back_before_the_write_lands_writes_the_new_choice_not_the_old()
    {
        var kept = new KeptChoices(new MemoryFile(new KeptSettings("highest", true, null)));
        ReapplyPlan? during = null;

        kept.ChangeMode(PerformanceMode.LowPower, false, () =>
        {
            during = kept.PlanReapply(ShowsExtreme);
            return Took(ShowsSuperBattery);
        });

        Assert.Equal(PerformanceMode.LowPower, during!.Mode);
        Assert.False(during.PairWindowsPowerMode);
    }

    [Fact]
    public void A_write_that_did_not_take_restores_the_earlier_choice()
    {
        var file = new MemoryFile(new KeptSettings("highest", true, 80));
        var kept = new KeptChoices(file);

        var result = kept.ChangeMode(PerformanceMode.LowPower, false, Failed);

        Assert.False(result.Applied);
        Assert.Equal(new KeptSettings("highest", true, 80), kept.Current);
        Assert.Equal(new KeptSettings("highest", true, 80), file.Saved);
    }

    [Fact]
    public void A_failed_write_does_not_undo_a_newer_change()
    {
        var kept = new KeptChoices(new MemoryFile(new KeptSettings("highest", true, null)));

        kept.ChangeMode(PerformanceMode.LowPower, true, () =>
        {
            kept.ChangeMode(PerformanceMode.Middle, true, () => Took());
            return Failed();
        });

        Assert.Equal(PerformanceMode.Middle, kept.Current.KeptMode);
    }

    [Fact]
    public void The_charge_limit_is_kept_before_it_is_written()
    {
        var file = new MemoryFile(KeptSettings.Empty);
        var kept = new KeptChoices(file);
        int? savedDuringWrite = null;

        kept.ChangeChargeLimit(80, () =>
        {
            savedDuringWrite = file.Saved.ChargeLimit;
            return Took();
        });

        Assert.Equal(80, savedDuringWrite);
        Assert.Equal(80, kept.Current.ChargeLimit);
    }
}
