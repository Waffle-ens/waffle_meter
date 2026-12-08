namespace WaffleMeter.Capture;

/// <summary>
/// 보스에게 걸리는 <b>무적</b> 어보노멀 5종. 상세창 「공격 가동률」의 분모에서 이 구간을 뺀다 — 보스가 무적인
/// 동안은 아무도 칠 수 없으니, 그 시간을 "안 친 시간"으로 세면 기믹 페이즈가 긴 보스일수록 가동률이 억울하게 깎인다.
///
/// <para><b>왜 전용 가로채기인가.</b> 다섯 코드 모두 <c>ParseBuffPacket</c> 의 코드 대역 게이트
/// (110,000,000~199,999,999 / 20,000,000~29,999,999) 밖이라 지금까지는 버프 저장소에 닿기 전에 버려졌다.
/// 대역을 넓히면 무관한 시스템 어보노멀이 오버레이·가동률 표로 쏟아지므로, <see cref="TrialAffixCatalog"/>·
/// <see cref="SoloModeBuffCatalog"/> 와 같은 모양으로 <b>이 다섯 개만</b> 꺼낸다.</para>
///
/// <para>출처: 우리 <c>buff.json</c> 에서 다섯 코드 모두 이름이 「무적」이다(아이콘은 Invincible / HpBarrier 계열).
/// 같은 이름의 다른 코드가 더 있을 수 있지만, 보스에게 실제로 걸리는 것이 확인된 집합만 둔다 — 플레이어용 무적까지
/// 넣어도 보스 엔티티로만 조회하니 해는 없지만, 근거 없는 코드를 늘리는 건 검증을 어렵게만 한다.</para>
/// </summary>
public static class BossImmunityCatalog
{
    /// <summary>이 코드가 보스 무적 어보노멀인가.</summary>
    public static bool IsImmunity(int skillCode) =>
        skillCode is 483 or 599 or 12_000_401 or 18_011_901 or 18_018_924;
}
