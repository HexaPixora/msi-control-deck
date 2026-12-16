using System.Text.Json;
using ControlDeck.Core.Device;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

/// <summary>What the native window saves, offers and says on its pages.</summary>
public class PanelWordsTests
{
    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static string Title(string game) => Path.GetFileNameWithoutExtension(game);

    private static LagReport Report(params LagFinding[] findings) => new(
        "far.exe", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 1830, 900, false,
        new CpuSummary(0, 0, 0, null, null, null, null, true), new GpuSummary(0, 0, 0, null, null, null, null, null, true), new MemorySummary(0, 0, 0, null, null, 0),
        [new WorstMinute(11, DateTimeOffset.UnixEpoch, 0.94, "cpu", null, null), new WorstMinute(2, DateTimeOffset.UnixEpoch, 0.1, "other", null, null)],
        [new ProcessUse("Chat", 4.25), new ProcessUse("Sync", 1)],
        findings);

    private static LagStatus Lag(bool recording = false, string? mode = null, string? game = null, LagReport? current = null, LagReport? last = null, params string[] games) =>
        new(recording, mode, game, null, 0, games, current, last, null);

    private static FanCurveStatus Curve(bool on = false, int[]? live = null, int[]? saved = null, string? table = "factory", bool available = true) =>
        new(available, null, FanCurve.Temperatures, FanCurve.Factory, FanCurve.MaxSpeed, live ?? [.. FanCurve.Factory], on, saved, table);

    private static DriveReport Drive(int? celsius = null, int? wear = null, ulong? hours = null, ulong? read = null, ulong? write = null) =>
        new("Sample SSD", 512_110_190_592, "NVMe", "SSD", "Healthy", null, true, celsius, 70, wear, hours, read, write, [], [], default, null);

