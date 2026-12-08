using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.Data.Tests;

/// <summary>
/// 무적 화면 효과가 읽는 본인 보호 효과 저장소(<see cref="DataManager.OwnerProtectionEnd"/>). 본인 대상만, 계열 토글을
/// 따르고, 사망·슬롯 제거·근성 종료 신호에 끝나며, 버프 오버레이 픽커에서 끈 버프와는 무관해야 한다.
/// </summary>
public sealed class OwnerProtectionTests
{
    private const int Me = 900;
    private const int Ally = 901;
    private const int Salvation = 172700201;  // 구원(효과 종료 시 생명력 회복 단계)
    private const int Barrier = 184400001;    // 결계의 주문
    private const int BarrierAftermath = 184400271; // 결계의 주문 [피해 내성]
    private const int Tenacity = 113800301;   // 근성
    private const long T0 = 2_000_000;

    private static DataManager Self()
    {
        var dm = new DataManager { Clock = () => T0 };
        dm.SaveNickname(Me, "본인", isExecutor: true, server: 3, jobByte: 0);
        return dm;
    }

    private static long? End(DataManager dm, long at, bool s = true, bool b = true, bool t = true) =>
        dm.OwnerProtectionEnd(at, s, b, t);

    [Fact]
    public void A_protection_buff_on_me_reports_its_expiry()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Me, Salvation, T0, T0 + 4_000, 4_000, actorId: Ally, level: 0, slot: 40);

        Assert.Equal(T0 + 4_000, End(dm, T0 + 100));
        Assert.Null(End(dm, T0 + 4_000)); // 만료 시각 = 끝
    }

    [Fact]
    public void The_same_buff_on_a_party_member_is_not_mine()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Ally, Salvation, T0, T0 + 4_000, 4_000, actorId: Me, level: 0, slot: 40);

        Assert.Null(End(dm, T0 + 100));
    }

    [Fact]
    public void Family_toggles_filter_and_the_latest_enabled_expiry_wins()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Me, Barrier, T0, T0 + 3_000, 3_000, actorId: Ally, level: 0, slot: 41);
        dm.SaveUseBuff(Me, Tenacity, T0, T0 + 6_000, 6_000, actorId: Me, level: 0, slot: 42);

        Assert.Equal(T0 + 6_000, End(dm, T0 + 100));
        Assert.Equal(T0 + 3_000, End(dm, T0 + 100, t: false));
        Assert.Null(End(dm, T0 + 100, b: false, t: false));
    }

    [Fact]
    public void Aftermath_buffs_never_count_as_protection()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Me, BarrierAftermath, T0, T0 + 10_000, 10_000, actorId: Ally, level: 0, slot: 43);
        dm.SaveUseBuff(Me, ProtectionBuffs.TenacityAftermathCode, T0, T0 + 10_000, 10_000, actorId: Me, level: 0, slot: 44);

        Assert.Null(End(dm, T0 + 100));
    }

    [Fact]
    public void Tenacity_ends_when_its_aftermath_buff_lands()
    {
        // 근성 후속 내성 버프(113800091)가 걸렸다 = 무적은 이미 끝났다. 선언 만료까지 빛나면 "아직 무적"으로 오독된다.
        DataManager dm = Self();
        dm.SaveUseBuff(Me, Tenacity, T0, T0 + 6_000, 6_000, actorId: Me, level: 0, slot: 42);

        dm.SaveUseBuff(Me, ProtectionBuffs.TenacityAftermathCode, T0 + 2_500, T0 + 12_500, 10_000, actorId: Me, level: 0, slot: 45);

        Assert.Null(End(dm, T0 + 2_600));
    }

    [Fact]
    public void A_stale_aftermath_does_not_cut_a_newer_tenacity()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Me, Tenacity, T0 + 5_000, T0 + 11_000, 6_000, actorId: Me, level: 0, slot: 42);

        // 앞선 근성의 후속 효과가 새 근성보다 이른 시작 시각으로 늦게 도착했다.
        dm.SaveUseBuff(Me, ProtectionBuffs.TenacityAftermathCode, T0 + 4_000, T0 + 14_000, 10_000, actorId: Me, level: 0, slot: 45);

        Assert.Equal(T0 + 11_000, End(dm, T0 + 6_000));
    }

    [Fact]
    public void A_slot_removal_ends_the_protection_early()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Me, Salvation, T0, T0 + 4_000, 4_000, actorId: Ally, level: 0, slot: 40);

        dm.RemoveBuffSlots(Me, new[] { 40 }, T0 + 1_000);

        Assert.Null(End(dm, T0 + 1_100));
    }

    [Fact]
    public void Own_death_clears_it()
    {
        DataManager dm = Self();
        dm.SaveUseBuff(Me, Salvation, T0, T0 + 4_000, 4_000, actorId: Ally, level: 0, slot: 40);

        dm.SaveEntityDeath(Me, T0 + 1_000);

        Assert.Null(End(dm, T0 + 1_100));
    }

    [Fact]
    public void Hiding_the_buff_icon_in_the_picker_does_not_hide_the_screen_effect()
    {
        // 버프 오버레이에서 구원 아이콘을 꺼 둔 사용자에게도 무적 화면 효과는 그대로 떠야 한다.
        DataManager dm = Self();
        dm.SetHiddenBuffBases(new[] { 17270000 });
        dm.SaveUseBuff(Me, Salvation, T0, T0 + 4_000, 4_000, actorId: Ally, level: 0, slot: 40);

        Assert.DoesNotContain(dm.ActiveOwnerBuffs(T0 + 100), b => b.Code == 17270000);
        Assert.Equal(T0 + 4_000, End(dm, T0 + 100));
    }

    [Fact]
    public void Changes_raise_the_event()
    {
        DataManager dm = Self();
        int raised = 0;
        dm.OwnerProtectionChanged += () => raised++;

        dm.SaveUseBuff(Me, Salvation, T0, T0 + 4_000, 4_000, actorId: Ally, level: 0, slot: 40);
        dm.SaveUseBuff(Me, 117800071, T0, T0 + 4_000, 4_000, actorId: Me, level: 0, slot: 41); // 무관한 버프
        dm.RemoveBuffSlots(Me, new[] { 40 }, T0 + 1_000);

        Assert.Equal(2, raised);
    }
}
