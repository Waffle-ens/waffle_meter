using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class MotionTrackTests
{
    [Fact]
    public void It_starts_at_the_old_value_and_lands_exactly_on_the_new_one()
    {
        var track = new MotionTrack();
        track.Snap(0.1);
        track.Retarget(0.3, 1_000, 200);

        Assert.Equal(0.1, track.At(1_000), 9);
        Assert.InRange(track.At(1_050), 0.2, 0.299); // ease-out: 4분의 1 지점에서 이미 절반을 넘는다
        Assert.True(track.IsRunning(1_199));
        Assert.False(track.IsRunning(1_200));
        Assert.Equal(0.3, track.At(1_200)); // 근사값이 아니라 그 값
    }

    [Fact]
    public void Turning_mid_flight_continues_from_what_is_on_screen()
    {
        var track = new MotionTrack();
        track.Snap(0);
        track.Retarget(100, 0, 200);
        double seen = track.At(80);
        track.Retarget(20, 80, 200);

        Assert.Equal(seen, track.At(80), 9);
        Assert.Equal(20, track.At(280));
    }

    [Fact]
    public void Repainting_the_same_target_does_not_restart_the_motion()
    {
        var track = new MotionTrack();
        track.Snap(0);
        track.Retarget(100, 0, 200);
        track.Retarget(100, 150, 200);

        Assert.False(track.IsRunning(200));
        Assert.Equal(100, track.At(200));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_value_that_cannot_be_blended_is_placed_directly(double bad)
    {
        var track = new MotionTrack();
        track.Snap(5);
        track.Retarget(bad, 0, 200);
        Assert.Equal(bad, track.At(10));
        track.Retarget(7, 20, 200);
        Assert.Equal(7, track.At(30));
    }

    [Theory]
    [InlineData(MeterMotionTiming.MinRefreshIntervalMs)]
    [InlineData(500)]
    [InlineData(1000)]
    public void Every_motion_settles_before_the_next_refresh(int interval)
    {
        Assert.True(MeterMotionTiming.ValueMs(interval) < interval);
        Assert.True(MeterMotionTiming.RankMs(9, interval) < interval);
        Assert.True(MeterMotionTiming.BossMs(1, interval) < interval);
    }

    [Fact]
    public void Farther_moves_take_longer_within_limits()
    {
        Assert.Equal(180, MeterMotionTiming.RankMs(1, 500));
        Assert.Equal(180, MeterMotionTiming.RankMs(-1, 500));
        Assert.Equal(280, MeterMotionTiming.RankMs(9, 500));
        Assert.Equal(350, MeterMotionTiming.BossMs(0.5, 500));
    }

    [Theory]
    [InlineData(7, 7, 0.8, 0.7, true)]
    [InlineData(7, 7, 0.7, 0.8, false)] // 회복·재시도
    [InlineData(7, 8, 0.8, 0.7, false)] // 다른 보스
    [InlineData(0, 0, 0.8, 0.7, false)] // 대상 없음
    [InlineData(7, 7, 0.7, 0.7, false)]
    public void Boss_hp_flows_only_downwards_on_the_same_target(int before, int after, double from, double to, bool flows) =>
        Assert.Equal(flows, MeterMotionTiming.BossFlows(before, after, from, to));
}
