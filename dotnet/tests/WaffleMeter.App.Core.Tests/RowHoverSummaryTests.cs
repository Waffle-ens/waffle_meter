using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>미터 행 요약 카드: 상위 스킬/버프 선별 + 「전투 강화 주문서」 고정.</summary>
public sealed class RowHoverSummaryTests
{
    private static DetailSkillGroup Skill(int code, string name, long dmg, long total) =>
        new(new DetailSkillRow(code, name, 10, dmg, false, 50, 10, 5, 30, 20, 1, total > 0 ? dmg / (double)total : 0, null),
            Array.Empty<DetailSkillRow>(), false);

    private static DetailBuffRow Buff(int code, string name, double rate, int? count = null) =>
        new(code, name, rate, string.Empty, count);

    private static DetailModel Model(
        IReadOnlyList<DetailSkillGroup>? skills = null,
        IReadOnlyList<DetailBuffSection>? buffs = null,
        long total = 1_000_000,
        long combatMs = 10_000) =>
        new(TotalDamage: total, Contribution: 42.0, CritPct: 55.5, StrongPct: 8.0, PerfectPct: 4.0,
            BackPct: 31.2, FrontPct: 12.3, ParryPct: 1.5, HitCount: 120, CombatMs: combatMs,
            Skills: skills ?? Array.Empty<DetailSkillGroup>(),
            Buffs: buffs ?? Array.Empty<DetailBuffSection>(),
            Debuffs: Array.Empty<DetailBuffSection>());

    [Fact]
    public void Summary_CarriesDetailNumbers()
    {
        RowHoverSummary s = RowHoverSummary.From(Model());
        Assert.Equal(1_000_000, s.TotalDamage);
        Assert.Equal(100_000, s.Dps, 3); // 1,000,000 / 10s
        Assert.Equal(55.5, s.CritPct);
        Assert.Equal(31.2, s.BackPct);
        Assert.Equal(12.3, s.FrontPct);
        Assert.Equal(120, s.HitCount);
    }

    [Fact]
    public void ZeroCombatTime_DpsIsZeroNotInfinity()
    {
        RowHoverSummary s = RowHoverSummary.From(Model(combatMs: 0));
        Assert.Equal(0, s.Dps);
    }

    [Fact]
    public void TopSkills_AreCappedAndSkipZeroDamage()
    {
        const long T = 1000;
        var skills = new[]
        {
            Skill(1, "a", 400, T), Skill(2, "b", 200, T), Skill(3, "c", 150, T),
            Skill(4, "d", 100, T), Skill(5, "e", 90, T), Skill(6, "f", 60, T), Skill(7, "zero", 0, T),
        };
        RowHoverSummary s = RowHoverSummary.From(Model(skills: skills, total: T));
        Assert.Equal(new[] { "a", "b", "c", "d", "e" }, s.Skills.Select(x => x.Name));
        Assert.Equal(0.4, s.Skills[0].Share, 6);
    }

    [Fact]
    public void BattleScroll_IsPinnedFirstEvenWithLowerRate()
    {
        var buffs = new[]
        {
            new DetailBuffSection("내 버프", new[] { Buff(1, "A", 99), Buff(2, "B", 90), Buff(3, "C", 80), Buff(4, "D", 70), Buff(5, "E", 60) }),
            new DetailBuffSection("그 외", new[] { Buff(RowHoverSummary.PinnedBuffCode, "전투 강화 주문서", 35) }),
        };
        RowHoverSummary s = RowHoverSummary.From(Model(buffs: buffs));
        Assert.Equal(5, s.Buffs.Count);
        Assert.True(s.Buffs[0].Pinned);
        Assert.Equal("전투 강화 주문서", s.Buffs[0].Name);
        Assert.Equal(new[] { "A", "B", "C", "D" }, s.Buffs.Skip(1).Select(b => b.Name));
    }

    [Fact]
    public void NineDigitScrollCode_IsAlsoPinned()
    {
        Assert.True(RowHoverSummary.IsPinned(221040111));
        Assert.True(RowHoverSummary.IsPinned(22104011));
        Assert.False(RowHoverSummary.IsPinned(22104021)); // 다른 주문서
        Assert.False(RowHoverSummary.IsPinned(2210401));
    }

    [Fact]
    public void NoScroll_TopBuffsByRate()
    {
        var buffs = new[]
        {
            new DetailBuffSection("내 버프", new[] { Buff(1, "low", 10), Buff(2, "high", 95) }),
        };
        RowHoverSummary s = RowHoverSummary.From(Model(buffs: buffs));
        Assert.Equal(new[] { "high", "low" }, s.Buffs.Select(b => b.Name));
        Assert.DoesNotContain(s.Buffs, b => b.Pinned);
    }

    [Fact]
    public void OtherPlayersBuffs_AndProcRows_AreExcluded()
    {
        var buffs = new[]
        {
            new DetailBuffSection("내 버프", new[] { Buff(1, "mine", 50), Buff(9, "proc", 0, count: 3) }),
            new DetailBuffSection("남이 준 버프", new[] { Buff(2, "theirs", 99) }, FromOtherPlayers: true),
        };
        RowHoverSummary s = RowHoverSummary.From(Model(buffs: buffs));
        Assert.Equal(new[] { "mine" }, s.Buffs.Select(b => b.Name));
    }
}
