using ControlDeck.Core.Panel;

namespace ControlDeck.Core.Tests;

public class WindowCoverTests
{
    private static readonly ScreenArea Window = new(100, 100, 500, 400);

    [Fact]
    public void Nothing_in_front_hides_nothing() => Assert.False(WindowCover.Hides(Window, []));

    [Fact]
    public void A_full_screen_game_hides_it() => Assert.True(WindowCover.Hides(Window, [new(0, 0, 1920, 1080)]));

    [Fact]
    public void A_window_of_the_same_size_hides_it() => Assert.True(WindowCover.Hides(Window, [Window]));

    [Theory]
    [InlineData(101, 100, 500, 400)]
    [InlineData(100, 101, 500, 400)]
    [InlineData(100, 100, 499, 400)]
    [InlineData(100, 100, 500, 399)]
    public void One_line_in_sight_is_enough_to_stay_up_to_date(int left, int top, int right, int bottom) =>
        Assert.False(WindowCover.Hides(Window, [new(left, top, right, bottom)]));

    [Fact]
    public void Two_windows_side_by_side_hide_it_together() =>
        Assert.True(WindowCover.Hides(Window, [new(0, 0, 300, 1080), new(300, 0, 1920, 1080)]));

    [Fact]
    public void A_gap_between_two_windows_shows_it() =>
        Assert.False(WindowCover.Hides(Window, [new(0, 0, 300, 1080), new(301, 0, 1920, 1080)]));

    [Fact]
    public void A_hole_in_the_middle_shows_it() =>
        Assert.False(WindowCover.Hides(Window, [new(0, 0, 1920, 200), new(0, 300, 1920, 1080), new(0, 200, 250, 300), new(350, 200, 1920, 300)]));

    [Fact]
    public void Four_overlapping_windows_hide_it_in_any_order()
    {
        ScreenArea[] four = [new(0, 0, 320, 260), new(290, 0, 900, 260), new(0, 240, 320, 900), new(290, 240, 900, 900)];
        Assert.True(WindowCover.Hides(Window, four));
        Assert.True(WindowCover.Hides(Window, four.Reverse()));
    }

    [Fact]
    public void A_window_on_another_screen_hides_nothing() => Assert.False(WindowCover.Hides(Window, [new(1920, 0, 3840, 1080)]));

    [Fact]
    public void An_empty_window_in_front_hides_nothing() => Assert.False(WindowCover.Hides(Window, [new(200, 200, 200, 300)]));

    [Fact]
    public void A_window_without_a_size_is_not_called_hidden() => Assert.False(WindowCover.Hides(default, [new(0, 0, 1920, 1080)]));
}
