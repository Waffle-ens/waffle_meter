using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.Data.Tests;

/// <summary>
/// 데이터 계층의 광폭화 시각 저장소(<see cref="DataManager.SaveBossEnrageAt"/>). 표시 전용이라 규칙은 셋뿐이다:
/// 같은 시각의 재방송은 처음 받은 시각을 지키고, 종료 토글이면 버리고, 넘치면 오래된 것부터 버린다.
/// </summary>
public sealed class BossEnrageStoreTests
{
    private const long T = 1_789_900_000_000L;

    [Fact]
    public void A_rebroadcast_of_the_same_time_keeps_the_first_observation()
    {
        var dm = new DataManager();
        dm.SaveBossEnrageAt(7, T + 300_000, T);
        dm.SaveBossEnrageAt(7, T + 300_400, T + 60_000); // 오프셋 EMA 가 몇백 ms 움직인 재방송

        Assert.Equal(new BossEnrageTimer(T + 300_000, T), dm.BossEnrage(7));
        Assert.Equal(300_000, dm.BossEnrage(7)!.Value.TotalMs);
    }

    [Fact]
    public void A_new_time_replaces_the_old_one()
    {
        var dm = new DataManager();
        dm.SaveBossEnrageAt(7, T + 300_000, T);
        dm.SaveBossEnrageAt(7, T + 900_000, T + 600_000); // 재풀 — 새 교전

        Assert.Equal(new BossEnrageTimer(T + 900_000, T + 600_000), dm.BossEnrage(7));
    }

    [Fact]
    public void Clearing_forgets_only_that_entity()
    {
        var dm = new DataManager();
        dm.SaveBossEnrageAt(7, T + 300_000, T);
        dm.SaveBossEnrageAt(8, T + 300_000, T);
        dm.ClearBossEnrage(7);

        Assert.Null(dm.BossEnrage(7));
        Assert.NotNull(dm.BossEnrage(8));
    }

    [Fact]
    public void Values_that_are_already_past_or_on_bad_entities_are_ignored()
    {
        var dm = new DataManager();
        dm.SaveBossEnrageAt(7, T, T);
        dm.SaveBossEnrageAt(0, T + 1, T);

        Assert.Null(dm.BossEnrage(7));
        Assert.Null(dm.BossEnrage(0));
    }

    [Fact]
    public void The_store_is_bounded_and_evicts_the_oldest()
    {
        var dm = new DataManager();
        for (int e = 1; e <= 40; e++)
        {
            dm.SaveBossEnrageAt(e, T + 1_000_000 + e, T + e);
        }

        Assert.Null(dm.BossEnrage(1));      // 가장 먼저 받은 것부터 밀려났다
        Assert.NotNull(dm.BossEnrage(40));
        Assert.Equal(32, Enumerable.Range(1, 40).Count(e => dm.BossEnrage(e) is not null));
    }
}
