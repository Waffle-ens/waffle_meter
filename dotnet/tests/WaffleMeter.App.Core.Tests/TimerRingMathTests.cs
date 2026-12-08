using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>버프 링·쿨 파이 프레임 보간 규칙.</summary>
public sealed class TimerRingMathTests
{
    [Theory]
    [InlineData(10_000, 20_000, 0, 0.5)]
    [InlineData(10_000, 20_000, 5_000, 0.25)]
    [InlineData(10_000, 20_000, 10_000, 0.0)]
    [InlineData(10_000, 20_000, 99_000, 0.0)]   // 스냅샷 뒤 한참 — 음수로 안 간다
    [InlineData(10_000, 20_000, -500, 0.5)]     // 시계가 거꾸로 가도 늘지 않는다
    [InlineData(30_000, 20_000, 0, 1.0)]        // 잔여 > 전체(갱신 직후 어긋남) — 1로 자른다
    public void Progress_InterpolatesFromSnapshot(long remaining, long total, double elapsed, double expected)
    {
        Assert.Equal(expected, TimerRingMath.Progress(remaining, total, elapsed), 9);
    }

    [Fact]
    public void Progress_UnknownTotal_IsFull()
    {
        Assert.Equal(1.0, TimerRingMath.Progress(5_000, 0, 1_000));
    }

    [Fact]
    public void Step_ZeroOnlyWhenDone()
    {
        Assert.Equal(0, TimerRingMath.Step(0));
        Assert.Equal(1, TimerRingMath.Step(1e-6)); // 조금이라도 남았으면 한 칸
        Assert.Equal(TimerRingMath.StepsPerTurn, TimerRingMath.Step(1.0));
        Assert.Equal(TimerRingMath.StepsPerTurn / 2, TimerRingMath.Step(0.5));
    }

    [Fact]
    public void Step_IsMonotonicOverACountdown()
    {
        int last = int.MaxValue;
        int changes = 0;
        for (double t = 0; t <= 10_000; t += 33.3)
        {
            int s = TimerRingMath.Step(TimerRingMath.Progress(10_000, 10_000, t));
            Assert.True(s <= last);
            if (s != last)
            {
                changes++;
            }

            last = s;
        }

        // 10초 쿨은 최대 180칸 → 30fps 로 보간해도 기하를 다시 만드는 횟수는 칸 수를 넘지 않는다.
        Assert.InRange(changes, 170, TimerRingMath.StepsPerTurn + 1);
    }

    [Fact]
    public void FrameThrottle_CapsA60HzCallbackAt30()
    {
        var t = new FrameThrottle(30);
        int ran = 0;
        for (int i = 0; i < 600; i++) // 60Hz × 10초
        {
            if (t.ShouldRun(i / 60.0))
            {
                ran++;
            }
        }

        Assert.InRange(ran, 295, 305);
    }

    [Fact]
    public void FrameThrottle_CapsA144HzCallbackAt30()
    {
        var t = new FrameThrottle(30);
        int ran = 0;
        for (int i = 0; i < 1440; i++) // 144Hz × 10초
        {
            if (t.ShouldRun(i / 144.0))
            {
                ran++;
            }
        }

        Assert.InRange(ran, 285, 305);
    }

    [Fact]
    public void FrameThrottle_DoesNotBurstAfterAStall()
    {
        var t = new FrameThrottle(30);
        Assert.True(t.ShouldRun(0));
        Assert.True(t.ShouldRun(5.0));   // 5초 멈췄다 돌아옴
        Assert.False(t.ShouldRun(5.01)); // 밀린 프레임을 몰아서 돌리지 않는다
    }
}
