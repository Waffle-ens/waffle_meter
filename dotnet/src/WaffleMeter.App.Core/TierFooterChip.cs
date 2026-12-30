namespace WaffleMeter.App.Core;

/// <summary>미터 아래 전투 시간 옆의 내 등급 칩. <see cref="HasValue"/> 가 false 면 칩을 접는다.</summary>
/// <param name="TierRank">칩의 색을 정하는 등급(1..8) — <see cref="Text"/> 의 등급 이름과 같은 측정에서 나온다.</param>
/// <param name="Text">칩 본문 — <c>챌린저 · 상위 0.7%</c>. 이름과 숫자는 언제나 한 측정의 짝이다.</param>
/// <param name="Caption">칩 옆 한 줄. 이 칩이 <b>무엇의</b> 등급인지 말한다 — 던전 등급이면
/// <c>이번 주 던전 등급</c>, 이번 전투 등급이면 그 백분위의 비교 기준(<c>전투력 700k–750k 미만 기준</c>).</param>
public readonly record struct TierFooterChip(bool HasValue, int TierRank, string Text, string Caption, string ToolTip)
{
    public static readonly TierFooterChip None = new(false, 0, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// 푸터 칩 문구를 만든다.
/// <para>미터 행은 <b>이번 전투</b>의 등급을 그리고, 이 칩은 <b>이 던전에서의 주간 등급</b>을 그린다. 둘은 다른
/// 측정이라 한 칩 안에서 섞지 않는다 — 던전 등급의 이름에는 던전 등급의 백분위만 붙는다.</para>
/// <para>던전 등급을 아직 모르면(이 던전의 업로드 응답을 받기 전, 업로드 미동의, 주간 기록 부족, 기록 재생)
/// 이번 전투 등급으로 물러난다. 그때는 이름도 숫자도 이번 전투 것이고, 옆 줄이 비교 기준을 말한다.</para>
/// <para>순수 함수로 App.Core 에 둔다 — App.Wpf 에는 테스트 프로젝트가 없다(<see cref="TierDetail"/> 와 같은 이유).</para>
/// </summary>
public static class TierFooter
{
    public const string DungeonCaption = "이번 주 던전 등급";

    public static TierFooterChip Build(RowTier tier)
    {
        string battleName = TierLadder.TierNameOf(tier.TierRank);
        string battlePercent = tier.BattleTopPercent is double p ? TierLadder.FormatTopPercent(p) : string.Empty;
        string where = tier.DungeonLabel is { Length: > 0 } label ? $"{label} · " : string.Empty;

        if (tier.Dungeon is DungeonStanding standing
            && TierLadder.TierNameOf(standing.TierRank) is { Length: > 0 } dungeonName)
        {
            string battles = standing.Battles > 0 ? $" ({standing.Battles}전)" : string.Empty;
            string basis = tier.ComparisonBasis is { Length: > 0 } b ? $" ({b})" : string.Empty;
            string battleLine = battleName.Length > 0 && battlePercent.Length > 0
                ? $"이번 전투: {battleName} · {battlePercent}{basis}"
                : "이번 전투: 표본 부족";

            return new TierFooterChip(
                true,
                standing.TierRank,
                $"{dungeonName} · {TierLadder.FormatTopPercent(standing.TopPercent)}",
                DungeonCaption,
                $"{where}{DungeonCaption}{battles}\n{battleLine}");
        }

        if (battleName.Length == 0)
        {
            return TierFooterChip.None;
        }

        // 백분위가 없으면 기준도 함께 숨긴다 — 홀로 남은 "전체 전투력 기준" 은 하지도 않은 측정을 설명한다.
        string text = battlePercent.Length > 0 ? $"{battleName} · {battlePercent}" : battleName;
        string caption = battlePercent.Length > 0 ? tier.ComparisonBasis ?? string.Empty : string.Empty;
        string tip = where.Length > 0
            ? $"{where}{(battlePercent.Length > 0 ? $"이번 전투 {battlePercent}" : "이번 전투 표본 부족")}"
            : text;

        return new TierFooterChip(true, tier.TierRank, text, caption, tip);
    }
}
