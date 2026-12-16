using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

/// <summary>The figures on top of a game and the frame rate behind one of them.</summary>
public class GameOverlayTests
{
    private const long Second = 10_000_000;

    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static OverlaySettings Settings(string json = "{}") => OverlaySettings.Parse(Json(json));

    private static OverlayReport Report(double? fps = 60.4, double? cpu = 88, double? gpu = 70.6, double? fan = 4120, int secondsAgo = 1) =>
        new(fps, null, new HistorySample(Now.AddSeconds(-secondsAgo), cpu, gpu, null, fan, null, null, null));

    /// <summary>Frames at an even pace from <paramref name="from"/>, the first one a gap later.</summary>
    private static long Run(FrameRate rate, FrameSource source, long from, int frames, int perSecond)
    {
        for (var i = 1; i <= frames; i++)
        {
            rate.Add(source, from + (i * Second / perSecond));
        }

        return from + (frames * Second / perSecond);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(500)]
    public void The_rate_is_the_frames_by_their_own_times(int perSecond)
    {
        var rate = new FrameRate(Second);
        var at = Run(rate, FrameSource.Dxgi, Second, perSecond, perSecond);
        Assert.Equal(perSecond, rate.Read(at)!.Value, 0.01);

        // The next bundle arrives late and is half as long: the rate stays the same.
        at = Run(rate, FrameSource.Dxgi, at, perSecond / 2, perSecond);
        Assert.Equal(perSecond, rate.Read(at + Second)!.Value, 0.01);
    }

    [Fact]
    public void Between_two_bundles_the_last_rate_stays_and_then_goes()
    {
        var rate = new FrameRate(Second);
        Assert.Null(rate.Read(Second));
        var at = Run(rate, FrameSource.Dxgi, Second, 60, 60);
        Assert.Equal(60, rate.Read(at)!.Value, 0.01);
        Assert.Equal(60, rate.Read(at + (2 * Second))!.Value, 0.01);
        Assert.Null(rate.Read(at + (3 * Second)));
    }

    [Fact]
    public void One_frame_is_no_rate_and_a_long_stop_is_a_low_one()
    {
        var rate = new FrameRate(Second);
        rate.Add(FrameSource.Dxgi, Second);
        Assert.Null(rate.Read(Second));
        rate.Add(FrameSource.Dxgi, 5 * Second);
        Assert.Equal(0.25, rate.Read(5 * Second));
    }

    [Fact]
    public void The_same_frames_told_twice_are_counted_once()
    {
        var rate = new FrameRate(Second);
        var at = Run(rate, FrameSource.Dxgi, Second, 60, 60);
        Run(rate, FrameSource.Kernel, Second, 120, 120);
        Assert.Equal(60, rate.Read(at)!.Value, 0.01);

        var other = new FrameRate(Second);
        Assert.Equal(90, Filled(other).Read(2 * Second)!.Value, 0.01);

        static FrameRate Filled(FrameRate r)
        {
            Run(r, FrameSource.Kernel, Second, 90, 90);
            return r;
        }
    }

    [Fact]
    public void It_is_off_until_the_user_switches_it_on()
    {
        var settings = Settings();
        Assert.False(settings.Enabled);
        Assert.True(settings is { Fps: true, Temperatures: true, Fan: true, Corner: OverlaySettings.TopLeft });
        Assert.Equal(settings, PanelSettings.Parse(Json("{}")).Overlay);
    }

    [Theory]
    [InlineData("""{"overlay":7}""")]
    [InlineData("""{"overlay":{"enabled":"yes","corner":"middle","fps":1}}""")]
    [InlineData("""{"overlay":{"corner":3}}""")]
    [InlineData("[]")]
    public void Damaged_settings_are_the_defaults(string json) => Assert.Equal(Settings(), Settings(json));

    [Fact]
    public void Changes_are_saved_one_at_a_time()
    {
        var root = Json(SettingsEdit.Set(Json("""{"theme":"light"}"""), true, "overlay", "enabled"));
        root = Json(SettingsEdit.Set(root, OverlaySettings.BottomRight, "overlay", "corner"));
        root = Json(SettingsEdit.Set(root, false, "overlay", "fan"));
        Assert.Equal(new OverlaySettings(true, true, true, false, OverlaySettings.BottomRight), OverlaySettings.Parse(root));
        Assert.Equal("light", PanelSettings.Parse(root).Theme);
    }

    [Fact]
    public void The_figures_are_short_and_whole()
    {
        var figures = OverlayText.Figures(Settings(), Report(), Now);
        Assert.Equal(["FPS 60", "CPU 88°", "GPU 71°", "Fan 4,120"], figures.Select(f => $"{f.Label} {f.Value}"));
        Assert.Equal([Tone.Normal, Tone.Warn, Tone.Normal, Tone.Normal], figures.Select(f => f.Tone));
        Assert.Equal(Tone.Bad, OverlayText.Figures(Settings(), Report(cpu: 96), Now)[1].Tone);
        Assert.Equal("off", OverlayText.Figures(Settings(), Report(fan: 0), Now)[3].Value);
    }

    [Fact]
    public void Only_the_chosen_figures_are_shown()
    {
        Assert.Equal(["FPS"], OverlayText.Figures(Settings("""{"overlay":{"temperatures":false,"fan":false}}"""), Report(), Now).Select(f => f.Label));
        var none = Settings("""{"overlay":{"temperatures":false,"fan":false,"fps":false}}""");
        Assert.False(none.ShowsAnything);
        Assert.Empty(OverlayText.Figures(none, Report(), Now));
    }

    [Fact]
    public void Missing_and_old_readings_are_a_dash_and_never_a_number()
    {
        Assert.All(OverlayText.Figures(Settings(), null, Now), f => Assert.Equal("—", f.Value));
        Assert.Equal(["60", "—", "—", "—"], OverlayText.Figures(Settings(), Report(secondsAgo: 30), Now).Select(f => f.Value));
        Assert.Equal("—", OverlayText.Figures(Settings(), Report(fps: null), Now)[0].Value);
    }

    [Fact]
    public void The_same_readings_make_equal_figures_so_nothing_is_drawn_again() =>
        Assert.True(OverlayText.Figures(Settings(), Report(fps: 60.1), Now).SequenceEqual(OverlayText.Figures(Settings(), Report(fps: 59.9), Now)));

    [Theory]
    [InlineData(OverlaySettings.TopLeft, 112, 62)]
    [InlineData(OverlaySettings.TopRight, 1588, 62)]
    [InlineData(OverlaySettings.BottomLeft, 112, 818)]
    [InlineData(OverlaySettings.BottomRight, 1588, 818)]
    public void Each_corner_is_inside_the_game(string corner, int x, int y) =>
        Assert.Equal((x, y), OverlayText.Place(corner, (100, 50, 1800, 828), (300, 48), 12));

    [Fact]
    public void Only_the_tray_app_may_have_frames_counted()
    {
        Assert.Contains(AgentProtocol.Overlay, AgentProtocol.ChangeCommands);
        Assert.DoesNotContain(AgentProtocol.Overlay, AgentProtocol.ReadCommands);
    }

    [Fact]
    public void The_shortcut_is_no_profile_and_has_no_keys_at_first()
    {
        var action = PanelSettings.Parse(Json("{}")).Shortcuts.Single(a => a.Id == ShortcutAction.GameOverlay);
        Assert.Null(action.Keys);
        Assert.Null(action.ProfileId);
    }
}
