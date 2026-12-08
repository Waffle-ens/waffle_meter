namespace WaffleMeter.App.Core;

/// <summary>요약 카드의 스킬 한 줄. <see cref="Share"/> 는 0..1(이 사람 총 피해 대비).</summary>
public sealed record HoverSkillLine(int Code, string Name, long Damage, double Share);

/// <summary>요약 카드의 버프 한 줄. <see cref="Rate"/> 는 0..100(가동률 %).</summary>
public sealed record HoverBuffLine(int Code, string Name, double Rate, bool Pinned);

/// <summary>
/// 미터 행에 마우스를 올렸을 때 뜨는 요약 카드의 숫자들. 전부 <see cref="DetailModel"/> 에서 뽑는다 — 상세창과
/// <b>같은 계산</b>이라 두 화면이 서로 다른 값을 말할 수 없다. 순수 함수(WPF 없음)라 헤드리스로 고정한다.
///
/// <para><b>계산 시점.</b> 툴팁이 열리는 순간 한 번만 만든다. 미터는 500ms 마다 행을 다시 그리는데, 그때마다
/// 스킬/버프 집계를 돌리면 아무도 안 보는 카드에 매 틱 비용을 쓰게 된다.</para>
/// </summary>
public sealed record RowHoverSummary(
    long TotalDamage,
    double Dps,
    double CritPct,
    double BackPct,
    double FrontPct,
    double StrongPct,
    double PerfectPct,
    double ParryPct,
    int HitCount,
    long CombatMs,
    IReadOnlyList<HoverSkillLine> Skills,
    IReadOnlyList<HoverBuffLine> Buffs)
{
    /// <summary>「전투 강화 주문서」(buff.json 22104011). 거의 모든 사람이 전투 내내 유지해야 하는 소모품이라
    /// "켜 뒀나"가 요약에서 가장 먼저 확인할 줄이다 — 가동률 순위와 상관없이 맨 위에 고정한다.</summary>
    public const int PinnedBuffCode = 22104011;

    public const int DefaultTopSkills = 5;
    public const int DefaultTopBuffs = 5;

    /// <param name="model">그 행 플레이어의 상세 모델.</param>
    /// <param name="topSkills">스킬 줄 수(피해 순).</param>
    /// <param name="topBuffs">버프 줄 수. 고정 줄(주문서)도 이 수에 포함된다.</param>
    public static RowHoverSummary From(DetailModel model, int topSkills = DefaultTopSkills, int topBuffs = DefaultTopBuffs)
    {
        // 그룹은 이미 피해 순이다(DetailModel.BuildGroups). 0 피해 행은 요약에서 의미가 없다.
        var skills = model.Skills
            .Select(g => g.Merged)
            .Where(r => r.Damage > 0)
            .Take(Math.Max(0, topSkills))
            .Select(r => new HoverSkillLine(r.Code, r.Name, r.Damage, r.Ratio))
            .ToList();

        // 「남이 준 버프」는 뺀다 — 호법성 진언처럼 파티 전원에게 90%로 떠 있는 줄이 다섯 칸을 다 차지하면 이 사람이
        // 무엇을 유지했는지 하나도 안 보인다(상세창이 그 섹션을 기본으로 접는 것과 같은 이유). 발동형(횟수) 줄도
        // 가동률이 아니라서 뺀다.
        var candidates = model.Buffs
            .Where(s => !s.FromOtherPlayers)
            .SelectMany(s => s.Rows)
            .Where(r => r.Count is null && r.Rate > 0)
            .ToList();

        var buffs = new List<HoverBuffLine>();
        DetailBuffRow? pinned = candidates
            .Where(r => IsPinned(r.Code))
            .OrderByDescending(r => r.Rate)
            .FirstOrDefault();
        if (pinned != null && topBuffs > 0)
        {
            buffs.Add(new HoverBuffLine(pinned.Code, pinned.Name, pinned.Rate, Pinned: true));
        }

        foreach (DetailBuffRow r in candidates.Where(r => !IsPinned(r.Code)).OrderByDescending(r => r.Rate))
        {
            if (buffs.Count >= topBuffs)
            {
                break;
            }

            buffs.Add(new HoverBuffLine(r.Code, r.Name, r.Rate, Pinned: false));
        }

        double dps = model.CombatMs > 0 ? model.TotalDamage / (model.CombatMs / 1000.0) : 0.0;
        return new RowHoverSummary(
            model.TotalDamage, dps,
            model.CritPct, model.BackPct, model.FrontPct, model.StrongPct, model.PerfectPct, model.ParryPct,
            model.HitCount, model.CombatMs, skills, buffs);
    }

    /// <summary>주문서 판정. 대표 코드는 buff.json 의 8자리(22104011)로 오지만, 런타임이 효과 단위 9자리
    /// (221040111)로 실어 오는 경우까지 같은 버프로 본다.</summary>
    public static bool IsPinned(int code) =>
        code == PinnedBuffCode || (code >= 100_000_000 && code / 10 == PinnedBuffCode);
}
