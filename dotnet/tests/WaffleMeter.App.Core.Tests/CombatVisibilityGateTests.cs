using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class CombatVisibilityGateTests
{
    private const long T0 = 1_000_000;
    private const long Hidden = T0 + 60_000;

    private static bool Show(CombatVisibilityGate g, long now, bool enabled = true, bool hold = false) =>
        g.ShouldShow(enabled, 10, hold, now);

    /// <summary>옵션을 켠 채 한참 지나 자동으로 숨은 상태.</summary>
    private static CombatVisibilityGate Idle()
    {
        var g = new CombatVisibilityGate(T0);
        Assert.True(Show(g, T0));
        Assert.False(Show(g, Hidden));
        return g;
    }

    [Fact]
    public void Off_never_hides()
    {
        var g = new CombatVisibilityGate(T0);
        Assert.True(Show(g, T0 + 3_600_000, enabled: false));
    }

    [Fact]
    public void Shows_when_combat_starts_and_hides_after_the_delay()
    {
        CombatVisibilityGate g = Idle();
        long hit = Hidden + 5_000;
        g.OnCombatActivity(hit);
        Assert.True(Show(g, hit));
        Assert.True(Show(g, hit + 1_500 + 9_999));
        Assert.False(Show(g, hit + 1_500 + 10_000));
    }

    [Fact]
    public void A_report_that_repeats_the_same_finished_battle_does_not_bring_it_back()
    {
        CombatVisibilityGate g = Idle();
        long hit = Hidden + 5_000;
        g.OnCombatActivity(hit);
        long later = hit + 20_000;
        g.OnCombatActivity(hit);
        g.OnCombatActivity(hit - 100_000);
        Assert.False(Show(g, later));
    }

    [Fact]
    public void Starting_up_or_turning_it_on_gives_one_delay_before_hiding()
    {
        var g = new CombatVisibilityGate(T0);
        Assert.True(Show(g, T0 + 500_000));
        Assert.True(Show(g, T0 + 509_999));
        Assert.False(Show(g, T0 + 510_000));

        Assert.True(Show(g, T0 + 600_000, enabled: false));
        Assert.True(Show(g, T0 + 700_000));
        Assert.False(Show(g, T0 + 710_000));
    }

    [Fact]
    public void Shown_by_the_user_stays_until_the_next_fight_ends()
    {
        CombatVisibilityGate g = Idle();
        g.OnShownByUser(Hidden);
        Assert.True(Show(g, Hidden + 3_600_000));

        long hit = Hidden + 3_700_000;
        g.OnCombatActivity(hit);
        Assert.True(Show(g, hit + 5_000));
        Assert.False(Show(g, hit + 11_500));
    }

    [Fact]
    public void Shown_by_the_user_is_not_cancelled_by_a_hit_from_before_it()
    {
        CombatVisibilityGate g = Idle();
        g.OnShownByUser(Hidden + 1_000);
        g.OnCombatActivity(Hidden + 900);
        Assert.True(Show(g, Hidden + 60_000));
    }

    [Fact]
    public void Hold_keeps_it_and_the_delay_starts_when_the_hold_ends()
    {
        CombatVisibilityGate g = Idle();
        Assert.True(Show(g, Hidden + 100_000, hold: true));
        Assert.True(Show(g, Hidden + 109_999));
        Assert.False(Show(g, Hidden + 110_000));
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(10, 10)]
    [InlineData(999, 60)]
    public void Delay_is_clamped(int stored, int expected) => Assert.Equal(expected, CombatVisibilityGate.ClampDelay(stored));
}
