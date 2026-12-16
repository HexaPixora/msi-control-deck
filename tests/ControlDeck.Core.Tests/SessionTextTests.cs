using System.Text.Json;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

public class SessionTextTests
{
    private static readonly SessionSetup Fast = new("highest", "auto", "100", true, true);

    // A Wednesday.
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 16, 20, 0, 0, DateTimeKind.Local));

    private static GameSession Session(double? fps = 60, double? low = 40, double? cpu = 90, double? gpu = 75, double? fan = 5000, double heat = 0, SessionSetup? setup = null, params SessionMinute[] minutes) =>
        new("a", "samplequest", Now, 600, fps, low, cpu - 5, cpu, gpu - 5, gpu, fan, heat, 0, 0, setup ?? Fast, false, minutes);

    private static GameSession OfMinutes(params double?[] fps) => Session(minutes: [.. fps.Select(f => new SessionMinute(f, f / 2, 80, 70, 5000))]);

    [Theory]
    [InlineData(0, "Today, 20:00", "This week")]
    [InlineData(-1, "Yesterday, 20:00", "This week")]
    [InlineData(-2, "14 December, 20:00", "This week")]
    [InlineData(-3, "13 December, 20:00", "Earlier")]
    [InlineData(-400, "11 November 2025, 20:00", "Earlier")]
    public void A_session_says_when_it_was(int days, string when, string group)
    {
        Assert.Equal(when, SessionText.When(Now.AddDays(days), Now));
        Assert.Equal(group, SessionText.Group(Now.AddDays(days), Now));
    }

    [Theory]
    [InlineData(0, "This week")]
    [InlineData(-6, "This week")]
    [InlineData(-7, "Earlier")]
    public void The_week_ends_on_sunday(int days, string group)
    {
        var sunday = Now.AddDays(4);
        Assert.Equal(group, SessionText.Group(sunday.AddDays(days), sunday));
    }

    [Theory]
    [InlineData(185, "3 min")]
    [InlineData(3599, "1 h 0 min")]
    [InlineData(4320, "1 h 12 min")]
    public void The_time_played_is_in_minutes(double seconds, string text) => Assert.Equal(text, SessionText.Played(seconds));

    [Theory]
    [InlineData(0.04, "Heat was fine", Tone.Ok)]
    [InlineData(0.12, "Slowed by heat 12%", Tone.Warn)]
    [InlineData(0.61, "Slowed by heat 61%", Tone.Bad)]
    public void Heat_is_named_from_one_part_in_twenty(double share, string text, Tone tone) => Assert.Equal((text, tone), SessionText.Heat(Session(heat: share)));

    [Fact]
    public void Without_temperatures_nothing_is_said_about_heat() =>
        Assert.Equal(("No temperatures", Tone.Normal), SessionText.Heat(Session(cpu: null, gpu: null)));

    [Fact]
    public void The_settings_find_their_profile()
    {
        var profiles = GameProfile.BuiltIn;
        Assert.Equal("Performance", SessionText.ProfileName(Fast, profiles));
        Assert.Equal("Own settings", SessionText.ProfileName(Fast with { Cooling = "max" }, profiles));
        Assert.Equal("Settings not known", SessionText.ProfileName(new SessionSetup(null, null, "100", null, true), profiles));
        Assert.Equal(["Auto cooling", "Own fan curve", "Turbo", "Plugged in"], SessionText.Settings(Fast));
        Assert.Equal(["On battery"], SessionText.Settings(new SessionSetup(null, null, "7", null, false)));
    }

    [Fact]
    public void The_verdict_is_about_the_second_session()
    {
        Assert.Equal("B had 15 FPS more and ran 9 °C cooler.", SessionText.Verdict(Session(45, cpu: 95), Session(60, cpu: 86)));
        Assert.Equal("B had 15 FPS less and ran 9 °C hotter.", SessionText.Verdict(Session(60, cpu: 86), Session(45, cpu: 95)));
        Assert.Equal("B had the same FPS and ran just as warm.", SessionText.Verdict(Session(60.2), Session(59.8)));
        Assert.Equal("B ran 13 °C cooler.", SessionText.Verdict(Session(null, cpu: 90), Session(60, cpu: 77)));
        Assert.Equal("There are no readings to compare.", SessionText.Verdict(Session(null, cpu: null), Session(null)));
    }

    [Fact]
    public void Better_and_worse_depend_on_the_figure()
    {
        var lines = SessionText.Compare(Session(47.4, 27, 96, 82, 5120, 0.61), Session(58.2, 41, 88, 84, 5880, 0.04));
        Assert.Equal(new SessionDifference("Average FPS", "47", "58", "FPS", "11 FPS more", Tone.Ok), lines[0]);
        Assert.Equal(new SessionDifference("CPU highest", "96", "88", "°C", "8 °C cooler", Tone.Ok), lines[2]);
        Assert.Equal(new SessionDifference("GPU highest", "82", "84", "°C", "2 °C hotter", Tone.Bad), lines[3]);
        Assert.Equal(new SessionDifference("Slowed by heat", "61", "4", "%", "57 points less", Tone.Ok), lines[4]);
        Assert.Equal(new SessionDifference("Fan, average", "5,100", "5,900", "rpm", "800 rpm more", Tone.Normal), lines[5]);
    }

    [Fact]
    public void Fps_is_compared_only_when_both_have_it()
    {
        var lines = SessionText.Compare(Session(), Session(null, null, fan: null));
        Assert.Equal(new SessionDifference("Average FPS", "–", "–", "FPS", "not counted", Tone.Normal), lines[0]);
        Assert.Equal(new SessionDifference("Fan, average", "5,000", "–", "rpm", "not known", Tone.Normal), lines[5]);
        Assert.Equal("same", lines[2].Change);
    }

    [Fact]
    public void Only_settings_that_differ_are_listed()
    {
        var profiles = GameProfile.BuiltIn;
        Assert.Empty(SessionText.Differences(Fast, Fast, profiles));
        Assert.Equal(
            [new SetupDifference("Profile", "Own settings", "Performance"), new SetupDifference("Cooling", "Normal cooling", "Auto cooling"), new SetupDifference("Fan curve", "Factory fan curve", "Own fan curve")],
            SessionText.Differences(Fast with { Cooling = "off", OwnFanCurve = false }, Fast, profiles));

        // Both are no profile, so the mode has to be said.
        Assert.Equal(
            [new SetupDifference("Mode", "Extreme mode", "Balanced mode")],
            SessionText.Differences(Fast with { Cooling = "max" }, Fast with { Cooling = "max", Mode = "balanced" }, profiles));

        // What was not read is no difference.
        Assert.Empty(SessionText.Differences(Fast, Fast with { OwnFanCurve = null, PluggedIn = null }, profiles));
    }

    [Fact]
    public void A_line_breaks_where_nothing_was_counted()
    {
        var plot = SessionPlot.Of(OfMinutes(null, 60, 61, null, null, 62), SessionPlot.Fps)!;
        Assert.Equal([(1, 2), (5, 1)], plot.Lines[0].Runs());
        Assert.Equal("62 FPS", plot.Lines[0].End);
        Assert.Equal(31, plot.Band![5]);
    }

    [Fact]
    public void The_range_fits_the_readings()
    {
        var plot = SessionPlot.Of(OfMinutes(60, 118), SessionPlot.Fps)!;
        Assert.Equal((0, 140), (plot.Low, plot.High));
        Assert.Equal((0, 1), (plot.Y(140), plot.Y(0)));
        Assert.Equal(0, plot.Y(900));
        Assert.Equal((0, 1), (plot.X(0), plot.X(1)));
        Assert.Equal(6000, SessionPlot.Of(OfMinutes(60), SessionPlot.Fan)!.High);
        Assert.Equal(8000, SessionPlot.Of(Session(minutes: new SessionMinute(null, null, null, null, 6900)), SessionPlot.Fan)!.High);
    }

    [Fact]
    public void What_was_not_read_has_no_graph()
    {
        var without = Session(minutes: [new(null, null, 80, null, null), new(null, null, 81, null, null)]);
        Assert.Null(SessionPlot.Of(without, SessionPlot.Fps));
        Assert.Null(SessionPlot.Of(without, SessionPlot.Fan));
        Assert.Equal("CPU", Assert.Single(SessionPlot.Of(without, SessionPlot.Temperature)!.Lines).Name);
        Assert.Null(SessionPlot.Of(OfMinutes(60, 60), without, SessionPlot.Fps));
        Assert.Equal(3, SessionPlot.Of(OfMinutes(60, 60, 60), without, SessionPlot.Cpu)!.Minutes);
        Assert.Null(SessionPlot.Of(Session(), SessionPlot.Fps));
    }

    [Theory]
    [InlineData(3, "Start")]
    [InlineData(18, "Start,5 min,10 min,15 min")]
    [InlineData(72, "Start,15 min,30 min,45 min,60 min")]
    [InlineData(300, "Start,1 h,2 h,3 h,4 h")]
    public void The_marks_below_leave_room_at_the_end(int minutes, string marks) =>
        Assert.Equal(marks, string.Join(',', SessionPlot.Of(OfMinutes([.. Enumerable.Repeat<double?>(60, minutes)]), SessionPlot.Fps)!.Marks().Select(m => m.Text)));

    [Fact]
    public void The_pointer_finds_its_minute()
    {
        var plot = SessionPlot.Of(OfMinutes(1, 2, 3, 4, 5), SessionPlot.Fps)!;
        Assert.Equal([0, 2, 4, 4], new[] { -1, 0.45, 0.9, 3 }.Select(plot.Nearest));
        Assert.Equal(["0", "60", "3.5k", "7k"], new double[] { 0, 60, 3500, 7000 }.Select(SessionPlot.Scale));
    }

    [Fact]
    public void Sample_sessions_can_be_opened_deleted_and_cleared()
    {
        var agent = new SampleAgent();
        GameSessionsReport Ask(string command, string? arg = null) => agent.Answer(command, arg).Data!.Value.Deserialize<GameSessionsReport>(AgentProtocol.Json)!;

        var all = Ask(AgentProtocol.GameSessions);
        Assert.Equal(7, all.Sessions.Count);
        Assert.All(all.Sessions, s => Assert.Empty(s.Minutes));
        Assert.Equal(72, agent.Answer(AgentProtocol.GameSession, "sample-1").Data!.Value.Deserialize<GameSession>(AgentProtocol.Json)!.Minutes.Count);
        Assert.Equal(6, Ask(AgentProtocol.GameSessionDelete, "sample-1").Sessions.Count);
        Assert.False(agent.Answer(AgentProtocol.GameSession, "sample-1").Ok);
        Assert.False(Ask(AgentProtocol.GameHistorySet, "off").Saving);
        Assert.Empty(Ask(AgentProtocol.GameSessionDelete, "all").Sessions);
    }

    [Fact]
    public void Frames_are_counted_for_the_history_until_switched_off()
    {
        Assert.True(PanelSettings.Parse(JsonDocument.Parse("{}").RootElement).CountFps);
        Assert.False(PanelSettings.Parse(JsonDocument.Parse("""{"gameHistory":{"countFps":false}}""").RootElement).CountFps);
    }
}
