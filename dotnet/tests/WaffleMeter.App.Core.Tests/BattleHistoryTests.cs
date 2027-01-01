using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public class BattleHistoryTests
{
    private static (int, DpsReport) Battle(int index, string mob, bool boss, long start, long end, params double[] amounts) =>
        Battle(index, mob, boss, start, end, isDummy: false, amounts);

    private static (int, DpsReport) Battle(
        int index, string mob, bool boss, long start, long end, bool isDummy, params double[] amounts)
    {
        var info = new Dictionary<int, DpsInformation>();
        for (int i = 0; i < amounts.Length; i++)
        {
            info[i + 1] = new DpsInformation(amounts[i], 0, 0, 0);
        }

        return (index, new DpsReport
        {
            BattleStart = start,
            BattleEnd = end,
            Target = new MobInfo(index + 1, new Mob(100 + index, mob, boss, isDummy)),
            Information = info,
        });
    }

    [Fact]
    public void Build_marks_dummy_runs()
    {
        // 저장 스냅샷이 Mob 레코드를 그대로 실어 가므로 별도 필드 없이 이 플래그 하나로 갈린다.
        var battles = new[]
        {
            Battle(0, "보스", true, 1000, 31_000, 500),
            Battle(1, "훈련용 허수아비", false, 100_000, 160_000, isDummy: true, 900),
        };

        var items = BattleHistory.Build(battles);

        Assert.True(items.Single(i => i.MobName == "훈련용 허수아비").IsDummy);
        Assert.False(items.Single(i => i.MobName == "보스").IsDummy);
    }

    [Fact]
    public void Filter_splits_the_two_history_tabs()
    {
        var items = BattleHistory.Build(new[]
        {
            Battle(0, "보스", true, 1000, 31_000, 500),
            Battle(1, "훈련용 허수아비", false, 100_000, 160_000, isDummy: true, 900),
            Battle(2, "훈련용 허수아비", false, 200_000, 260_000, isDummy: true, 800),
        });

        Assert.Single(BattleHistory.Filter(items, BattleHistory.Tab.Battle));
        Assert.Equal(2, BattleHistory.Filter(items, BattleHistory.Tab.Dummy).Count);
    }

    [Fact]
    public void Build_maps_fields_and_orders_newest_first()
    {
        var battles = new[]
        {
            Battle(0, "잡몹", false, 1000, 1000 + 30_000, 100, 50),   // oldest
            Battle(1, "보스", true, 100_000, 100_000 + 90_000, 500, 300), // newest
        };

        var items = BattleHistory.Build(battles);

        Assert.Equal(2, items.Count);
        // newest first
        Assert.Equal("보스", items[0].MobName);
        Assert.True(items[0].IsBoss);
        Assert.Equal(90_000, items[0].BattleTimeMs);
        Assert.Equal(100_000, items[0].BattleStartMs);
        Assert.Equal(1, items[0].Index);

        Assert.Equal("잡몹", items[1].MobName);
        Assert.False(items[1].IsBoss);
    }

    [Fact]
    public void Build_drops_zero_duration_battles()
    {
        var battles = new[]
        {
            Battle(0, "유효", false, 1000, 5000, 10),
            Battle(1, "즉사", false, 2000, 2000, 10), // battleTime == 0 -> dropped
        };

        var items = BattleHistory.Build(battles);

        Assert.Single(items);
        Assert.Equal("유효", items[0].MobName);
    }

    [Fact]
    public void Build_uses_fallback_mob_name_when_target_missing()
    {
        var report = new DpsReport { BattleStart = 1000, BattleEnd = 5000, Target = null };
        var items = BattleHistory.Build([(0, report)]);
        Assert.Single(items);
        Assert.Equal("알 수 없음", items[0].MobName);
    }

    /// <summary>1인 모드는 파티 판과 이름·난이도가 같다 — 안 붙이면 두 기록이 같은 행으로 보인다.</summary>
    [Fact]
    public void Build_marks_solo_mode_runs()
    {
        (int, DpsReport) solo = Battle(0, "광신의 우루구구", true, 1000, 31_000, 500);
        solo.Item2.SoloMode = true;
        (int, DpsReport) party = Battle(1, "광신의 우루구구", true, 100_000, 130_000, 500);

        var items = BattleHistory.Build([solo, party]);

        Assert.Equal("1인 모드", items.Single(i => i.Index == 0).Tag);
        Assert.Equal("", items.Single(i => i.Index == 1).Tag);
    }

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 22, 0, 0, TimeSpan.FromHours(9));

    private static EncounterCatalog Catalog() => EncounterCatalog.Parse("""
        {"dungeons":[
          {"key":"fire","name":"불의 신전","category":"원정","variantType":"difficulty","bosses":[{"index":1,"name":"나트하라"}],
           "variants":[{"label":"보통","dungeonId":1,"difficulty":"보통","mobs":[[501,1]]},{"label":"어려움","dungeonId":2,"difficulty":"어려움","mobs":[[502,1]]}]},
          {"key":"rudra","name":"루드라 성역","category":"성역","variantType":"all","bosses":[{"index":1,"name":"루드라"}],
           "variants":[{"label":"전체","dungeonId":3,"mobs":[[503,1]]}]}]}
        """);

    private static DpsReport Report(
        int code, string mob, DateTimeOffset at, int self = 1, long remain = 0, long max = 1000, bool boss = true, bool dummy = false,
        params double[] dps)
    {
        dps = dps.Length == 0 ? [300, 700] : dps;
        long start = at.ToUnixTimeMilliseconds();
        return new DpsReport
        {
            BattleStart = start,
            BattleEnd = start + 69_500,
            ExecutorId = self,
            Target = new MobInfo(9, new Mob(code, mob, boss, dummy), remain, max),
            Contributors = dps.Select((_, i) => new User(i + 1, $"사람{i + 1}", 1001, JobClass.SORCERER)).ToList(),
            Information = dps.Select((d, i) => (Id: i + 1, Info: new DpsInformation(d * 60, d, 100 * d / dps.Sum(), 0)))
                .ToDictionary(x => x.Id, x => x.Info),
        };
    }

    private static BattleHistoryItem Item(DpsReport report) => BattleHistory.Build([(0, report)], Catalog()).Single();

    [Fact]
    public void Row_carries_my_numbers_and_the_place()
    {
        BattleHistoryItem item = Item(Report(501, "나트하라", Now));

        Assert.Equal(("나트하라", "불의 신전", "보통"), (item.MobName, item.Dungeon, item.Variant));
        Assert.Equal("불의 신전 · 보통", item.Place);
        Assert.Equal("보통", item.Tag);
        Assert.Equal(2, item.Men);
        Assert.Equal((1, 300.0, 30.0, 2), (item.SelfUid, item.MyDps, item.MyContribution, item.MyRank));
    }

    [Fact]
    public void A_dungeon_without_variants_still_names_itself()
    {
        BattleHistoryItem item = Item(Report(503, "루드라", Now));
        Assert.Equal(("루드라 성역", "루드라 성역"), (item.Place, item.Tag));
    }

    [Fact]
    public void Unknown_self_leaves_my_numbers_empty()
    {
        BattleHistoryItem item = Item(Report(501, "나트하라", Now, self: 0));
        Assert.Null(item.MyDps);
        Assert.Null(item.MyRank);
        Assert.Equal("–", BattleHistory.ShortDps(item.MyDps));
        Assert.All(BattleHistory.Party(item.Report), r => Assert.False(r.IsSelf));
    }

    [Fact]
    public void Self_that_fought_under_another_id_is_recovered_from_the_saved_party()
    {
        DpsReport report = Report(501, "나트하라", Now, self: 77, dps: [300, 700]);
        report.Contributors[1].Nickname = null;
        report.PartySnapshot = [new User(77, "와플", 1001, JobClass.SORCERER), new User(1, "사람1", 1001, JobClass.SORCERER)];

        BattleHistoryItem item = Item(report);

        Assert.Equal((2, 700.0, 1), (item.SelfUid, item.MyDps, item.MyRank));
    }

    [Theory]
    [InlineData(0, 1000, BattleOutcome.Killed, 0)]
    [InlineData(412, 1000, BattleOutcome.Survived, 41)]
    [InlineData(2, 1000, BattleOutcome.Survived, 1)] // 0% 로 보이면 잡은 것 같다
    [InlineData(0, 0, BattleOutcome.Unknown, 0)]
    public void Outcome_comes_from_the_lowest_hp_seen(long remain, long max, BattleOutcome outcome, int percent)
    {
        BattleHistoryItem item = Item(Report(501, "나트하라", Now, remain: remain, max: max));
        Assert.Equal((outcome, percent), (item.Outcome, item.RemainPercent));
    }

    [Fact]
    public void Only_bosses_get_an_outcome_and_a_tier()
    {
        var asked = new List<DpsReport>();
        IReadOnlyDictionary<int, RowTier> Tiers(DpsReport r)
        {
            asked.Add(r);
            return new Dictionary<int, RowTier> { [1] = new(3, 6.2), [2] = new(1, 0.5) };
        }

        DpsReport boss = Report(501, "나트하라", Now), mob = Report(7, "늑대", Now, boss: false), dummy = Report(8, "허수아비", Now, dummy: true);
        var items = BattleHistory.Build([(0, boss), (1, mob), (2, dummy)], Catalog(), Tiers);

        Assert.Equal([boss], asked);
        Assert.Equal(6.2, items.Single(i => i.Report == boss).Tier?.BattleTopPercent);
        Assert.All(items.Where(i => i.Report != boss), i => Assert.Equal((BattleOutcome.Unknown, null), (i.Outcome, i.Tier)));
        Assert.Equal("70초 측정", items.Single(i => i.IsDummy).Tag);
    }

    [Fact]
    public void Known_rows_are_not_worked_out_again()
    {
        DpsReport a = Report(501, "나트하라", Now), b = Report(502, "나트하라", Now);
        int asked = 0;
        IReadOnlyDictionary<int, RowTier> Tiers(DpsReport r)
        {
            asked++;
            return new Dictionary<int, RowTier>();
        }

        var first = BattleHistory.Build([(0, a), (1, b)], Catalog(), Tiers);
        var second = BattleHistory.Build([(0, b)], Catalog(), Tiers, first.ToDictionary(i => i.Report));

        Assert.Equal(2, asked);
        Assert.Equal((0, b), (second.Single().Index, second.Single().Report)); // 앞 기록이 지워지면 자리가 당겨진다
    }

    [Fact]
    public void Party_is_ordered_by_dps_and_keeps_everyone()
    {
        DpsReport report = Report(501, "나트하라", Now, self: 3, dps: Enumerable.Range(1, 14).Select(i => i * 10.0).ToArray());
        IReadOnlyList<BattlePartyRow> party = BattleHistory.Party(report);

        Assert.Equal(14, party.Count);
        Assert.Equal(Enumerable.Range(1, 14), party.Select(r => r.Rank));
        Assert.Equal(14, party[0].Uid);
        Assert.Equal(3, party.Single(r => r.IsSelf).Uid);
    }

    [Fact]
    public void Party_without_any_name_is_still_listed()
    {
        DpsReport report = Report(501, "나트하라", Now);
        report.Contributors.ForEach(c => c.Nickname = null);
        Assert.Equal([2, 1], BattleHistory.Party(report).Select(r => r.Uid));
    }

    [Fact]
    public void Days_are_named_from_today()
    {
        var items = BattleHistory.Build(new[] { -48.0, -23, -22, -1 }.Select((h, i) => (i, Report(501, "나트하라", Now.AddHours(h)))));
        IReadOnlyList<BattleDay> days = BattleHistory.ByDay(items, Now);

        Assert.Equal(["오늘", "어제", "12월 31일 (목)"], days.Select(d => d.Label));
        Assert.Equal([2, 1, 1], days.Select(d => d.Items.Count));
        Assert.Equal("12월 31일 22:00", BattleHistory.WhenText(items[^1], Now));
        Assert.Equal("오늘 21:00", BattleHistory.WhenText(items[0], Now));
    }

    private static IReadOnlyList<BattleHistoryItem> Mixed()
    {
        DpsReport solo = Report(501, "나트하라", Now, dps: [900]);
        solo.SoloMode = true;
        return BattleHistory.Build([
            (0, Report(501, "나트하라", Now)), (1, Report(502, "나트하라", Now, dps: [500, 100])), (2, Report(503, "루드라", Now)),
            (3, Report(7, "늑대", Now, boss: false)), (4, solo)], Catalog());
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("나트", 3)]
    [InlineData("신전  어려움", 1)]
    [InlineData("1인 모드", 1)]
    [InlineData("루드라 어려움", 0)]
    public void Search_needs_every_word(string search, int found) =>
        Assert.Equal(found, new BattleHistoryFilter(Search: search).Apply(Mixed()).Count);

    [Fact]
    public void Bosses_are_grouped_across_difficulties_most_fought_first() =>
        Assert.Equal([new BattleBossChoice("나트하라", 3), new BattleBossChoice("루드라", 1)], BattleHistoryFilter.Bosses(Mixed()));

    [Fact]
    public void Best_needs_a_picked_boss_and_something_to_compare_with()
    {
        IReadOnlyList<BattleHistoryItem> items = Mixed();
        BattleHistoryItem? Best(BattleHistoryFilter f) => f.Best(f.Apply(items));

        Assert.Null(Best(new()));
        Assert.Null(Best(new(Boss: "루드라")));
        Assert.Equal(900, Best(new(Boss: "나트하라"))?.MyDps);
        Assert.Null(Best(new(Boss: "나트하라", Search: "어려움"))); // 하나만 보이면 달지 않는다
    }

    [Theory]
    [InlineData(2_566_173, "2.56M")]
    [InlineData(977_640, "977.6K")]
    [InlineData(999_999, "999.9K")]
    [InlineData(950, "950")]
    [InlineData(1_234_567_890, "1.23B")]
    public void Short_dps_never_rounds_up(double dps, string text) => Assert.Equal(text, BattleHistory.ShortDps(dps));

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(-5, "00:00")]
    [InlineData(90_000, "01:30")]
    [InlineData(59_999, "00:59")]
    [InlineData(3_600_000, "60:00")]
    public void FormatBattleTime_is_mm_ss(long ms, string expected)
        => Assert.Equal(expected, MeterFormat.FormatBattleTime(ms));
}
