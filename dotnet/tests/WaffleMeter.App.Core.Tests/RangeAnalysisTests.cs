using WaffleMeter.App.Core;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class RangeAnalysisTests
{
    private const long Start = 1_000_000;
    private const int Duration = 20_500, Me = 1, Friend = 2, Hidden = 3;
    private const int Slash = 11_010_000, Smash = 11_170_000, Rune = 30_000_001;

    private static readonly Dictionary<string, AnalyzedSkill> Table = new()
    {
        [$"{Slash}"] = new AnalyzedSkill { SkillCode = Slash, Name = "베기", DamageAmount = 1, DotDamageAmount = 1 },
        [$"{Smash}"] = new AnalyzedSkill { SkillCode = Smash, Name = "강타", DamageAmount = 1 },
        [$"{Rune}"] = new AnalyzedSkill { SkillCode = Rune, Name = "신석", DamageAmount = 1 },
    };

    // [간격 ms, 피해] — 베기 0초 100, 5초 200, 끝(20.5초) 300. 지속 6초 10, 7초 10. 강타 5.5초 1000. 신석 5초 40.
    private static readonly BattleTrace Trace = new(
        new Dictionary<int, List<SkillHits>>
        {
            [Me] =
            [
                new SkillHits(Slash, false, [0, 100, 5_000, 200, 15_500, 300]), new SkillHits(Slash, true, [6_000, 10, 1_000, 10]),
                new SkillHits(Smash, false, [5_500, 1_000]), new SkillHits(Rune, false, [5_000, 40]),
            ],
            [Friend] = [new SkillHits(Smash, false, [5_000, 2_000])],
            [Hidden] = [new SkillHits(Smash, false, [6_000, 740])],
        },
        [], []);

    private static readonly SkillCastRow[] Casts =
    [
        new(Slash, "베기", Start - 300), new(Slash, "베기", Start + 5_000), new(Slash, "베기", Start + 20_500),
        new(Smash, "강타", Start + 5_100, StartsCooldown: true), new(Smash, "강타", Start + 5_400),
        new(99, "긴급 회피", Start + 5_200, StartsCooldown: true),
    ];

    private static IReadOnlyList<RangePlayerRow> Players(params TimeRange[] ranges) =>
        RangeAnalysis.Players(Trace, [Me, Friend, 77], _ => Table, uid => uid == Me ? Casts : [], Start, Duration, ranges);

    private static IReadOnlyList<RangeSkillRow> Skills(params TimeRange[] ranges) =>
        RangeAnalysis.Skills(Trace.Hits[Me], Table, Casts, null, Start, Duration, ranges);

    [Fact]
    public void The_whole_fight_adds_up_to_every_hit_including_the_last_one()
    {
        RangePlayerRow me = Players(new TimeRange(0, Duration)).Single(r => r.Uid == Me);

        Assert.Equal(1_660, me.Damage);
        Assert.Equal(1_660 / 20.5, me.Dps, 6);
        Assert.Equal(1_660 / 4_400.0, me.Share, 6);             // 안 보이는 사람의 피해도 분모에 든다
        Assert.Equal(7 * 60 / 20.5, me.HitsPerMinute, 6);
        Assert.Equal(4 * 60 / 20.5, me.UsesPerMinute, 6);       // 베기 3 + 강타 1, 피해 없는 회피는 안 센다
        Assert.Equal(1_660, Skills(new TimeRange(0, Duration)).Sum(s => s.Damage));
    }

    [Fact]
    public void Only_hits_inside_the_range_count_and_the_end_belongs_to_the_next_range()
    {
        Assert.Equal(1_250, Players(new TimeRange(5_000, 7_000)).Single(r => r.Uid == Me).Damage);
        Assert.Equal(10, Players(new TimeRange(7_000, 9_000)).Single(r => r.Uid == Me).Damage);
        Assert.Equal([Friend, Me], Players(new TimeRange(5_000, 7_000)).Select(r => r.Uid)); // 많이 넣은 순
    }

    [Fact]
    public void Several_ranges_divide_by_their_total_length()
    {
        RangePlayerRow me = Players(new TimeRange(0, 1_000), new TimeRange(5_000, 6_000)).Single(r => r.Uid == Me);

        Assert.Equal(1_340, me.Damage);
        Assert.Equal(670, me.Dps, 6);
    }

    [Fact]
    public void Skills_with_a_cooldown_count_the_times_it_started()
    {
        IReadOnlyList<RangeSkillRow> rows = Skills(new TimeRange(5_000, 7_000));

        Assert.Equal(["강타", "베기", "신석", "베기 - 지속"], rows.Select(r => r.Name));
        Assert.Equal([1, 1, null, null], rows.Select(r => r.Uses));
        Assert.Equal(30, rows[0].UsesPerMinute);
        Assert.Equal(1_000 / 1_250.0, rows[0].Share, 6);
    }

    [Fact]
    public void A_range_with_no_hits_is_empty_rather_than_broken()
    {
        Assert.Empty(Skills(new TimeRange(10_000, 12_000)));
        Assert.All(Players(new TimeRange(10_000, 12_000)), r => Assert.Equal((0L, 0.0), (r.Damage, r.Share)));
    }

    [Theory]
    [InlineData(3.4, 7.6, 3_000, 8_000)]
    [InlineData(7.6, 3.4, 3_000, 8_000)]
    [InlineData(5.1, 5.2, 5_000, 6_000)]
    [InlineData(-4, 99, 0, 20_500)]
    [InlineData(20.4, 20.5, 20_000, 20_500)]
    [InlineData(3, 20.5, 3_000, 20_500)]
    [InlineData(3, 20.1, 3_000, 20_000)]
    public void Dragging_snaps_to_seconds_inside_the_fight(double a, double b, int from, int to) =>
        Assert.Equal(new TimeRange(from, to), RangeAnalysis.Snap(a, b, Duration));

    [Fact]
    public void Presets_follow_the_groggy_windows()
    {
        Assert.Equal(["전체 전투"], RangeAnalysis.Presets([], Duration).Select(p => p.Label));
        Assert.Equal(["전체 전투", "1차 그로기"], RangeAnalysis.Presets([new(5_000, 10_150, true)], Duration).Select(p => p.Label));

        IReadOnlyList<RangePreset> two = RangeAnalysis.Presets([new(5_000, 10_150, true), new(18_000, 20_500, false)], Duration);
        Assert.Equal(["전체 전투", "1차 그로기", "2차 그로기", "그로기 합계"], two.Select(p => p.Label));
        Assert.Equal([new TimeRange(5_000, 10_150), new TimeRange(18_000, 20_500)], two[3].Ranges);
        Assert.Equal([false, false, true, true], two.Select(p => p.Cut));
    }
}
