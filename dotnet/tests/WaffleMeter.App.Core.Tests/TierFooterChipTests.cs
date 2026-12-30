using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// 미터 푸터의 내 등급 칩. 제보는 "상위 48.2%인데 챌린저로 표기된다"였다 — 주간 등급의 이름에 이번 전투의
/// 백분위가 붙어 있었다. 여기서는 <b>이름과 숫자가 언제나 같은 측정의 짝</b>이라는 것을 못박는다.
/// </summary>
public sealed class TierFooterChipTests
{
    private const string Band = "전투력 1.35M–1.375M 미만 기준";
    private const string Dungeon = "공허의 아르카니스 · 어려움";

    [Fact]
    public void A_dungeon_standing_is_shown_with_its_own_percentile_not_this_fights()
    {
        // 이번 전투는 골드(상위 48.2%), 이 던전의 주간 등급은 챌린저(상위 0.7%).
        TierFooterChip chip = TierFooter.Build(
            new RowTier(5, 48.2, Dungeon, Band, new DungeonStanding(1, 0.7, 12)));

        Assert.True(chip.HasValue);
        Assert.Equal(1, chip.TierRank);
        Assert.Equal("챌린저 · 상위 0.7%", chip.Text);
        Assert.DoesNotContain("48.2", chip.Text);
        Assert.Equal("이번 주 던전 등급", chip.Caption);
        // 이번 전투 결과는 사라지지 않고 툴팁으로 간다 — 자기 등급 이름과 함께.
        Assert.Equal(
            "공허의 아르카니스 · 어려움 · 이번 주 던전 등급 (12전)\n이번 전투: 골드 · 상위 48.2% (전투력 1.35M–1.375M 미만 기준)",
            chip.ToolTip);
    }

    [Fact]
    public void Without_a_standing_the_chip_falls_back_to_this_fight_and_stays_self_consistent()
    {
        TierFooterChip chip = TierFooter.Build(new RowTier(5, 48.2, Dungeon, Band));

        Assert.True(chip.HasValue);
        Assert.Equal(5, chip.TierRank);
        Assert.Equal("골드 · 상위 48.2%", chip.Text);
        Assert.Equal(Band, chip.Caption);                 // 옆 줄은 그 백분위의 비교 기준
        Assert.Equal("공허의 아르카니스 · 어려움 · 이번 전투 상위 48.2%", chip.ToolTip);
    }

    [Fact]
    public void A_standing_alone_still_makes_a_chip_and_says_the_fight_was_not_measured()
    {
        TierFooterChip chip = TierFooter.Build(
            new RowTier(0, null, Dungeon, Dungeon: new DungeonStanding(3, 8.4)));

        Assert.True(chip.HasValue);
        Assert.Equal("다이아 · 상위 8.4%", chip.Text);
        Assert.Equal("공허의 아르카니스 · 어려움 · 이번 주 던전 등급\n이번 전투: 표본 부족", chip.ToolTip);
    }

    [Fact]
    public void Nothing_known_means_no_chip()
    {
        Assert.False(TierFooter.Build(default).HasValue);
        Assert.False(TierFooter.Build(new RowTier(0, null, Dungeon)).HasValue);
        // 범위를 벗어난 등급은 이름이 없으므로 그릴 수 없다 — 이번 전투 등급으로 물러난다.
        TierFooterChip fallback = TierFooter.Build(new RowTier(5, 48.2, Dungeon, Band, new DungeonStanding(0, 0.7)));
        Assert.Equal("골드 · 상위 48.2%", fallback.Text);
    }

    [Fact]
    public void A_rank_without_a_percentile_carries_no_basis()
    {
        TierFooterChip chip = TierFooter.Build(new RowTier(4, null, Dungeon, Band));

        Assert.Equal("플래티넘", chip.Text);
        Assert.Equal(string.Empty, chip.Caption);
        Assert.Equal("공허의 아르카니스 · 어려움 · 이번 전투 표본 부족", chip.ToolTip);
    }
}
