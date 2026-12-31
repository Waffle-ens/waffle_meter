using WaffleMeter.App.Core;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class UptimeGapsTests
{
    // 활동 0–3, 공백 3–10, 무적 10–20, 공백 20–30, 활동 30–36, 공백 36–43, 활동 43–46, 공백 46–47, 활동 47–50.
    private static readonly AttackUptime Sample =
        AttackUptime.Build(50_000, [0, 30_000, 33_000, 43_000, 47_000], [10_000, 20_000]);

    [Fact]
    public void Lists_gaps_longest_first_then_earliest()
    {
        Assert.Equal(
            [new UptimeGap(20_000, 30_000), new UptimeGap(3_000, 10_000), new UptimeGap(36_000, 43_000), new UptimeGap(46_000, 47_000)],
            UptimeGaps.Longest(Sample));
        Assert.Empty(UptimeGaps.Longest(null));
        Assert.Equal(Sample.LongestGapMs, UptimeGaps.Longest(Sample)[0].LengthMs);
    }

    [Fact]
    public void Finds_the_gap_under_the_cursor_with_a_little_slack()
    {
        Assert.Equal(new UptimeGap(3_000, 10_000), UptimeGaps.At(Sample, 5_000, 0));
        Assert.Null(UptimeGaps.At(Sample, 15_000, 500));                                       // 무적은 공백이 아니다
        Assert.Null(UptimeGaps.At(Sample, 45_000, 500));
        Assert.Equal(new UptimeGap(46_000, 47_000), UptimeGaps.At(Sample, 45_000, 1_500));     // 43에 끝난 것보다 가깝다
    }

    [Fact]
    public void Zoom_pads_five_seconds_and_stays_inside_the_fight()
    {
        Assert.Equal((15_000, 35_000), UptimeGaps.Zoom(new UptimeGap(20_000, 30_000), 50_000));
        Assert.Equal((0, 15_000), UptimeGaps.Zoom(new UptimeGap(3_000, 10_000), 50_000));
        Assert.Equal((41_000, 50_000), UptimeGaps.Zoom(new UptimeGap(46_000, 47_000), 50_000));
    }

    [Fact]
    public void Texts_read_as_clock_and_seconds()
    {
        var gap = new UptimeGap(65_200, 78_250);

        Assert.Equal("1:05 – 1:18", gap.RangeText);
        Assert.Equal("13.1초", gap.LengthText);
    }
}