    [Fact]
    public void Saving_one_setting_keeps_everything_else()
    {
        var text = SettingsEdit.Set(Json("""{"theme":"dark","later":{"a":[1,2]},"gameMode":{"enabled":true,"own":"ü"}}"""), false, "gameMode", "enabled");
        Assert.Equal("""{"theme":"dark","later":{"a":[1,2]},"gameMode":{"enabled":false,"own":"ü"}}""", text);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"fnKeys":7}""")]
    public void Saving_repairs_a_damaged_file(string before) =>
        Assert.Equal("""{"fnKeys":{"enabled":true}}""", SettingsEdit.Set(Json(before), true, "fnKeys", "enabled"));

    [Fact]
    public void Profiles_are_added_and_removed_by_id()
    {
        var added = SettingsEdit.AddProfile(Json("""{"profiles":[5,{"id":"a"}]}"""), new GameProfile("b", "Night", "low-power", "off", null));
        Assert.Equal("""{"profiles":[5,{"id":"a"},{"id":"b","name":"Night","mode":"low-power","cooling":"off","cpu":null}]}""", added);
        Assert.Equal("""{"profiles":[5,{"id":"a"}]}""", SettingsEdit.RemoveProfile(Json(added), "b"));
        Assert.Equal("{}", SettingsEdit.RemoveProfile(Json("{}"), "b"));
    }

    [Fact]
    public void Apps_to_close_are_saved_in_the_shape_game_mode_reads()
    {
        var text = SettingsEdit.SetCloseApps(Json("{}"), [new CloseAppEntry("c:\\chat.exe", "Chat")]);
        Assert.Equal("""{"gameMode":{"closeApps":[{"key":"c:\\chat.exe","name":"Chat"}]}}""", text);
    }

    [Fact]
    public void Moving_a_fan_step_takes_its_neighbours_along()
    {
        Assert.Equal([38, 40, 80, 80, 80, 80], FanCurveDraft.Move(FanCurve.Factory, 2, 80, FanCurve.Factory, 100));
        Assert.Equal([50, 50, 50, 85, 92, 100], FanCurveDraft.Move([60, 68, 76, 85, 92, 100], 2, 50, FanCurve.Factory, 100));
    }

    [Fact]
    public void A_moved_curve_is_always_one_the_service_accepts()
    {
        foreach (var (_, preset) in FanCurveDraft.Presets)
        {
            for (var step = 0; step < preset.Length; step++)
            {
                for (var speed = -5; speed <= 110; speed += 5)
                {
                    var moved = FanCurveDraft.Move(preset, step, speed, FanCurve.Factory, FanCurve.MaxSpeed);
                    Assert.Equal(moved.Order(), moved);
                    Assert.All(moved.Zip(FanCurve.Factory), pair => Assert.InRange(pair.First, pair.Second, FanCurve.MaxSpeed));
                }
            }
        }
    }

    [Fact]
    public void Fan_curve_state_decides_what_can_be_pressed()
    {
        int[] own = [45, 50, 58, 68, 76, 85];
        var off = Curve();
        Assert.Equal(FanCurveState.Off, FanCurveDraft.State(off));
        Assert.False(FanCurveDraft.CanApply(off, FanCurve.Factory));
        Assert.True(FanCurveDraft.CanApply(off, own));
        Assert.False(FanCurveDraft.CanReset(off));

        var on = Curve(true, own, own, "custom");
        Assert.Equal(FanCurveState.On, FanCurveDraft.State(on));
        Assert.False(FanCurveDraft.CanApply(on, own));
        Assert.True(FanCurveDraft.CanReset(on));

        var lost = Curve(false, own, own, "custom");
        Assert.Equal(FanCurveState.Lost, FanCurveDraft.State(lost));
        Assert.True(FanCurveDraft.CanApply(lost, own));

        var foreign = Curve(true, [1, 2, 3, 4, 5, 6], null, "unknown");
        Assert.Equal(FanCurveState.Foreign, FanCurveDraft.State(foreign));
        Assert.False(FanCurveDraft.CanApply(foreign, own));
        Assert.True(FanCurveDraft.CanReset(foreign));
        Assert.Contains("1, 2, 3, 4, 5, 6%", FanCurveDraft.Problem(foreign));

        Assert.Equal(FanCurveState.Orphan, FanCurveDraft.State(Curve(true, own, null, "custom")));
        var unread = Curve(available: false);
        Assert.Equal(FanCurveState.NotRead, FanCurveDraft.State(unread));
        Assert.False(FanCurveDraft.CanApply(unread, own) || FanCurveDraft.CanReset(unread));
    }

    [Theory]
    [InlineData(12.4, "12 s", "0:12")]
    [InlineData(187, "3 min 07 s", "3:07")]
    [InlineData(3905, "1 h 5 min", "1:05:05")]
    [InlineData(-3, "0 s", "0:00")]
    public void Lag_times_read_well(double seconds, string duration, string clock)
    {
        Assert.Equal(duration, LagText.Duration(seconds));
        Assert.Equal(clock, LagText.Clock(seconds));
    }

    [Fact]
    public void Lag_report_is_summed_up_in_words()
    {
        var one = new LagFinding("cpu", "high", 0.9, "m", "t");
        Assert.Equal("no readings", LagText.Outcome(null));
        Assert.Equal("no slowdown found", LagText.Outcome(Report()));
        Assert.Equal("1 cause found", LagText.Outcome(Report(one)));
        Assert.Equal("2 causes found", LagText.Outcome(Report(one, one)));
        Assert.Equal("12 (CPU heat or limit, 94%) · 3", LagText.WorstMinutes(Report()));
        Assert.Equal("Chat 4.25%, Sync 1%", LagText.Background(Report()));
        Assert.Equal("Last: far · 30 min 30 s · 1 cause found", LagText.Summary(Lag(last: Report(one)), Title));
        Assert.Equal("Waiting for one of your games", LagText.Summary(Lag(games: "a.exe"), Title));
        Assert.Equal("Not used yet", LagText.Summary(Lag(), Title));
    }

    [Fact]
    public void Lag_hint_says_what_to_do_next()
    {
        Assert.StartsWith("Press Record before you play.", LagText.Hint(null, Title));
        Assert.StartsWith("Press Record before you play again", LagText.Hint(Lag(last: Report()), Title));
        Assert.Equal("Recording. Play as usual, then press Stop. The first readings arrive in a few seconds.", LagText.Hint(Lag(true, "manual"), Title));
        Assert.Equal("Recording while far runs. It stops shortly after the game closes.", LagText.Hint(Lag(true, "auto", "far.exe", Report()), Title));
        Assert.Equal("Records on its own while a, b or 2 more runs", LagText.AutoRecords(["a.exe", "b.exe", "c.exe", "d.exe"], Title));
        Assert.Equal("Records on its own while a or b runs", LagText.AutoRecords(["a.exe", "b.exe"], Title));
    }

    [Fact]
    public void Drive_figures_warn_only_about_what_was_read()
    {
        Assert.Empty(SmallFigures.Drive(Drive()));

        var partly = SmallFigures.Drive(Drive(celsius: 45));
        Assert.Equal(["45 °C", "—", "—", "—"], partly.Select(f => f.Value));
        Assert.All(partly, f => Assert.Equal(Tone.Normal, f.Tone));

        var worn = SmallFigures.Drive(Drive(71, 100, 11_388, 2, null));
        Assert.Equal(["71 °C", "100%", "1.3 years", "2"], worn.Select(f => f.Value));
        Assert.Equal([Tone.Warn, Tone.Bad, Tone.Normal, Tone.Warn], worn.Select(f => f.Tone));
    }

    [Fact]
    public void Battery_figures_count_to_the_charge_limit()
    {
        var charging = new BatteryReport(true, "LION", 52, 31.8, 20, 38.9, null, true, true, false, 30, 0, null, null);
        Assert.Equal(("To 80%", "Almost"), (SmallFigures.Battery(charging, 80)[3].Label, SmallFigures.Battery(charging, 80)[3].Value));
        Assert.Equal("To full", SmallFigures.Battery(charging, 100)[3].Label);
        Assert.Equal(("Charging", "30.0 W"), (SmallFigures.Battery(charging, 80)[2].Label, SmallFigures.Battery(charging, 80)[2].Value));
        Assert.Equal(63, SmallFigures.Level(charging));
        Assert.Null(SmallFigures.Level(null));
        Assert.Equal("Stops charging at 60%.", SmallFigures.ChargeLimit(60));
    }

    [Theory]
    [InlineData(512_110_190_592, "512 GB")]
    [InlineData(1_000_204_886_016, "1 TB")]
    [InlineData(1_500_000_000_000, "1.5 TB")]
    public void Drive_sizes_read_as_printed_on_the_drive(ulong bytes, string expected) => Assert.Equal(expected, LaptopDetails.DriveSize(bytes));

    [Fact]
    public void Copied_details_hold_serial_numbers_only_when_shown()
    {
        var details = SampleDetails();
        var hidden = LaptopDetails.Text(details, [new ScreenDetails("Built-in", 1920, 1080, 144.04)], "1.2.0", false);
        Assert.DoesNotContain("SYS-1", hidden);
        Assert.DoesNotContain("BRD-1", hidden);
        Assert.Contains("Display: Built-in, 1920 × 1080 at 144 Hz", hidden);
        Assert.Contains("Control Deck for MSI: app 1.2.0", hidden);

        var shown = LaptopDetails.Text(details, [], "1.2.0", true);
        Assert.Contains("Serial number: SYS-1", shown);
        Assert.Contains("Board serial: BRD-1", shown);
        Assert.Equal("Control Deck for MSI: app 1.2.0, service offline", LaptopDetails.Text(null, [], "1.2.0", true));
    }

    private static DeviceInfoReport SampleDetails() => new(
        [Drive(45, 12, 900)], null,
        new AboutReport("Sample", "Laptop", "MS-0000", null, "1.0", null, null, null, null, null, [], null, null, null, "1.2.0", new SerialNumbers("SYS-1", "BRD-1")),
        null, DateTimeOffset.UnixEpoch);
}
