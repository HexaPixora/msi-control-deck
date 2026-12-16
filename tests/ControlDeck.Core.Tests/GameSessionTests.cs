using System.Text.Json;
using ControlDeck.Core.Ipc;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

public sealed class GameSessionTests : IDisposable
{
    private const long Second = 10_000_000;

    private static readonly DateTimeOffset Start = new(2026, 12, 16, 18, 10, 0, TimeSpan.FromHours(5));
    private static readonly SessionSetup Cool = new("highest", "auto", "100", true, true);
    private static readonly SessionSetup Loud = new("highest", "max", "100", true, true);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "deck-sessions-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static LagSample Sample(double at, double? cpu = 80, double? gpu = 70, int? fan = 5000, GpuClockReasons? reasons = GpuClockReasons.None, long used = 8, double? limit = 100) =>
        new(Start.AddSeconds(at), cpu, 3000, limit, 50, gpu, 60, 2000, 95, reasons, used, 16, 0, [], fan);

    private static FrameTally Frames(int count, double fps)
    {
        var tally = new FrameTally();
        for (var i = 0; i < count; i++)
        {
            tally.Add(1 / fps);
        }

        return tally;
    }

    private static GameSessionBuilder Played(int seconds, Func<int, LagSample>? sample = null, Func<int, SessionSetup?>? setup = null, Func<int, FrameTally?>? frames = null)
    {
        var builder = new GameSessionBuilder("samplequest", Start);
        var minute = 0;
        for (var i = 0; i <= seconds; i++)
        {
            if (builder.Add(sample?.Invoke(i) ?? Sample(i)))
            {
                builder.EndMinute(frames?.Invoke(minute), setup is null ? Cool : setup(minute));
                minute++;
            }
        }

        return builder;
    }

    private static GameSession Session(int day, string game = "samplequest") =>
        new(Start.AddDays(day).ToUniversalTime().ToString("yyyyMMdd-HHmmss"), game, Start.AddDays(day), 600, 60, 40, 80, 90, 70, 75, 5000, 0.1, 0.2, 0, Cool, false, [new SessionMinute(60, 40, 80, 70, 5000)]);

    [Fact]
    public void The_average_of_frames_weighs_each_by_its_time()
    {
        var tally = Frames(100, 100);
        tally.Add(Frames(50, 50));

        // 150 frames in two seconds, not the middle of 100 and 50.
        Assert.Equal(75, tally.Fps!.Value, 6);
        Assert.Equal(150, tally.Frames);
    }

    [Fact]
    public void The_worst_moments_are_the_slowest_one_in_a_hundred_frames()
    {
        var tally = Frames(990, 100);
        tally.Add(Frames(5, 20));
        tally.Add(Frames(5, 10));

        // Ten frames: five of 50 ms and five of 100 ms.
        Assert.Equal(10 / 0.75, tally.LowFps!.Value, 6);
    }

    [Fact]
    public void Only_a_part_of_the_equally_slow_frames_may_be_needed()
    {
        var tally = Frames(950, 100);
        tally.Add(Frames(50, 25));

        Assert.Equal(25, tally.LowFps!.Value, 6);
    }

