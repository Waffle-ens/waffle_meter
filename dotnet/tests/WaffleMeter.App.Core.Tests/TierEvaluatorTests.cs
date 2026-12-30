using System.Text.Json;
using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// Pins the invariant the overlay depends on: the tier map is a pure function of the report handed in.
/// <para>The overlay used to receive tiers as a value pushed in beside the report (SetTiers → Update). Replaying
/// a saved battle called only Update, so a run's three bosses all rendered the LAST live evaluation — identical
/// percentages on every boss — and an older run rendered nothing at all, because its participants carry
/// different entity uids and the leftover map had no entry for them. OverlayViewModel.TierResolver now derives
/// the map inside Update; these tests pin the evaluator half of that contract.</para>
/// </summary>
public sealed class TierEvaluatorTests
{
    private static readonly double[] Grid =
    [
        100, 99.5, 99, 98, 96, 93, 90, 85, 80, 75, 70, 65, 60, 55, 50, 45, 40, 35, 30, 25, 20, 15, 12.5, 10, 7.5,
        5, 3, 2, 1, 0.5, 0.1,
    ];

    private const int FirstBoss = 2301059;
    private const int SecondBoss = 2311101;

    [Fact]
    public void Each_boss_of_a_run_is_scored_against_its_own_distribution()
    {
        // The reported symptom: "보스 3개 전부다 같은 상위% 로 보이는데". Same player, same dps, two bosses whose
        // distributions differ by 10x — the percentiles must differ.
        TierArtifact artifact = BuildArtifact(
            Row(bossIndex: 1, cutFloor: 100_000),
            Row(bossIndex: 2, cutFloor: 1_000_000));

        Dictionary<int, RowTier> first = TierEvaluator.Evaluate(Report(FirstBoss, (7, "본인", 900_000)), artifact);
        Dictionary<int, RowTier> second = TierEvaluator.Evaluate(Report(SecondBoss, (7, "본인", 900_000)), artifact);

        Assert.NotNull(first[7].BattleTopPercent);
        Assert.NotNull(second[7].BattleTopPercent);
        Assert.NotEqual(first[7].BattleTopPercent, second[7].BattleTopPercent);
        Assert.Equal("타락한 데바의 성 · 어려움", first[7].DungeonLabel);
        Assert.Equal("데우스 연구기지 · 1단계", second[7].DungeonLabel);
    }

    [Fact]
    public void An_older_run_is_scored_from_its_own_participants_not_the_previous_one()
    {
        // The other half of the symptom: "더 이전던전 전투기록을 보니까 아예 상위% 표기가 안되는데. 중간에 다른캐릭터를
        // 한번 다녀와서". A zone/character switch renumbers the entity uids, so a map left over from the previous
        // report has no key for anyone on screen. Evaluating the displayed report keys it correctly every time.
        TierArtifact artifact = BuildArtifact(Row(bossIndex: 1, cutFloor: 100_000));

        Dictionary<int, RowTier> recent = TierEvaluator.Evaluate(Report(FirstBoss, (7, "본인", 900_000)), artifact);
        Dictionary<int, RowTier> older = TierEvaluator.Evaluate(Report(FirstBoss, (4212, "본인", 900_000)), artifact);

        Assert.Equal([7], recent.Keys);
        Assert.Equal([4212], older.Keys);                                   // not empty, and not the old uid
        Assert.Equal(recent[7].BattleTopPercent, older[4212].BattleTopPercent);
    }

    [Fact]
    public void The_row_rank_always_comes_from_that_battle_even_when_a_standing_is_known()
    {
        // 제보: "상위 48.2%인데 챌린저로 표기된다". 행의 등급을 서버의 주간 등급으로 칠하고 숫자는 이번 전투
        // 백분위를 쓰던 것이 원인이다. 등급은 언제나 그 전투의 백분위에서 나와야 색과 숫자가 어긋나지 않는다.
        TierArtifact artifact = BuildArtifact(Row(bossIndex: 1, cutFloor: 100_000));
        DpsReport report = Report(FirstBoss, (7, "본인", 150_000));

        RowTier battle = TierEvaluator.Evaluate(report, artifact, standings: null)[7];
        Assert.Null(battle.Dungeon);
        Assert.True(battle.TierRank > 1);                          // 챌린저가 아닌 전투여야 아래 단정이 뜻을 가진다
        Assert.Equal(TierLadder.TierRankOf(battle.BattleTopPercent!.Value), battle.TierRank);

        var standings = new DungeonStandingStore();
        standings.Record("hash", "d:11:3:5", tierRank: 1, topPercent: 0.7, battles: 12); // FirstBoss 의 던전·난이도
        RowTier withStanding = TierEvaluator.Evaluate(report, artifact, standings, _ => "hash")[7];

        Assert.Equal(battle.TierRank, withStanding.TierRank);       // 챌린저(1)로 칠해지지 않는다
        Assert.Equal(battle.BattleTopPercent, withStanding.BattleTopPercent);
        Assert.Equal(new DungeonStanding(1, 0.7, 12), withStanding.Dungeon); // 주간 등급은 옆에 따로 실린다
    }

