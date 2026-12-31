using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class WindowEdgeSnapTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect Work = new(0, 0, 1920, 1040); // 아래 작업표시줄 40
    private static readonly SnapEdges All = new(true, true, true, true);

    private static PixelRect At(int left, int top) => new(left, top, left + 400, top + 200);

    private static WindowEdgeSnap New() => new(attach: 16, release: 8);

    [Fact]
    public void Attaches_within_the_threshold_and_keeps_the_size()
    {
        Assert.Equal(At(0, 500), New().Resolve(At(16, 500), Work, All));
        Assert.Equal(At(17, 500), New().Resolve(At(17, 500), Work, All));
        Assert.Equal(At(1520, 500), New().Resolve(At(1510, 500), Work, All));
    }

    [Fact]
    public void Bottom_edge_stops_above_the_taskbar() =>
        Assert.Equal(At(500, 840), New().Resolve(At(500, 850), Work, All));

    [Fact]
    public void Corner_attaches_on_both_axes() =>
        Assert.Equal(At(0, 0), New().Resolve(At(9, -5), Work, All));

    [Fact]
    public void Releases_after_the_release_distance_and_does_not_grab_again_until_it_left_the_zone()
    {
        WindowEdgeSnap snap = New();
        Assert.Equal(0, snap.Resolve(At(10, 500), Work, All).Left);
        Assert.Equal(0, snap.Resolve(At(0, 500), Work, All).Left);
        Assert.Equal(0, snap.Resolve(At(8, 500), Work, All).Left);
        Assert.Equal(9, snap.Resolve(At(9, 500), Work, All).Left);   // 떨어짐
        Assert.Equal(3, snap.Resolve(At(3, 500), Work, All).Left);   // 아직 구역 안 — 다시 안 붙는다
        Assert.Equal(17, snap.Resolve(At(17, 500), Work, All).Left); // 구역을 벗어남
        Assert.Equal(0, snap.Resolve(At(12, 500), Work, All).Left);  // 이제 다시 붙는다
    }

    [Fact]
    public void Can_be_pushed_past_the_edge()
    {
        WindowEdgeSnap snap = New();
        Assert.Equal(840, snap.Resolve(At(500, 840), Work, All).Top);
        Assert.Equal(840, snap.Resolve(At(500, 848), Work, All).Top);
        Assert.Equal(849, snap.Resolve(At(500, 849), Work, All).Top);
    }

    [Fact]
    public void Attaching_at_the_far_end_of_the_zone_does_not_flicker()
    {
        WindowEdgeSnap snap = New();
        foreach (int left in new[] { 16, 15, 17, 16, 18 })
        {
            Assert.Equal(0, snap.Resolve(At(left, 500), Work, All).Left);
        }
    }

    [Fact]
    public void Does_not_attach_where_another_monitor_continues()
    {
        var right = new PixelRect(1920, 0, 3840, 1080);
        SnapEdges edges = SnapEdges.Free(Monitor, At(1510, 500), new[] { right });
        Assert.Equal(new SnapEdges(true, true, false, true), edges);
        Assert.Equal(At(1510, 500), New().Resolve(At(1510, 500), Work, edges));
    }

    [Fact]
    public void A_neighbour_that_does_not_line_up_with_the_window_leaves_the_edge_free()
    {
        var lowerRight = new PixelRect(1920, 800, 3840, 1880);
        Assert.True(SnapEdges.Free(Monitor, At(1510, 100), new[] { lowerRight }).Right);
        Assert.False(SnapEdges.Free(Monitor, At(1510, 700), new[] { lowerRight }).Right);
    }

    [Fact]
    public void Works_with_negative_coordinates()
    {
        var work = new PixelRect(-1920, -200, 0, 840);
        Assert.Equal(At(-1920, -200), New().Resolve(At(-1910, -190), work, All));
    }
}
