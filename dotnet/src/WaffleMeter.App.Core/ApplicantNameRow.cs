namespace WaffleMeter.App.Core;

/// <summary>파티 신청 카드의 첫 줄: 직업 아이콘 · 닉네임 · 등급 칩 · 전투력 칩.</summary>
public static class ApplicantNameRow
{
    /// <summary>등급 칩을 다음 줄로 내릴 것인가. 한 줄에 두면 닉네임이 잘리는 폭이면 내린다 — 누가 신청했는지가 먼저다.</summary>
    /// <param name="name">닉네임을 다 그리는 데 드는 폭.</param>
    /// <param name="tier">등급 칩의 폭(여백 포함). 칩이 없으면 0.</param>
    public static bool TierBelow(double width, double icon, double name, double tier, double power) =>
        tier > 0 && icon + name + tier + power > width;
}
