using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>업로드 응답의 던전 등급은 <b>그 전투의 던전</b> 것이다. 좌표 없이 기억하면 다른 던전에 붙는다.</summary>
public sealed class DungeonStandingStoreTests
{
    [Fact]
    public void A_standing_is_found_only_at_the_coordinate_it_was_reported_for()
    {
        var store = new DungeonStandingStore();
        store.Record("hash", "d:11:3:5", tierRank: 1, topPercent: 0.7, battles: 12);

        Assert.Equal(new DungeonStanding(1, 0.7, 12), store.Find("hash", 11, 3));
        Assert.Null(store.Find("hash", 11, 2));     // 같은 던전, 다른 난이도
        Assert.Null(store.Find("hash", 12, 3));     // 다른 던전
        Assert.Null(store.Find("other", 11, 3));    // 다른 캐릭터
        Assert.Null(store.Find(null, 11, 3));
    }

    [Fact]
    public void Each_dungeon_keeps_its_own_standing_and_a_newer_receipt_replaces_only_its_own()
    {
        var store = new DungeonStandingStore();
        store.Record("hash", "d:11:3:5", 1, 0.7);
        store.Record("hash", "d:12:1:5", 5, 41.3);
        store.Record("hash", "d:11:3:5", 2, 3.2);

        Assert.Equal(2, store.Find("hash", 11, 3)!.Value.TierRank);
        Assert.Equal(5, store.Find("hash", 12, 1)!.Value.TierRank);
    }

    [Theory]
    [InlineData("overall")]         // 종합 등급은 어느 던전의 것도 아니다
    [InlineData("")]
    [InlineData(null)]
    [InlineData("d:11")]
    [InlineData("d:x:3:5")]
    [InlineData("d:0:3:5")]
    [InlineData("d:-1:3:5")]
    [InlineData("d:11:3:5:9")]
    [InlineData("x:11:3:5")]
    public void A_scope_that_is_not_a_dungeon_coordinate_is_not_remembered(string? scope)
    {
        var store = new DungeonStandingStore();
        store.Record("hash", scope, 1, 0.7);

        Assert.False(DungeonStandingStore.TryParseScope(scope, out _, out _));
        Assert.Null(store.Find("hash", 11, 3));
    }

    [Fact]
    public void The_party_mode_tail_is_optional()
    {
        // 웹의 다른 화면은 d:{dungeonOrd}:{variantOrd} 로 쓴다. 인원은 던전 분류의 순함수라 좌표를 가르지 않는다.
        Assert.True(DungeonStandingStore.TryParseScope("d:11:3", out int dungeon, out int variant));
        Assert.Equal((11, 3), (dungeon, variant));
        Assert.True(DungeonStandingStore.TryParseScope("d:21:2:10", out dungeon, out variant));
        Assert.Equal((21, 2), (dungeon, variant));
    }

    [Theory]
    [InlineData(0, 0.7)]     // 서버 계약은 '줄 것이 없으면 키 생략'이지만, 값으로 0이 와도 등급으로 남기지 않는다
    [InlineData(9, 0.7)]
    [InlineData(1, 0.0)]
    [InlineData(1, 100.5)]
    [InlineData(1, double.NaN)]
    public void An_out_of_range_answer_forgets_what_was_known_for_that_dungeon(int rank, double topPercent)
    {
        var store = new DungeonStandingStore();
        store.Record("hash", "d:11:3:5", 1, 0.7);
        store.Record("hash", "d:12:1:5", 5, 41.3);

        store.Record("hash", "d:11:3:5", rank, topPercent);

        Assert.Null(store.Find("hash", 11, 3));
        Assert.NotNull(store.Find("hash", 12, 1));  // 다른 던전의 기억은 그대로다
    }
}
