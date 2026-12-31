using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public class OverlayLayoutTests
{
    private static readonly LayoutRect Screen = new(0, 0, 1920, 1080);

    private static OverlayLayoutItem Fixed(string id, double x, double y, double w, double h) => new()
    {
        Id = id, Name = id, Start = new LayoutRect(x, y, w, h), DefaultX = 60, DefaultY = 200,
    };

    private static OverlayLayoutItem Memo(bool following, double x = 900, double y = 500) => new()
    {
        Id = "memo", Name = "메모", Start = new LayoutRect(x, y, 200, 100),
        Follow = meter => (meter.Right + 8, meter.Y + 80), StartFollowing = following,
    };

    private static OverlayLayout Layout(params OverlayLayoutItem[] items) => new(items, [Screen]);

    [Theory]
    [InlineData(105, 100, 100.0)] // 왼쪽끼리
    [InlineData(605, 600, 600.0)] // 내 왼쪽이 상대 오른쪽에
    [InlineData(397, 400, 600.0)] // 오른쪽끼리
    [InlineData(253, 250, 350.0)] // 중앙끼리
    [InlineData(109, 109, null)]  // 임계 밖
    public void Edges_snap_to_edges_and_centres_to_centres(double x, double expected, double? guide)
    {
        OverlaySnap.Result r = OverlaySnap.Resolve(new LayoutRect(x, 500, 200, 40), [new LayoutRect(100, 100, 500, 300)]);
        Assert.Equal(expected, r.X);
        Assert.Equal(guide, r.GuideX);
        Assert.Null(r.GuideY);
    }

    [Theory]
    [InlineData(0, 0, 1.0, 1.0)]
    [InlineData(-1920, -200, 1.0, 1.0)] // 왼쪽 위에 모니터가 더 있다
    [InlineData(-1920, 0, 1.5, 1.0)]    // 배치 화면과 창의 배율이 다르다
    [InlineData(0, 0, 1.25, 1.25)]
    public void Window_positions_survive_the_round_trip(int ox, int oy, double scale, double windowScale)
    {
        var space = new LayoutSpace(ox, oy, scale);
        LayoutRect r = space.FromWindow(333, 77, 490, 300, windowScale);
        Assert.Equal((333.0, 77.0), space.ToWindow(r, windowScale));
        Assert.Equal(490 * windowScale, r.W * scale, 6);
        Assert.Equal(new LayoutRect(0, 0, 1920 / scale, 1080 / scale), space.FromPixels(ox, oy, 1920, 1080));
    }

    [Fact]
    public void The_nearest_line_wins()
    {
        OverlaySnap.Result r = OverlaySnap.Resolve(
            new LayoutRect(100, 0, 50, 50), [new LayoutRect(106, 400, 10, 10), new LayoutRect(98, 400, 300, 10)]);
        Assert.Equal(98, r.X);
    }

    [Fact]
    public void A_snapped_item_lets_go_when_the_cursor_moves_on()
    {
        OverlayLayoutItem meter = Fixed("meter", 100, 100, 490, 300), buff = Fixed("buff", 700, 700, 200, 48);
        OverlayLayout layout = Layout(meter, buff);
        Assert.Equal(100, layout.Drag(buff, 104, 700, snap: true).X);
        Assert.Equal(100, buff.Rect.X);
        layout.Drag(buff, 112, 700, snap: true);
        Assert.Equal(112, buff.Rect.X);
        layout.Drag(buff, 104, 700, snap: false);
        Assert.Equal(104, buff.Rect.X);
    }

    [Fact]
    public void An_item_never_leaves_the_screen_and_shows_no_guide_it_does_not_touch()
    {
        OverlayLayoutItem meter = Fixed("meter", 100, 100, 490, 300), buff = Fixed("buff", 700, 700, 200, 48);
        OverlayLayout layout = Layout(meter, buff);
        OverlaySnap.Result r = layout.Drag(buff, 5000, -300, snap: false);
        Assert.Equal((1720, 0), (buff.Rect.X, buff.Rect.Y));
        Assert.Null(r.GuideX);
    }

    [Fact]
    public void An_item_crosses_to_the_next_monitor_once_its_centre_does()
    {
        OverlayLayoutItem meter = Fixed("meter", 100, 100, 200, 100);
        var layout = new OverlayLayout([meter], [Screen, new LayoutRect(1920, 0, 1280, 1024)]);
        layout.Drag(meter, 1800, 100, snap: false);
        Assert.Equal(1720, meter.Rect.X);
        layout.Drag(meter, 1830, 100, snap: false);
        Assert.Equal(1920, meter.Rect.X);
    }

    [Fact]
    public void A_window_that_was_never_placed_follows_the_meter_without_counting_as_a_change()
    {
        OverlayLayoutItem meter = Fixed("meter", 100, 100, 490, 300), memo = Memo(following: true);
        OverlayLayout layout = Layout(meter, memo);
        Assert.Equal((598, 180), (memo.Rect.X, memo.Rect.Y));
        layout.Drag(meter, 300, 200, snap: true);
        Assert.Equal((798, 280), (memo.Rect.X, memo.Rect.Y));
        Assert.True(meter.Changed);
        Assert.False(memo.Changed);
    }

    [Fact]
    public void Moving_a_follower_pins_it_and_reset_lets_it_follow_again()
    {
        OverlayLayoutItem meter = Fixed("meter", 100, 100, 490, 300), memo = Memo(following: true);
        OverlayLayout layout = Layout(meter, memo);
        layout.Select(memo);
        layout.Nudge(1, 0);
        Assert.True(memo.Changed);
        Assert.False(memo.Following);
        layout.ResetToDefault(memo);
        Assert.False(layout.Changed);

        OverlayLayoutItem placed = Memo(following: false);
        layout = Layout(Fixed("meter", 100, 100, 490, 300), placed);
        Assert.Equal(900, placed.Rect.X);
        layout.ResetToDefault(placed);
        Assert.True(placed.Changed);
        Assert.Equal(598, placed.Rect.X);
    }

    [Fact]
    public void Nudging_moves_whole_pixels_and_coming_back_is_no_change()
    {
        OverlayLayoutItem meter = Fixed("meter", 100, 100, 490, 300);
        OverlayLayout layout = Layout(meter);
        layout.Nudge(1, 0); // 고른 것이 없으면 아무 일도 없다
        Assert.False(layout.Changed);
        layout.Select(meter);
        layout.Nudge(10, -1);
        Assert.Equal((110, 99), (meter.Rect.X, meter.Rect.Y));
        layout.Nudge(-10, 1);
        Assert.False(layout.Changed);
        layout.ResetToDefault(meter);
        Assert.Equal((60, 200), (meter.Rect.X, meter.Rect.Y));
    }

    [Fact]
    public void Selection_goes_round_in_both_directions()
    {
        OverlayLayoutItem a = Fixed("a", 0, 0, 10, 10), b = Fixed("b", 0, 0, 10, 10);
        OverlayLayout layout = Layout(a, b);
        layout.SelectNext(back: false);
        Assert.Same(a, layout.Selected);
        layout.SelectNext(back: true);
        Assert.Same(b, layout.Selected);
        layout.SelectNext(back: false);
        Assert.Same(a, layout.Selected);
        layout.Select(null);
        layout.SelectNext(back: true);
        Assert.Same(b, layout.Selected);
    }

    [Fact]
    public void A_tag_goes_where_it_hides_nothing()
    {
        var cooldown = new LayoutRect(760, 790, 336, 48);
        var buff = new LayoutRect(760, 736, 240, 48);
        Assert.Equal(new LayoutRect(760, 844, 120, 24), OverlayTag.Place(cooldown, 120, 24, [buff], Screen));
        Assert.Equal(new LayoutRect(760, 706, 120, 24), OverlayTag.Place(buff, 120, 24, [cooldown], Screen));

        var top = new LayoutRect(0, 0, 300, 1080); // 위아래 모두 화면 밖
        Assert.Equal(306, OverlayTag.Place(top, 120, 24, [], Screen).X);
        Assert.Equal(0, OverlayTag.Place(top, 120, 24, [new LayoutRect(300, 0, 400, 400)], Screen).X);
    }
}