    [Fact]
    public void Few_frames_have_no_worst_moments_and_none_have_no_rate()
    {
        Assert.Null(Frames(99, 60).LowFps);
        Assert.Null(new FrameTally().Fps);
        Assert.Null(new FrameTally().LowFps);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.1)]
    [InlineData(2.5)]
    [InlineData(double.NaN)]
    public void A_gap_that_is_no_frame_is_left_out(double seconds)
    {
        var tally = new FrameTally();
        tally.Add(seconds);
        Assert.True(tally.IsEmpty);
    }

    [Theory]
    [InlineData(0.00001)]
    [InlineData(0.0999999)]
    [InlineData(0.1)]
    [InlineData(2)]
    public void Every_time_up_to_the_longest_has_its_place(double seconds)
    {
        var tally = new FrameTally();
        for (var i = 0; i < 100; i++)
        {
            tally.Add(seconds);
        }

        Assert.Equal(1 / seconds, tally.LowFps!.Value, 3);
    }

    [Fact]
    public void Frames_count_only_while_the_game_is_in_front()
    {
        var book = new FrameBook(Second);
        book.InFront(0);
        Show(book, 0, 2, 60);
        book.InFront(2 * Second);

        // Behind another window for ten seconds, at a crawl.
        Show(book, 2, 10, 5);
        book.InFront(12 * Second);
        Show(book, 12, 2, 60);
        book.InFront(14 * Second);

        var tally = book.Take()!;
        Assert.Equal(60, tally.Fps!.Value, 0);
        Assert.InRange(tally.Frames, 235, 241);
        Assert.Null(book.Take());
    }

    [Fact]
    public void Frames_after_the_last_question_are_not_taken()
    {
        var book = new FrameBook(Second);
        book.InFront(0);
        Show(book, 0, 2, 60);
        Assert.Null(book.Take());
    }

    [Fact]
    public void One_source_of_frames_is_believed()
    {
        var book = new FrameBook(Second);
        book.InFront(0);
        for (var i = 1; i <= 100; i++)
        {
            // Windows' graphics kernel tells of the same frames a little later.
            book.Add(FrameSource.Kernel, (i * Second / 100) + 5);
            book.Add(FrameSource.Dxgi, i * Second / 100);
        }

        book.InFront(Second);
        Assert.Equal(99, book.Take()!.Frames);
    }

    private static void Show(FrameBook book, double from, double seconds, int fps)
    {
        for (var i = 1; i <= seconds * fps; i++)
        {
            book.Add(FrameSource.Dxgi, (long)((from + ((double)i / fps)) * Second));
        }
    }

    [Fact]
    public void A_session_has_a_line_for_each_minute_and_its_totals()
    {
        var session = Played(600, i => Sample(i, cpu: i < 300 ? 70 : 90), frames: m => m < 5 ? Frames(6000, 100) : Frames(3000, 50)).Finish(null, Cool)!;

        Assert.Equal("20261216-131000", session.Id);
        Assert.Equal(600, session.Seconds);
        Assert.Equal(10, session.Minutes.Count);
        Assert.Equal((100, 50), (session.Minutes[0].Fps, session.Minutes[9].Fps));
        Assert.Equal(75, session.Fps);
        Assert.Equal(50, session.LowFps);
        Assert.Equal(90, session.CpuMaxC);
        Assert.InRange(session.CpuAverageC!.Value, 79.9, 80.1);
        Assert.Equal(5000, session.FanAverageRpm);
        Assert.Equal(Cool, session.Setup);
        Assert.False(session.SetupChanged);
    }

    [Fact]
    public void A_short_run_is_not_a_session()
    {
        Assert.Null(Played(170).Finish(null, Cool));
        Assert.NotNull(Played(181).Finish(null, Cool));
    }

    [Fact]
    public void The_time_asleep_is_not_played()
    {
        var session = Played(400, i => Sample(i < 200 ? i : i + 8 * 3600)).Finish(null, Cool)!;
        Assert.InRange(session.Seconds, 399, 405);
        Assert.InRange(session.Minutes.Count, 6, 7);
    }

    [Fact]
    public void A_few_seconds_at_the_end_are_no_minute_but_still_count()
    {
        var session = Played(310, frames: _ => Frames(600, 100)).Finish(Frames(600, 100), Cool)!;
        Assert.Equal(5, session.Minutes.Count);
        Assert.Equal(310, session.Seconds);
        Assert.Equal(6, Played(330).Finish(null, Cool)!.Minutes.Count);
    }

    [Fact]
    public void Only_heat_counts_as_heat()
    {
        // Held back by a setting on the CPU, not by heat.
        Assert.Equal(0, Played(300, i => Sample(i, limit: 60)).Finish(null, Cool)!.HeatShare);
        Assert.Equal(1, Played(300, i => Sample(i, cpu: 96)).Finish(null, Cool)!.HeatShare);
        Assert.Equal(1, Played(300, i => Sample(i, reasons: GpuClockReasons.HardwareThermal)).Finish(null, Cool)!.HeatShare);

        var power = Played(300, i => Sample(i, reasons: GpuClockReasons.SoftwarePowerCap, used: 15)).Finish(null, Cool)!;
        Assert.Equal((0, 1, 1), (power.HeatShare, power.PowerShare, power.MemoryShare));
    }

    [Fact]
    public void Missing_readings_stay_missing()
    {
        var session = Played(300, i => Sample(i, cpu: null, gpu: null, fan: null, reasons: null)).Finish(null, null)!;
        Assert.Null(session.CpuMaxC);
        Assert.Null(session.GpuAverageC);
        Assert.Null(session.Fps);
        Assert.Null(session.Minutes[0].FanRpm);
        Assert.Equal(0, session.HeatShare);
    }

    [Fact]
    public void The_settings_used_the_longest_are_kept()
    {
        var session = Played(600, setup: m => m < 3 ? Loud : Cool).Finish(null, Cool)!;
        Assert.Equal(Cool, session.Setup);
        Assert.True(session.SetupChanged);

        // A reading that failed is no change.
        Assert.False(Played(600, setup: m => m == 4 ? null : Cool).Finish(null, Cool)!.SetupChanged);
    }

    [Fact]
    public void Sessions_are_kept_newest_first_and_come_back_whole()
    {
        var store = new GameSessionStore(_folder);
        Assert.True(store.Saving);
        Assert.Empty(store.Report().Sessions);
        foreach (var day in new[] { 1, 3, 2 })
        {
            Assert.Null(store.Add(Session(day)));
        }

        foreach (var opened in new[] { store, new GameSessionStore(_folder) })
        {
            var sessions = opened.Report().Sessions;
            Assert.Equal([Session(3).Id, Session(2).Id, Session(1).Id], sessions.Select(s => s.Id));
            Assert.All(sessions, s => Assert.Empty(s.Minutes));
            Assert.Equal(60, Assert.Single(opened.Find(Session(2).Id)!.Minutes).Fps);
        }
    }

    [Fact]
    public void The_oldest_sessions_make_room()
    {
        var store = new GameSessionStore(_folder);
        for (var i = 0; i < GameSessionStore.MaxSessions + 3; i++)
        {
            store.Add(Session(i));
        }

        Assert.Equal(GameSessionStore.MaxSessions, store.Report().Sessions.Count);
        Assert.Equal(GameSessionStore.MaxSessions, Directory.GetFiles(_folder).Length);
        Assert.Null(store.Find(Session(0).Id));
        Assert.NotNull(store.Find(Session(3).Id));
    }

    [Fact]
    public void Sessions_can_be_deleted_one_by_one_or_all()
    {
        var store = new GameSessionStore(_folder);
        store.Add(Session(1));
        store.Add(Session(2));
        store.Add(Session(3));
        Assert.Null(store.Delete(Session(2).Id));
        Assert.Equal(2, store.Report().Sessions.Count);
        Assert.Null(store.Delete(null));
        Assert.Empty(store.Report().Sessions);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"..\games")]
    [InlineData(@"C:\Windows\win")]
    public void Only_saved_sessions_are_read_or_deleted(string? id)
    {
        var store = new GameSessionStore(Path.Combine(_folder, "history"));
        store.Add(Session(1));
        File.WriteAllText(Path.Combine(_folder, "games.json"), "[]");
        Assert.Null(store.Find(id));
        if (id is not null)
        {
            store.Delete(id);
        }

        Assert.True(File.Exists(Path.Combine(_folder, "games.json")));
        Assert.Single(store.Report().Sessions);
    }

    [Fact]
    public void A_damaged_file_is_left_out()
    {
        new GameSessionStore(_folder).Add(Session(1));
        File.WriteAllText(Path.Combine(_folder, "20260101-000000.json"), "{\"id\":");
        File.WriteAllText(Path.Combine(_folder, "20260102-000000.json"), "{}");
        Assert.Single(new GameSessionStore(_folder).Report().Sessions);
    }

    [Fact]
    public void Saving_is_on_until_switched_off_and_stays_off()
    {
        Assert.Null(new GameSessionStore(_folder).SetSaving(false));
        Assert.False(new GameSessionStore(_folder).Saving);
        Assert.False(new GameSessionStore(_folder).Report().Saving);
        Assert.Null(new GameSessionStore(_folder).SetSaving(true));
        Assert.True(new GameSessionStore(_folder).Saving);
    }

    [Fact]
    public void The_history_is_read_by_all_and_changed_only_by_the_tray_app()
    {
        Assert.Contains(AgentProtocol.GameSessions, AgentProtocol.ReadCommands);
        Assert.Contains(AgentProtocol.GameSession, AgentProtocol.ReadCommands);
        Assert.Contains(AgentProtocol.GameSessionDelete, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.GameHistorySet, AgentProtocol.ChangeCommands);
        Assert.True(JsonSerializer.Deserialize<LagStatus>("""{"recording":false,"sampleCount":0,"games":[]}""", AgentProtocol.Json)!.SavesSessions);
    }
}
