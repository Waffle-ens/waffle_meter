using WaffleMeter.Capture;

namespace WaffleMeter.App.Core;

/// <summary>
/// 필드보스 리젠 알림의 "이미 울렸다" 장부. 매초 평가되는 <see cref="FieldBossAlarm.DueAlerts"/> 의 결과에서
/// <b>지금 처음 울려야 할 것만</b> 골라 준다.
/// <para>보통의 보스는 (보스, 리젠 시각, N분 전) 마다 한 번이다. <b>함께 뜨는 묶음</b>
/// (<see cref="FieldBossCatalog.AlarmGroup"/> — 수호신장 나흐마 하층 ×3 · 중층 ×2)은 그 묶음의 한 번의 출현에
/// N분 전마다 한 번이다: 피커에서 몇 줄을 켜 두었든 같은 순간에 다섯 장이 쌓이지 않는다.</para>
/// <para>App.Wpf 의 <c>AlarmController</c> 안에 있던 사전을 여기로 옮긴 것이다 — 저쪽에는 테스트 프로젝트가 없다.</para>
/// </summary>
public sealed class FieldBossAlarmLedger
{
    /// <summary>묶음 안의 두 리젠 시각이 이 안이면 <b>같은 출현</b>으로 본다. 실캡처에서 한 맵의 나흐마들은
    /// 밀리초까지 같은 값을 싣지만(2026-11-26 하층), 하층과 중층은 서로 다른 맵의 표라 같은 날 캡처로 맞춰 본
    /// 적이 없다 — 몇 초 어긋나도 두 번 울리지 않게 여유를 둔다. 다음 출현은 이틀 뒤라 넓어도 겹치지 않는다.</summary>
    public const long SameSpawnWindowMs = 5 * 60_000L;

    // 보통 보스: 키 → 리젠 시각. 리젠이 지나면 다시 due 가 될 수 없으므로 그때 지운다.
    private readonly Dictionary<string, long> _shown = new();

    // 묶음: 이미 울린 (묶음, N분 전, 그때의 리젠 시각).
    private readonly List<(int Group, int LeadMinutes, long TargetMs)> _shownGroups = new();

    /// <summary>
    /// <paramref name="due"/> 가운데 지금 울릴 것. 돌려준 것은 울린 것으로 적는다 — 호출자가 울리지 않을 것
    /// (피커에서 끈 보스, 전투 중 음소거)은 <b>넘기기 전에</b> 걸러야 한다. 그래야 전투가 끝난 뒤 다시 울릴 수 있다.
    /// <para>묶음의 대표는 표 순서로 가장 앞선 것이다(하층 → 중층). 사전 순회 순서에 맡기면 같은 설정에서 어느
    /// 날은 "수호신장 나흐마", 어느 날은 "분노한 수호신장 나흐마" 가 울린다.</para>
    /// </summary>
    public IReadOnlyList<FieldBossAlarm.Due> Admit(IEnumerable<FieldBossAlarm.Due> due, long nowMs)
    {
        Prune(nowMs);

        var fire = new List<FieldBossAlarm.Due>();
        foreach (FieldBossAlarm.Due d in due.OrderBy(d => FieldBossCatalog.DisplayOrder(d.Code)))
        {
            int group = FieldBossCatalog.AlarmGroup(d.Code);
            if (group == 0)
            {
                if (_shown.TryAdd(FieldBossAlarm.Key(d), d.TargetMs))
                {
                    fire.Add(d);
                }

                continue;
            }

            if (_shownGroups.Exists(s =>
                    s.Group == group
                    && s.LeadMinutes == d.LeadMinutes
                    && Math.Abs(s.TargetMs - d.TargetMs) <= SameSpawnWindowMs))
            {
                continue; // 이 출현의 이 N분 전 알림은 묶음의 다른 슬롯이 이미 울렸다
            }

            _shownGroups.Add((group, d.LeadMinutes, d.TargetMs));
            fire.Add(d);
        }

        return fire;
    }

    /// <summary>다시는 due 가 될 수 없는 기록을 지운다. 통째로 비우지 않는다 — 아직 N분 전 구간 안에 있는 다른
    /// 알림이 다시 울린다.</summary>
    private void Prune(long nowMs)
    {
        if (_shown.Count > 0)
        {
            foreach (string key in _shown.Where(kv => kv.Value <= nowMs).Select(kv => kv.Key).ToList())
            {
                _shown.Remove(key);
            }
        }

        // 묶음은 여유만큼 더 둔다: 기록보다 조금 늦게 뜨는 슬롯이 아직 due 일 수 있다.
        _shownGroups.RemoveAll(s => s.TargetMs + SameSpawnWindowMs <= nowMs);
    }
}
