using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class DpsCurveTests
{
    // 벽시계 100.7초에 시작해 20초 뒤에 끝난다: 첫 칸은 0.3초, 끝 칸은 0.7초다.
    private const long Start = 100_700;
    private const long End = 120_700;

    private static long[] Flat(int slots, long value) => Enumerable.Repeat(value, slots).ToArray();

    [Fact]
    public void Slot_times_run_on_elapsed_seconds_and_stop_at_the_end()
    {
        double[] t = DpsCurve.SlotTimes(21, Start, End);

        Assert.Equal(0.3, t[0], 6);
        Assert.Equal(1.3, t[1], 6);
        Assert.Equal(20.0, t[20], 6);
    }

    [Fact]
    public void Cumulative_ends_on_the_meter_dps()
    {
        DpsCurve c = DpsCurve.Build(Flat(21, 1_000), Start, End, DpsCurveMode.Cumulative);

        Assert.Equal(21_000 / 20.0, c.Values[^1], 6);
        Assert.Equal(c.Average, c.Values[^1], 6);
    }

    [Fact]
    public void Recent_ten_divides_by_elapsed_time_early_on()
    {
        DpsCurve c = DpsCurve.Build(Flat(21, 1_000), Start, End, DpsCurveMode.RecentTen);

        Assert.Equal(5_000 / 4.3, c.Values[4], 6);   // 4.3초 흘렀다 — 10으로 나누지 않는다
        Assert.Equal(1_000, c.Values[15], 6);        // 꽉 찬 10초
        Assert.Equal(10_000 / 9.7, c.Values[20], 6); // 끝 칸은 0.7초짜리다
    }

    [Fact]
    public void Recent_ten_forgets_damage_older_than_ten_seconds()
    {
        long[] burst = Flat(30, 0);
        burst[2] = 50_000;
        DpsCurve c = DpsCurve.Build(burst, 100_000, 130_000, DpsCurveMode.RecentTen);

        Assert.Equal(5_000, c.Values[11], 6);
        Assert.Equal(0, c.Values[12], 6);
    }

    [Fact]
    public void The_first_sliver_of_a_second_does_not_explode()
    {
        DpsCurve c = DpsCurve.Build([5_000, 0, 0], 100_950, 102_950, DpsCurveMode.Cumulative);

        Assert.Equal(5_000, c.Values[0], 6);
    }

    [Fact]
    public void Three_second_buckets_share_one_value_and_draw_one_point()
    {
        DpsCurve c = DpsCurve.Build([300, 0, 0, 0, 0, 0, 900], 100_000, 107_000, DpsCurveMode.ThreeSeconds);

        Assert.Equal([100, 100, 100, 0, 0, 0, 900], c.Values);
        Assert.Equal([(1.5, 100.0), (4.5, 0.0), (6.5, 900.0)], c.Points);
    }

    [Fact]
    public void Scale_ignores_the_opening_spike_of_a_long_fight_only()
    {
        long[] series = Flat(30, 1_000);
        series[0] = 90_000;
        DpsCurve longFight = DpsCurve.Build(series, 100_000, 130_000, DpsCurveMode.Cumulative);
        DpsCurve shortFight = DpsCurve.Build(series[..8], 100_000, 108_000, DpsCurveMode.Cumulative);

        Assert.Equal(longFight.Values[9], DpsCurve.ScaleTop([longFight], DpsCurveMode.Cumulative), 6);
        Assert.Equal(90_000, DpsCurve.ScaleTop([shortFight], DpsCurveMode.Cumulative), 6);
        Assert.Equal(1.0, DpsCurve.ScaleTop([], DpsCurveMode.RecentTen));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(1.7, 1)]
    [InlineData(1.9, 2)]
    [InlineData(99, 20)]
    public void Picks_the_nearest_slot(double sec, int slot) =>
        Assert.Equal(slot, DpsCurve.SlotAt(DpsCurve.SlotTimes(21, Start, End), sec));

    [Fact]
    public void No_slots_means_no_slot() => Assert.Equal(-1, DpsCurve.SlotAt([], 3));

    [Fact]
    public void Ranks_by_dps_at_the_pinned_second_and_keeps_ties_in_order()
    {
        DpsCurve Curve(params long[] v) => DpsCurve.Build(v, 100_000, 100_000 + v.Length * 1000, DpsCurveMode.RecentTen);
        DpsCurve[] curves = [Curve(1_000, 1_000, 1_000), Curve(1_000, 9_000, 0), Curve(1_000, 0, 20_000), Curve()];

        Assert.Equal([0, 1, 2, 3], DpsCurve.RankAt(curves, 0));
        Assert.Equal([1, 0, 2, 3], DpsCurve.RankAt(curves, 1));
        Assert.Equal([2, 1, 0, 3], DpsCurve.RankAt(curves, 2));
    }
}