    [Fact]
    public void A_standing_earned_in_another_dungeon_does_not_follow_into_this_one()
    {
        // 종전에는 등급을 캐릭터 단위로만 기억해서, 직전 던전의 업로드 응답으로 받은 등급이 다음 던전의 전투
        // 위에 그대로 붙었다. 그 던전에 주간 등급이 아직 없으면 덮어쓸 응답도 오지 않아 세션 내내 남았다.
        TierArtifact artifact = BuildArtifact(
            Row(bossIndex: 1, cutFloor: 100_000),
            Row(bossIndex: 2, cutFloor: 100_000));
        var standings = new DungeonStandingStore();
        standings.Record("hash", "d:11:3:5", tierRank: 1, topPercent: 0.7); // 타락한 데바의 성 · 어려움

        RowTier same = TierEvaluator.Evaluate(Report(FirstBoss, (7, "본인", 150_000)), artifact, standings, _ => "hash")[7];
        RowTier other = TierEvaluator.Evaluate(Report(SecondBoss, (7, "본인", 150_000)), artifact, standings, _ => "hash")[7];

        Assert.NotNull(same.Dungeon);
        Assert.Null(other.Dungeon);                                 // 데우스 연구기지 · 1단계 — 다른 좌표

        // 같은 던전이라도 다른 캐릭터의 것은 붙지 않는다.
        RowTier stranger = TierEvaluator.Evaluate(
            Report(FirstBoss, (7, "남", 150_000)), artifact, standings, _ => "someone-else")[7];
        Assert.Null(stranger.Dungeon);
    }

    [Fact]
    public void A_standing_keeps_the_footer_alive_when_the_fight_itself_has_no_percentile()
    {
        // 이 보스의 분포 행이 없어도(표본 부족) 주간 던전 등급은 유효하다. 행은 등급 0으로 남아 배지를 그리지
        // 않고, 푸터 칩만 던전 등급을 그린다.
        TierArtifact artifact = BuildArtifact(Row(bossIndex: 2, cutFloor: 100_000)); // FirstBoss 의 행은 없다
        var standings = new DungeonStandingStore();
        standings.Record("hash", "d:11:3:5", tierRank: 3, topPercent: 8.4);
        DpsReport report = Report(FirstBoss, (7, "본인", 150_000));

        RowTier tier = TierEvaluator.Evaluate(report, artifact, standings, _ => "hash")[7];
        Assert.Equal(0, tier.TierRank);
        Assert.Null(tier.BattleTopPercent);
        Assert.Equal(3, tier.Dungeon!.Value.TierRank);

        // 주간 등급마저 없으면 그 행은 아예 없다.
        Assert.Empty(TierEvaluator.Evaluate(report, artifact, new DungeonStandingStore(), _ => "hash"));
    }

    [Fact]
    public void Falls_through_to_the_dps_rungs_when_the_exact_cell_is_missing()
    {
        // 🔑 R2~R6 used to ship as ndps, which the meter cannot compute, so a cohort with no R0/R1 row rendered
        // nothing even though the sample existed one rung down. Measured 2026-08-03: only 43.5% of cells were
        // reachable, 0% genuinely lacked samples. The whole ladder is raw dps now.
        TierArtifact artifact = BuildArtifact(Row(bossIndex: 1, cutFloor: 100_000, rung: 5));

        RowTier tier = TierEvaluator.Evaluate(Report(FirstBoss, (7, "본인", 900_000)), artifact)[7];

        Assert.NotNull(tier.BattleTopPercent);   // reached R5 — the exact boss cell never existed
    }

    [Fact]
    public void Prefers_the_exact_cell_over_a_pooled_one()
    {
        // Order still matters: a pooled rung must never win over the cell that actually describes this fight.
        TierArtifact artifact = BuildArtifact(
            Row(bossIndex: 1, cutFloor: 100_000, rung: 0),
            Row(bossIndex: 1, cutFloor: 5_000_000, rung: 5));

        RowTier exact = TierEvaluator.Evaluate(Report(FirstBoss, (7, "본인", 900_000)), artifact)[7];
        RowTier pooledOnly = TierEvaluator.Evaluate(
            Report(FirstBoss, (7, "본인", 900_000)),
            BuildArtifact(Row(bossIndex: 1, cutFloor: 5_000_000, rung: 5)))[7];

        Assert.NotEqual(exact.BattleTopPercent, pooledOnly.BattleTopPercent);
    }

