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

    [Fact]
    public void Logging_in_shows_it_for_one_delay()
    {
        CombatVisibilityGate g = Idle();
        g.OnCharacter(null, 0, 0, 0, Hidden);
        Assert.False(Show(g, Hidden));

        g.OnCharacter("가", 1001, Hidden, 0, Hidden);
        Assert.True(Show(g, Hidden + 9_999));
        g.OnCharacter("가", 1001, Hidden, 0, Hidden + 10_000); // 폴마다 같은 값이 온다
        Assert.False(Show(g, Hidden + 10_000));
    }

    [Theory]
    [InlineData("나", 1001, true)]  // 다른 캐릭터
    [InlineData("가", 1002, true)]  // 다른 서버의 같은 이름
    [InlineData("가", 1001, false)] // 맵을 옮겨 새로 등록됐을 뿐
    [InlineData("가", -1, false)]   // 서버를 못 읽었다
    [InlineData(" ", 1001, false)]
    public void Only_a_different_character_shows_it_again(string name, int server, bool shown)
    {
        CombatVisibilityGate g = Idle();
        g.OnCharacter("가", 1001, Hidden, 0, Hidden);
        long later = Hidden + 60_000;
        Assert.False(Show(g, later));
        g.OnCharacter(name, server, later, 0, later);
        Assert.Equal(shown, Show(g, later));
    }

    [Fact]
    public void An_unread_server_does_not_forget_the_known_one()
    {
        CombatVisibilityGate g = Idle();
        g.OnCharacter("가", 1001, Hidden, 0, Hidden);
        g.OnCharacter("가", -1, Hidden + 1, 0, Hidden + 1);
        long later = Hidden + 60_000;
        g.OnCharacter("가", 1001, later, 0, later);
        Assert.False(Show(g, later));
        g.OnCharacter("가", 1002, later, 0, later);
        Assert.True(Show(g, later));
    }

    [Fact]
    public void Coming_back_through_character_select_shows_the_same_character_once_it_enters()
    {
        CombatVisibilityGate g = Idle();
        g.OnCharacter("가", 1001, Hidden, 0, Hidden);
        long lobby = Hidden + 60_000, enter = lobby + 20_000;
        g.OnCharacter("가", 1001, Hidden, lobby, lobby); // 아직 고르는 중
        Assert.False(Show(g, lobby));
        g.OnCharacter("가", 1001, enter, lobby, enter);
        Assert.True(Show(g, enter));

        long move = enter + 60_000;                      // 그 뒤의 맵 이동은 접속이 아니다
        g.OnCharacter("가", 1001, move, lobby, move);
        Assert.False(Show(g, move));
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(10, 10)]
    [InlineData(999, 60)]
    public void Delay_is_clamped(int stored, int expected) => Assert.Equal(expected, CombatVisibilityGate.ClampDelay(stored));
}
