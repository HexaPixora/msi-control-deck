using System.Text.Json;
using ControlDeck.Core.Firmware;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Models;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

/// <summary>The native window's logic: it must ask for the same things as the web window (ui/src/lib/profiles.ts).</summary>
public class PanelTests
{
    private static StatusReport Status(
        byte shift = FirmwareMap.ShiftMiddle, bool boost = false, bool rule = false, bool ruleActive = false, string? cpu = "99", byte charge = 0x80 | 80, BatteryReport? battery = null) =>
        new(
            new FirmwareStatus(true, null, new FirmwareState(2, 8, FirmwareMap.VerifiedControllerVersion, 60, 50, 3000, shift, FirmwareMap.FanAuto, boost ? FirmwareMap.CoolerBoostBit : (byte)0, 0, charge), null),
            new MemoryOverview(100, 50, 0, 0, 0), 1, "test", true,
            new AutoBoostStatus(new AutoBoostSettings(rule, 88, 75), ruleActive, false),
            new CpuStatus(100, 100, 2000, 2400, 100, null, cpu, 0, 0),
            battery);

    private static string[] Text(IReadOnlyList<AgentStep> steps) => [.. steps.Select(s => $"{s.Command} {s.Arg}")];

    private static PanelSettings Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PanelSettings.Parse(document.RootElement);
    }

    private static BatteryReport Battery(bool plugged, bool charging = false, double left = 27.4, int? toEmpty = null) =>
        new(true, "LION", 52, 31.8, left, 38.9, null, plugged, charging, !plugged, charging ? 30 : plugged ? 0 : -14.2, null, toEmpty, null);

    [Fact]
    public void Mode_is_sent_only_when_it_changes()
    {
        Assert.Empty(PanelChoices.SetMode("balanced", Status(), true));
        Assert.Equal(["performance-mode highest"], Text(PanelChoices.SetMode("highest", Status(), true)));
        Assert.Equal(["performance-mode low-power;firmware-only"], Text(PanelChoices.SetMode("low-power", Status(), false)));
        // A mode nobody can name may still be replaced: the user asked for it.
        Assert.Equal(["performance-mode balanced"], Text(PanelChoices.SetMode("balanced", Status(shift: 0x11), true)));
    }

    [Theory]
    // now: boost, rule, rule has the boost on; asked; sent
    [InlineData(false, false, false, "off", "")]
    [InlineData(false, false, false, "max", "cooler-boost on")]
    [InlineData(true, false, false, "off", "cooler-boost off")]
    [InlineData(false, false, false, "auto", "rule on")]
    [InlineData(true, false, false, "auto", "rule on|cooler-boost off")]
    [InlineData(true, true, true, "auto", "")]
    [InlineData(true, true, true, "off", "rule off|cooler-boost off")]
    [InlineData(true, true, true, "max", "rule off")]
    [InlineData(false, true, false, "max", "rule off|cooler-boost on")]
    public void Cooling_sends_the_rule_before_the_boost(bool boost, bool rule, bool ruleActive, string asked, string expected)
    {
        var steps = PanelChoices.SetCooling(asked, Status(boost: boost, rule: rule, ruleActive: ruleActive));
        var sent = steps.Select(s => s.Command == AgentProtocol.AutoBoostSet
            ? JsonSerializer.Deserialize<AutoBoostSettings>(s.Arg!, AgentProtocol.Json) is { OnAtC: 88, OffBelowC: 75 } saved ? $"rule {(saved.Enabled ? "on" : "off")}" : "wrong rule"
            : $"{s.Command} {s.Arg}");
        Assert.Equal(expected, string.Join('|', sent));
    }

    [Fact]
    public void Cpu_choice_uses_the_right_command()
    {
        Assert.Empty(PanelChoices.SetCpu("99", Status()));
        Assert.Equal(["cpu-limit 80"], Text(PanelChoices.SetCpu("80", Status())));
        Assert.Equal(["cpu-clock 3800"], Text(PanelChoices.SetCpu("3800", Status())));
        Assert.Equal(["cpu-limit 99"], Text(PanelChoices.SetCpu("99", Status(cpu: null))));
        Assert.Empty(PanelChoices.SetCpu("5000", Status()));
    }

    [Fact]
    public void Charge_limit_is_sent_only_when_it_changes()
    {
        Assert.Empty(PanelChoices.SetCharge("80", Status()));
        Assert.Equal(["charge-limit 60"], Text(PanelChoices.SetCharge("60", Status())));
        // The flag is off in the firmware: nothing is marked, and any choice may be sent.
        Assert.Null(PanelChoices.CurrentCharge(Status(charge: 80)));
        Assert.Equal(["charge-limit 80"], Text(PanelChoices.SetCharge("80", Status(charge: 80))));
    }

    [Fact]
    public void Every_offered_choice_is_a_command_the_service_knows()
    {
        var now = Status(shift: 0x11, cpu: null, charge: 0);
        var steps = PanelChoices.Modes.SelectMany(c => PanelChoices.SetMode(c.Value, now, true))
            .Concat(PanelChoices.CpuMain.Concat(PanelChoices.CpuBelowBase).SelectMany(c => PanelChoices.SetCpu(c.Value, now)))
            .Concat(PanelChoices.Charges.SelectMany(c => PanelChoices.SetCharge(c.Value, now)))
            .ToArray();
        Assert.Equal(3 + 7 + 3, steps.Length);
        Assert.All(steps, s => Assert.Contains(s.Command, AgentProtocol.ChangeCommands));
    }

    [Fact]
    public void Profile_is_active_only_when_everything_matches()
    {
        var balanced = GameProfile.BuiltIn[1];
        Assert.True(PanelChoices.IsActive(balanced, Status(rule: true)));
        Assert.False(PanelChoices.IsActive(balanced, Status(rule: true, cpu: "100")));
        Assert.True(PanelChoices.IsActive(balanced with { Cpu = null }, Status(rule: true, cpu: "100")));
        Assert.Empty(PanelChoices.SetProfile(balanced, Status(rule: true), true));
    }

    [Fact]
    public void Profile_steps_match_game_mode()
    {
        // Game Mode applies the same profiles with its own code; from a known state both must send the same.
        foreach (var profile in GameProfile.BuiltIn)
        {
            foreach (var status in new[] { Status(), Status(boost: true), Status(boost: true, rule: true, ruleActive: true), Status(shift: FirmwareMap.ShiftHighest, rule: true, cpu: "3800") })
            {
                Assert.Equal(GameModePlanner.Start(MachineState.From(status), profile, boostAtStart: false, true), PanelChoices.SetProfile(profile, status, true));
            }
        }
    }

    [Fact]
    public void Settings_fall_back_to_their_defaults()
    {
        foreach (var json in new[] { "{}", "[]", "null", "7", "{\"theme\":7,\"showMemory\":\"no\",\"profiles\":{}}" })
        {
            var settings = Parse(json);
            Assert.Equal("dark", settings.Theme);
            Assert.True(settings.PairWindowsPowerMode && settings.ShowMemory);
            Assert.Equal(TimeSpan.FromSeconds(3), settings.StatusEvery);
            Assert.Equal(3, settings.Profiles.Count);
        }
    }

    [Fact]
    public void Settings_keep_the_users_own_usable_profiles()
    {
        var settings = Parse("""
            {"theme":"light","refresh":"slow","profiles":[
              {"id":"a","name":"Mine","mode":"balanced","cooling":"max","cpu":"3800"},
              {"id":"b","name":"Broken","mode":"turbo","cooling":"max"},
              {"id":"quiet","name":"Not mine","mode":"balanced","cooling":"max"}]}
            """);
        Assert.Equal("light", settings.Theme);
        Assert.Equal(TimeSpan.FromSeconds(10), settings.StatusEvery);
        Assert.Equal(["Performance", "Balanced", "Quiet", "Mine"], settings.Profiles.Select(p => p.Name));
        Assert.Equal("Balanced · Max cooling · Up to 3.8 GHz", PanelChoices.Describe(settings.Profiles[3]));
    }

    [Theory]
    [InlineData(12.4 * 1024 * 1024 * 1024, "12.4 GB")]
    [InlineData(1023d * 1024 * 1024, "1,023 MB")]
    [InlineData(0, "0 MB")]
    public void Bytes_read_as_in_the_web_window(double bytes, string expected) => Assert.Equal(expected, PanelText.Bytes(bytes));

    [Fact]
    public void Numbers_and_minutes_read_as_in_the_web_window()
    {
        Assert.Equal("7,058", PanelText.Number(7058, 0));
        Assert.Equal("2.3", PanelText.Number(2.294, 1));
        Assert.Equal("—", PanelText.Number(null, 0));
        Assert.Equal("45 min", PanelText.Minutes(45));
        Assert.Equal("1h 06m", PanelText.Minutes(66));
    }

    [Fact]
    public void Cpu_messages_read_as_in_the_web_window()
    {
        Assert.Equal("CPU speed: Turbo", PanelChoices.CpuMessage("100"));
        Assert.Equal("CPU speed: up to 3.8 GHz", PanelChoices.CpuMessage("3800"));
        Assert.Equal("CPU speed: base clock", PanelChoices.CpuMessage("99"));
        Assert.Contains("the 2.4 GHz base clock", PanelChoices.CpuHint("99", 2400));
        Assert.StartsWith("Windows holds a setting", PanelChoices.CpuHint(null, 2400));
    }

    [Fact]
    public void Battery_card_says_what_the_battery_is_doing()
    {
        var card = HomeFigures.Battery(Battery(plugged: false, toEmpty: 116));
        Assert.Equal(("86%", "on battery at 14 W", "Wear 39% · 1h 56m left", Tone.Ok), (card.Value, card.Rest, card.Detail, card.Tone));
        Assert.Equal("plugged in, not charging", HomeFigures.Battery(Battery(plugged: true)).Rest);
        Assert.Equal("charging at 30 W", HomeFigures.Battery(Battery(plugged: true, charging: true)).Rest);
        Assert.Equal(Tone.Warn, HomeFigures.Battery(Battery(plugged: false, left: 3)).Tone);
        Assert.Equal("—", HomeFigures.Battery(null).Value);
    }

    [Fact]
    public void Power_source_names_the_profile_in_place()
    {
        var switching = Parse("{\"powerSource\":{\"mode\":\"switch\",\"pluggedIn\":\"balanced\",\"battery\":\"quiet\"}}").PowerSource;
        var plugged = Status(rule: true, battery: Battery(plugged: true));
        Assert.Equal("Plugged in · Balanced", HomeFigures.PowerSource(plugged, switching, gameModeActive: false));
        Assert.Equal("Plugged in · Game Mode", HomeFigures.PowerSource(plugged, switching, gameModeActive: true));
        Assert.Equal("On battery · changed by hand", HomeFigures.PowerSource(Status(battery: Battery(plugged: false)), switching, false));
        Assert.Equal("Plugged in", HomeFigures.PowerSource(plugged, PowerSourceSettings.Same, false));
        Assert.Equal("Unknown", HomeFigures.PowerSource(Status(), switching, false));
    }

    [Fact]
    public void Graph_breaks_its_line_at_a_gap_and_grows_to_fit()
    {
        var start = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        HistorySample At(int seconds, double? cpu) => new(start.AddSeconds(seconds), cpu, null, null, null, null, null, null);
        var samples = Enumerable.Range(0, 20).Select(i => At(i * 2, i == 5 ? null : 80)).Append(At(400, 104)).ToArray();
        var plot = new HistoryPlot(HistoryGraph.Temperature, new HistoryReport(2, 300, samples, null));

        Assert.Equal((40, 110), (plot.Low, plot.High));
        Assert.Equal([5, 14, 1], plot.Lines[0].Runs.Select(r => r.Count));
        Assert.Empty(plot.Lines[1].Runs);
        Assert.Equal(104, plot.Lines[0].Peak);
        Assert.Equal(1, plot.Lines[0].Runs[^1][0].X, 6);
        Assert.Same(samples[0], plot.Nearest(0));
        Assert.Equal("-6:40", plot.Ago(samples[0]));
    }

    [Fact]
    public void Graph_without_readings_is_empty()
    {
        var plot = new HistoryPlot(HistoryGraph.Fan, new HistoryReport(2, 300, [], null));
        Assert.False(plot.HasReadings);
        Assert.Null(plot.Latest);
        Assert.Null(plot.Nearest(0.5));
    }

    [Fact]
    public void Sample_data_answers_in_the_agents_format_and_remembers_changes()
    {
        var sample = new SampleAgent();
        StatusReport Read() => sample.Answer(AgentProtocol.Status, null).Data!.Value.Deserialize<StatusReport>(AgentProtocol.Json)!;

        foreach (var step in PanelChoices.SetProfile(GameProfile.BuiltIn[2], Read(), true))
        {
            Assert.True(sample.Answer(step.Command, step.Arg).Ok);
        }

        Assert.True(PanelChoices.IsActive(GameProfile.BuiltIn[2], Read()));
        Assert.True(sample.Answer("stop-app", "x").Ok);
        Assert.False(sample.Answer("no-such-command", null).Ok);
    }
}