    /// <summary>The basis reaches the row, not just the ladder. It is what the overlay renders under the chip,
    /// so dropping it here would leave the percentile unqualified on screen while every ladder test still passed.
    /// A v1 artifact — what the server publishes today — is the whole cohort, and says so.</summary>
    [Fact]
    public void Every_row_carries_what_its_percentile_was_measured_against()
    {
        TierArtifact artifact = BuildArtifact(Row(bossIndex: 1, cutFloor: 100_000));

        RowTier tier = TierEvaluator.Evaluate(Report(FirstBoss, (7, "본인", 900_000)), artifact)[7];

        Assert.Equal("전체 전투력 기준", tier.ComparisonBasis);
    }

    /// <summary>No measurement, nothing to qualify. A cohort with no shipped row renders 표본 부족, and a basis
    /// beside it would describe a comparison that never happened.</summary>
    [Fact]
    public void A_row_with_no_percentile_carries_no_basis()
    {
        // A dungeon standing keeps the row in the map; the fight itself has no distribution row at any rung.
        TierArtifact artifact = BuildArtifact(Row(bossIndex: 2, cutFloor: 100_000));
        var standings = new DungeonStandingStore();
        standings.Record("h", "d:11:3:5", tierRank: 1, topPercent: 0.7);
        standings.Record("h", "d:12:1:5", tierRank: 1, topPercent: 0.7);

        RowTier tier = TierEvaluator.Evaluate(
            Report(SecondBoss, (7, "본인", 900_000)), artifact, standings, _ => "h")[7];

        Assert.NotNull(tier.BattleTopPercent);
        Assert.Equal("전체 전투력 기준", tier.ComparisonBasis);

        // ...and the genuinely sampleless case: an artifact holding only the OTHER boss's rows.
        RowTier none = TierEvaluator.Evaluate(
            Report(FirstBoss, (7, "본인", 900_000)), artifact, standings, _ => "h")[7];

        Assert.Null(none.BattleTopPercent);
        Assert.Null(none.ComparisonBasis);
    }

    private static DpsReport Report(int mobCode, params (int Uid, string Nick, double Dps)[] rows)
    {
        var report = new DpsReport
        {
            Target = new MobInfo(1, new Mob(mobCode, "보스", Boss: true)),
            BattleStart = 1_000_000,
            BattleEnd = 1_060_000, // 60s — comfortably past the 20s floor
        };

        foreach ((int uid, string nick, double dps) in rows)
        {
            report.Contributors.Add(new User(uid, nick, 2003, JobClass.ASSASSIN, power: 900_000));
            report.Information[uid] = new DpsInformation(dps * 60, dps, dps, dps);
        }

        return report;
    }

    /// <summary>A row of the ladder. <paramref name="rung"/> 0 is the exact cell; 1~6 progressively pool party
    /// mode, synergy, boss, variant and dungeon. Sentinels must match the server's, or the lookup silently
    /// misses — which is exactly how 56.5% of cells went dark before.</summary>
    private static object Row(int bossIndex, long cutFloor, int rung = 0)
    {
        long step = Math.Max(100, cutFloor / 10);
        var encoded = new long[Grid.Length];
        long previous = 0;
        for (int i = 0; i < Grid.Length; i++)
        {
            long quantised = (cutFloor + step * (Grid.Length - 1 - i)) / 100;
            encoded[i] = quantised - previous;
            previous = quantised;
        }

        return new
        {
            r = rung,
            m = "dps",
            k = bossIndex == 1 ? "원정" : "초월",
            d = rung >= 6 ? -1 : bossIndex == 1 ? 11 : 12,
            v = rung >= 5 ? -1 : bossIndex == 1 ? 3 : 1,
            b = rung >= 4 ? -1 : 1,
            j = "살성",
            s = rung >= 2 ? -1 : 0,
            p = rung is 0 or 2 ? 5 : 0,
            n = 1842,
            c = encoded,
        };
    }

    private static TierArtifact BuildArtifact(params object[] rows)
    {
        var document = new
        {
            schemaVersion = 1,
            artifactId = "test-artifact",
            windowDays = 7,
            generatedAt = "2026-08-03T04:00:11.000Z",
            grid = Grid,
            tierCuts = new[] { 1, 5, 10, 30, 50, 70, 90 },
            jobs = new[] { "검성", "수호성", "살성", "궁성", "마도성", "정령성", "치유성", "호법성", "권성" },
            dungeons = new object[]
            {
                new { ord = 11, key = "expedition-fallen-deva-castle", name = "타락한 데바의 성", category = "원정" },
                new { ord = 12, key = "transcend-deus-research-base", name = "데우스 연구기지", category = "초월" },
            },
            variants = new object[]
            {
                new { dungeonOrd = 11, ord = 3, label = "어려움" },
                new { dungeonOrd = 12, ord = 1, label = "1단계" },
            },
            mobs = new Dictionary<string, int[]>
            {
                [FirstBoss.ToString()] = [11, 3, 1],
                [SecondBoss.ToString()] = [12, 1, 1],
            },
            rows,
        };

        TierArtifact? artifact = TierArtifact.Parse(JsonSerializer.Serialize(document));
        Assert.NotNull(artifact);
        return artifact!;
    }
}
