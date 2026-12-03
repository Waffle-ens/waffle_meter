using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.Data.Tests;

/// <summary>
/// 모든 속성 증폭(스탯 188)의 전투 시간가중 평균. 계산기 <c>aa</c> 칸은 순간값이 아니라 이 평균을 받는다 —
/// 버프로만 생기는 값이라 순간값은 마을 0, 감응 순간 35%처럼 흔들린다.
/// </summary>
public sealed class AttributeAmplifyTimelineTests
{
    private const int Aa = PlayerStatIds.AttributeAmplifyAllPercent;
    private const int Owner = 165;

    private static PlayerStatStore OwnedStore()
    {
        var store = new PlayerStatStore();
        store.SetOwner(Owner, resetSheet: false);
        return store;
    }

    private static void Delta(PlayerStatStore store, long at, params (int, int)[] stats) =>
        store.Accept(Owner, stats, fullSnapshot: false, arrivedAt: at);

    [Fact]
    public void Step_values_are_integrated_over_the_battle_window()
    {
        // 정밀 5% 상시, 감응 20% 가 전투 10초 중 4초 동안 켜짐 → (5×6 + 25×4)/10 = 13%
        PlayerStatStore store = OwnedStore();
        Delta(store, 0, (Aa, 500));
        Delta(store, 3_000, (Aa, 2_500));
        Delta(store, 7_000, (Aa, 500));

        double? avg = store.TimeWeightedPercent(Aa, 1_000, 11_000);

        Assert.Equal(13.0, avg!.Value, 6);
    }

    [Fact]
    public void A_delta_without_the_stat_does_not_change_it()
    {
        PlayerStatStore store = OwnedStore();
        Delta(store, 0, (Aa, 1_000));
        Delta(store, 5_000, (PlayerStatIds.Attack, 3_000)); // 188 없음 = 안 바뀜

        Assert.Equal(10.0, store.TimeWeightedPercent(Aa, 0, 10_000)!.Value, 6);
    }

    [Fact]
    public void A_full_snapshot_without_the_stat_means_zero()
    {
        // 스냅샷은 시트를 통째로 갈아 끼운다 — 거기 없는 스탯은 꺼진 것이다.
        PlayerStatStore store = OwnedStore();
        Delta(store, 0, (Aa, 2_000));
        store.Accept(0, new[] { (PlayerStatIds.Attack, 3_000) }, fullSnapshot: true, arrivedAt: 5_000);

        Assert.Equal(10.0, store.TimeWeightedPercent(Aa, 0, 10_000)!.Value, 6);
    }

    [Fact]
    public void A_job_that_never_had_the_stat_gets_null()
    {
        // 검성·수호성·살성·호법성: 스냅샷에 188 이 없고 끝까지 안 생긴다 → 키 생략(웹 기본 0).
        PlayerStatStore store = OwnedStore();
        store.Accept(0, new[] { (PlayerStatIds.Attack, 3_000) }, fullSnapshot: true, arrivedAt: 0);

        Assert.Null(store.TimeWeightedPercent(Aa, 1_000, 10_000));
    }

    [Fact]
    public void Nothing_recorded_gives_null()
    {
        Assert.Null(OwnedStore().TimeWeightedPercent(Aa, 0, 10_000));
    }

    [Fact]
    public void The_unknown_prefix_is_left_out_of_the_denominator()
    {
        // 미터를 전투 도중 켰다: 4초 시점에야 첫 기록. 그 앞을 0으로 치면 평균이 깎인다.
        PlayerStatStore store = OwnedStore();
        Delta(store, 4_000, (Aa, 1_000));

        Assert.Equal(10.0, store.TimeWeightedPercent(Aa, 0, 10_000)!.Value, 6);
    }

    [Fact]
    public void Too_little_coverage_gives_null_rather_than_a_guess()
    {
        PlayerStatStore store = OwnedStore();
        Delta(store, 8_000, (Aa, 3_500));

        Assert.Null(store.TimeWeightedPercent(Aa, 0, 10_000));
    }

    [Fact]
    public void A_different_character_clears_the_history()
    {
        PlayerStatStore store = OwnedStore();
        Delta(store, 0, (Aa, 2_000));

        store.SetOwner(999, resetSheet: true);

        Assert.Null(store.TimeWeightedPercent(Aa, 0, 10_000));
    }

    [Fact]
    public void An_empty_window_gives_null()
    {
        PlayerStatStore store = OwnedStore();
        Delta(store, 0, (Aa, 2_000));

        Assert.Null(store.TimeWeightedPercent(Aa, 5_000, 5_000));
    }
}
