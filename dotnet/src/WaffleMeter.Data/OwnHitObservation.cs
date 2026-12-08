namespace WaffleMeter.Data;

/// <summary>
/// 본인(executor)이 <b>직접</b> 친 피해 한 번 — 소환수·설치물은 actor 가 달라 여기 오지 않는다. 공격 방향 오버레이의
/// 입력이다. 어떤 타격을 맞다/틀리다로 셀지는 데이터 계층이 정하지 않는다(App.Core <c>AttackDirectionPolicy</c>).
/// </summary>
/// <param name="Position">0x3804 위치 바이트: 1 = 후방, 2 = 정면, 0 = 측면·무방향·자료 없음.</param>
/// <param name="Dot">지속 피해 틱(방향 바이트가 없다).</param>
/// <param name="Damage">피해량.</param>
/// <param name="OnCurrentBossTarget">지금 전투 타깃이 이 보스(허수아비 시험 모드면 그 허수아비)인가.</param>
public readonly record struct OwnHitObservation(int Position, bool Dot, long Damage, bool OnCurrentBossTarget);
