using System.Globalization;
using WaffleMeter.Capture;

namespace WaffleMeter.App.Core;

public enum ScheduleKind { Shugo, FieldBoss, Kaira, Custom }

/// <summary>남은 시간의 색 단계.</summary>
public enum ScheduleStage { Far, Within10, Within5, Within1, Now }

/// <summary>일정 타이머의 한 줄.</summary>
public sealed record ScheduleRow(ScheduleKind Kind, string Title, long TargetMs);

/// <summary>무엇을 보여 줄지. 알림을 켰는지와는 따로다 — 소리는 끄고 시간만 보는 사람이 있다.</summary>
/// <param name="WithinMinutes">이 시간 안에 오는 것만. 0 이면 언제나.</param>
public sealed record ScheduleTimerOptions(bool Shugo, bool FieldBoss, bool Kaira, bool Custom, int WithinMinutes, int MaxRows);

/// <summary>
/// 일정 타이머가 보여 줄 줄을 지금 시각에서 계산한다. 시각은 전부 알림이 쓰는 원천에서 온다 — 슈고 페스타는 사용자
/// 시계의 매시 정각, 감시자 카이라는 <see cref="KairaAlarm"/>, 커스텀 알람은 사용자 시계, 필드보스는 알림과 같은
/// 표(월드맵을 연 지역만). 모르는 시각은 줄을 만들지 않는다.
/// </summary>
public static class ScheduleTimers
{
    /// <summary>시각이 된 줄을 "지금" 으로 남겨 두는 시간. 그 뒤에 얼마나 이어지는지는 모르므로 더 주장하지 않는다.</summary>
    public const long NowMs = 60_000L;

    /// <param name="fieldBossTimers">보스 코드 → 리젠 시각. 알림에 넘기는 것과 같은 표.</param>
    public static IReadOnlyList<ScheduleRow> Build(
        DateTimeOffset now,
        ScheduleTimerOptions options,
        IReadOnlyDictionary<int, long> fieldBossTimers,
        IReadOnlySet<int> disabledBosses,
        IEnumerable<CustomAlarm> customAlarms)
    {
        long nowMs = now.ToUnixTimeMilliseconds();
        DateTime local = now.DateTime;
        var rows = new List<ScheduleRow>();
        if (options.Shugo)
        {
            // 정각이 된 1분은 이번 회차를, 그 뒤로는 다음 정각을 센다.
            DateTime hour = local.Date.AddHours(local.Hour);
            rows.Add(new ScheduleRow(ScheduleKind.Shugo, "슈고 페스타", ToMs(local.Minute == 0 ? hour : hour.AddHours(1), now.Offset)));
        }

        if (options.Kaira)
        {
            rows.Add(new ScheduleRow(ScheduleKind.Kaira, "감시자 카이라", KairaAlarm.NextSpawnMs(nowMs)));
        }

        if (options.FieldBoss)
        {
            rows.AddRange(FieldBosses(fieldBossTimers, disabledBosses, nowMs));
        }

        if (options.Custom)
        {
            foreach (CustomAlarm alarm in customAlarms)
            {
                if (NextCustom(alarm, local) is { } next)
                {
                    rows.Add(new ScheduleRow(ScheduleKind.Custom, alarm.Title, ToMs(next, now.Offset)));
                }
            }
        }

        long horizon = options.WithinMinutes <= 0 ? long.MaxValue : nowMs + (options.WithinMinutes * 60_000L);
        return rows
            .Where(r => r.TargetMs + NowMs > nowMs && r.TargetMs <= horizon)
            .OrderBy(r => r.TargetMs).ThenBy(r => r.Kind)
            .Take(options.MaxRows)
            .ToArray();
    }

    /// <summary>창을 띄울지. 보여 줄 줄이 없으면 숨는다.</summary>
    public static bool IsVisible(bool show, bool overlaysShown, int rows, bool hideInCombat, bool inCombat) =>
        show && overlaysShown && rows > 0 && !(hideInCombat && inCombat);

    /// <summary>시각 뒤에 붙는 말: "20:00 시작", "21:00 출현".</summary>
    public static string VerbOf(ScheduleKind kind) => kind switch
    {
        ScheduleKind.Shugo => "시작",
        ScheduleKind.Custom => "알람",
        _ => "출현",
    };

    public static ScheduleStage StageOf(long targetMs, long nowMs) => (targetMs - nowMs) switch
    {
        <= 0 => ScheduleStage.Now,
        <= 60_000L => ScheduleStage.Within1,
        <= 5 * 60_000L => ScheduleStage.Within5,
        <= 10 * 60_000L => ScheduleStage.Within10,
        _ => ScheduleStage.Far,
    };

    /// <summary>10분 안쪽은 "4:18", 한 시간 안쪽은 "26분", 그 밖은 "1시간 12분". 초는 올림이라 0:00 이 보이지 않는다.</summary>
    public static string RemainingText(long targetMs, long nowMs)
    {
        long left = targetMs - nowMs;
        if (left <= 0)
        {
            return "지금";
        }

        long seconds = (left + 999) / 1000, minutes = seconds / 60;
        if (seconds <= 600)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds % 60:00}");
        }

        return minutes < 60 ? $"{minutes}분" : minutes % 60 == 0 ? $"{minutes / 60}시간" : $"{minutes / 60}시간 {minutes % 60}분";
    }

    private static IEnumerable<ScheduleRow> FieldBosses(IReadOnlyDictionary<int, long> timers, IReadOnlySet<int> disabled, long nowMs)
    {
        var groups = new List<(int Group, long TargetMs)>();
        foreach ((int code, long target) in timers.OrderBy(t => FieldBossCatalog.DisplayOrder(t.Key)))
        {
            if (target + NowMs <= nowMs || disabled.Contains(code)
                || FieldBossCatalog.HasOwnAlarm(code) || FieldBossCatalog.IsRemovedFromGame(code))
            {
                continue;
            }

            // 함께 뜨는 묶음은 알림처럼 한 줄이다.
            int group = FieldBossCatalog.AlarmGroup(code);
            if (group != 0)
            {
                if (groups.Exists(g => g.Group == group && Math.Abs(g.TargetMs - target) <= FieldBossAlarmLedger.SameSpawnWindowMs))
                {
                    continue;
                }

                groups.Add((group, target));
            }

            yield return new ScheduleRow(ScheduleKind.FieldBoss, FieldBossCatalog.Name(code), target);
        }
    }

    /// <summary>이 알람이 다음에 울리는 시각(울리는 그 1분은 지금 회차). 꺼져 있으면 없다.</summary>
    private static DateTime? NextCustom(CustomAlarm alarm, DateTime local)
    {
        DateTime minute = local.Date.AddHours(local.Hour).AddMinutes(local.Minute);
        for (int day = 0; day <= 7; day++)
        {
            DateTime at = local.Date.AddDays(day).AddHours(alarm.Hour).AddMinutes(alarm.Minute);
            if (at >= minute && CustomAlarmSchedule.IsDue(alarm, at))
            {
                return at;
            }
        }

        return null;
    }

    private static long ToMs(DateTime local, TimeSpan offset) =>
        new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), offset).ToUnixTimeMilliseconds();
}
