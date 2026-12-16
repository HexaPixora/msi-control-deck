using System.Text.Json;
using ControlDeck.Core.Device;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;
using ControlDeck.Core.Power;

namespace ControlDeck.Core.Tests;

/// <summary>What the Windows notifications say, and when the same thing is said again.</summary>
public class NoticesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static LagReport Report(double seconds, params string[] findings) => new(
        "game", Now, Now, seconds, (int)seconds, false,
        new CpuSummary(0, 0, 0, 80, 91.4, null, null, true),
        new GpuSummary(0, 0, 0, 70, 78, null, null, null, true),
        new MemorySummary(0, 0.5, 0.6, null, null, 16),
        [], [], [.. findings.Select(f => new LagFinding("cpu", "high", 0.5, f, "Tip."))]);

    private static DeviceInfoReport Device(int health = 0, ulong free = 50, int? celsius = null)
    {
        const ulong gb = 1024UL * 1024 * 1024;
        var counters = celsius is null ? null : new ReliabilityCounters(celsius, null, null, null, null, null);
        var drive = DriveHealth.Build(new DriveReading("Drive A", 100 * gb, 17, 4, health, null, true, counters, [new VolumeReading('C', null, 100 * gb, free * gb)]));
        return new DeviceInfoReport([drive], null, null, null, Now);
    }

    private static BatteryReport Battery(double? wear) => BatteryReport.Missing(null) with { Present = true, WearPercent = wear };

    [Fact]
    public void Every_kind_is_on_until_switched_off()
    {
        Assert.Equal(new NoticeSettings(), NoticeSettings.Parse(Json("{}")));
        Assert.Equal(new NoticeSettings(), NoticeSettings.Parse(Json("""{"notifications":"damaged"}""")));
        Assert.Equal(new NoticeSettings(Drive: false), NoticeSettings.Parse(Json("""{"notifications":{"drive":false,"game":true}}""")));
        Assert.Equal(new NoticeSettings(Game: false), PanelSettings.Parse(Json(SettingsEdit.Set(Json("{}"), false, "notifications", "game"))).Notices);
    }

    [Fact]
    public void The_app_shows_them_itself_until_Windows_is_asked_to()
    {
        Assert.False(NoticeSettings.Parse(Json("{}")).ByWindows);
        Assert.False(NoticeSettings.Parse(Json("""{"notifications":{"byWindows":"yes"}}""")).ByWindows);
        Assert.Equal(new NoticeSettings(ByWindows: true), PanelSettings.Parse(Json(SettingsEdit.Set(Json("{}"), true, "notifications", "byWindows"))).Notices);
    }

    [Fact]
    public void Resetting_the_look_leaves_everything_else()
    {
        var root = Json("""{"theme":"light","windowsAccent":true,"showMemory":false,"look":{"strength":"strong"},"notifications":{"game":false},"unknown":1}""");
        Assert.Equal("""{"notifications":{"game":false},"unknown":1}""", SettingsEdit.ResetLook(root));
    }

    [Fact]
    public void The_heat_warning_offers_full_fans_only_when_they_are_not_on()
    {
        Assert.Contains("set the fans to full speed", NoticeText.Heat(95, 97.4, fansFull: false).Text);
        Assert.Contains("(now 97 °C)", NoticeText.Heat(95, 97.4, fansFull: false).Text);
        Assert.Contains("already run at full speed", NoticeText.Heat(95, null, fansFull: true).Text);
    }

    [Fact]
    public void A_game_report_says_how_long_and_what_was_found()
    {
        Assert.Equal(new NoticeText("Far Cry 3: 2 h 15 min", "No slowdown found. CPU up to 91 °C, graphics up to 78 °C."), NoticeText.Game(Report(8100), "Far Cry 3"));
        Assert.StartsWith("Too hot. CPU up to", NoticeText.Game(Report(600, "Too hot."), "A")!.Text);
        Assert.StartsWith("Too hot. 2 causes found in all.", NoticeText.Game(Report(600, "Too hot.", "Memory full."), "A")!.Text);
        Assert.StartsWith("Your recording: 10 min", NoticeText.Game(Report(600), null)!.Title);
        Assert.Null(NoticeText.Game(Report(299), "A"));
    }

    [Fact]
    public void Drives_are_judged_by_what_windows_says_and_their_free_space()
    {
        Assert.Empty(HealthIssues.Drives(Device()));
        Assert.Empty(HealthIssues.Drives(null));
        Assert.Empty(HealthIssues.Drives(Device(celsius: 85)));

        var full = Assert.Single(HealthIssues.Drives(Device(free: 8)));
        Assert.Equal(("Drive A/C:", DriveVerdict.Warn, "Low space on C:"), (full.Id, full.Level, full.Title));
        Assert.Equal(["Drive A/health", "Drive A/C:"], HealthIssues.Drives(Device(health: 2, free: 8)).Select(i => i.Id));
    }

    [Fact]
    public void Warnings_from_an_older_service_are_not_told()
    {
        var old = JsonSerializer.Deserialize<DriveWarning>("""{"level":"Bad","text":"Failing."}""", AgentProtocol.Json)!;
        var device = Device();
        Assert.Empty(HealthIssues.Drives(device with { Drives = [device.Drives[0] with { Warnings = [old] }] }));
    }

    [Theory]
    [InlineData(null, 0, DriveVerdict.Good)]
    [InlineData(39.9, 0, DriveVerdict.Good)]
    [InlineData(40d, 1, DriveVerdict.Warn)]
    [InlineData(60d, 1, DriveVerdict.Bad)]
    public void A_battery_is_told_at_forty_and_sixty_percent_wear(double? wear, int count, DriveVerdict level)
    {
        var issues = HealthIssues.Battery(Battery(wear));
        Assert.Equal(count, issues.Count);
        Assert.All(issues, i => Assert.Equal(level, i.Level));
        Assert.Empty(HealthIssues.Battery(null));
    }

    [Fact]
    public void An_issue_is_told_once_then_again_when_worse_or_much_later()
    {
        var low = HealthIssues.Drives(Device(free: 8));
        var worse = HealthIssues.Drives(Device(free: 1));
        Assert.Equal(low, HealthMemory.Empty.Due(low, Now));

        // As it is kept in the file.
        var kept = JsonSerializer.Serialize(HealthMemory.Empty.With(low, Now), AgentProtocol.Json);
        var memory = JsonSerializer.Deserialize<HealthMemory>(kept, AgentProtocol.Json)!;
        Assert.Empty(memory.Due(low, Now.AddDays(29)));
        Assert.Equal(low, memory.Due(low, Now.AddDays(30)));
        Assert.Equal(worse, memory.Due(worse, Now.AddHours(1)));
        Assert.Empty(memory.With(worse, Now).Due(low, Now.AddDays(1)));
    }

    [Fact]
    public void A_worn_battery_is_not_told_again()
    {
        var memory = HealthMemory.Empty.With(HealthIssues.Battery(Battery(41)), Now);
        Assert.Empty(memory.Due(HealthIssues.Battery(Battery(45)), Now.AddYears(1)));
        Assert.Single(memory.Due(HealthIssues.Battery(Battery(61)), Now.AddDays(1)));
    }

    [Fact]
    public void Several_issues_make_one_notification_about_the_worst()
    {
        var words = NoticeText.Health(HealthIssues.Drives(Device(health: 2, free: 8)));
        Assert.Equal("Your drive needs attention", words.Title);
        Assert.EndsWith("There is 1 more warning.", words.Text);
    }
}
