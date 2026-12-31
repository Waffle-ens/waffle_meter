using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>전투 시작 기준 [<paramref name="FromMs"/>, <paramref name="ToMs"/>) 구간.</summary>
public readonly record struct TimeRange(int FromMs, int ToMs)
{
    public int LengthMs => ToMs - FromMs;
}

/// <summary>누르면 그 구간으로 가는 단추 하나. 「그로기 합계」만 구간이 여럿이다.</summary>
/// <param name="Cut">그로기가 끝나는 신호를 못 봐서 전투 끝까지만 센 구간이 들어 있다.</param>
public sealed record RangePreset(string Label, IReadOnlyList<TimeRange> Ranges, bool Cut = false);

public sealed record RangePlayerRow(
    int Uid, long Damage, double Share, double Dps, double UsesPerMinute, double HitsPerMinute);

/// <param name="Uses">null = 시전 기록이 없는 피해(지속 피해·신석처럼 저절로 들어가는 것).</param>
public sealed record RangeSkillRow(
    string Name, string? GrantedBy, int? Uses, int Hits, double? UsesPerMinute, double HitsPerMinute, long Damage, double Share);

/// <summary>
/// 상세창 「구간 분석」의 계산. 고른 구간에 든 타격만 다시 더한다.
/// <para>DPS = 피해 ÷ 구간 초, 분당 값 = 횟수 × 60 ÷ 구간 초. 구간이 여럿이면 길이를 더해서 나눈다. 전투 전체를 고르면
/// 미터의 값과 같다.</para>
/// </summary>
public static class RangeAnalysis
{
    /// <summary>「전체 전투」, 「N차 그로기」, 그로기가 둘 이상이면 「그로기 합계」.</summary>
    public static IReadOnlyList<RangePreset> Presets(IReadOnlyList<GroggyWindow> groggy, int durationMs)
    {
        var presets = new List<RangePreset> { new("전체 전투", [new TimeRange(0, durationMs)]) };
        List<GroggyWindow> seen = groggy.Where(g => g.EndMs > g.StartMs).OrderBy(g => g.StartMs).ToList();
        presets.AddRange(seen.Select((g, i) =>
            new RangePreset($"{i + 1}차 그로기", [new TimeRange(g.StartMs, g.EndMs)], !g.EndSeen)));
        if (seen.Count > 1)
        {
            presets.Add(new RangePreset(
                "그로기 합계", seen.Select(g => new TimeRange(g.StartMs, g.EndMs)).ToList(), seen.Any(g => !g.EndSeen)));
        }

        return presets;
    }

    /// <summary>끌어서 고른 두 시각을 1초 눈금에 맞춘다. 짧아도 1초이고, 전투 밖으로 나가지 않는다.</summary>
    public static TimeRange Snap(double aSec, double bSec, int durationMs)
    {
        int slots = Math.Max((durationMs + 999) / 1000, 1); // 끝 칸은 1초보다 짧을 수 있다
        // 마지막 눈금은 정각이 아니라 전투가 끝난 시각이다. 끝까지 끌었는데 마지막 1초 미만이 빠지지 않게 한다.
        int Nearest(double sec) => sec * 1000 >= ((slots - 1) * 1000 + durationMs) / 2.0
            ? slots
            : Math.Clamp((int)Math.Round(sec), 0, slots - 1);
        int from = Math.Min(Nearest(Math.Min(aSec, bSec)), slots - 1);
        int to = Math.Max(Nearest(Math.Max(aSec, bSec)), from + 1);
        return new TimeRange(from * 1000, Math.Min(to * 1000, durationMs));
    }

    public static IReadOnlyList<RangePlayerRow> Players(
        BattleTrace trace,
        IReadOnlyList<int> shown,
        Func<int, IReadOnlyDictionary<string, AnalyzedSkill>> skillsOf,
        Func<int, IReadOnlyList<SkillCastRow>> castsOf,
        long battleStart, int durationMs, IReadOnlyList<TimeRange> ranges)
    {
        double seconds = Seconds(ranges);
        var sums = trace.Hits.ToDictionary(p => p.Key, p => p.Value.Select(s => Sum(s, ranges, durationMs))
            .Aggregate((Damage: 0L, Hits: 0), (a, b) => (a.Damage + b.Damage, a.Hits + b.Hits)));
        // 기여도의 분모는 미터와 같이 화면에 안 보이는 사람까지 더한 피해다.
        long total = sums.Values.Sum(s => s.Damage);
        return shown.Where(sums.ContainsKey).Select(uid =>
        {
            (long damage, int hits) = sums[uid];
            int uses = Uses(skillsOf(uid), castsOf(uid), battleStart, durationMs, ranges).Values.Sum();
            return new RangePlayerRow(
                uid, damage, total > 0 ? damage / (double)total : 0, damage / seconds, uses * 60 / seconds, hits * 60 / seconds);
        }).OrderByDescending(r => r.Damage).ToList();
    }

    /// <summary>스킬 탭과 같은 규칙으로 묶은(연계·같은 이름·지속 피해) 구간 안의 기록. 피해가 없던 스킬은 빠진다.</summary>
    public static IReadOnlyList<RangeSkillRow> Skills(
        IReadOnlyList<SkillHits> hits,
        IReadOnlyDictionary<string, AnalyzedSkill> skills,
        IReadOnlyList<SkillCastRow> casts,
        IReadOnlyDictionary<int, string>? grantedBy,
        long battleStart, int durationMs, IReadOnlyList<TimeRange> ranges)
    {
        double seconds = Seconds(ranges);
        var table = new Dictionary<string, AnalyzedSkill>();
        foreach (IGrouping<int, SkillHits> byCode in hits.GroupBy(h => h.Code))
        {
            string key = byCode.Key.ToString();
            (long damage, int times) = Sum(byCode.FirstOrDefault(h => !h.Dot), ranges, durationMs);
            (long dot, int ticks) = Sum(byCode.FirstOrDefault(h => h.Dot), ranges, durationMs);
            table[key] = new AnalyzedSkill
            {
                SkillCode = byCode.Key, Name = skills.GetValueOrDefault(key)?.Name,
                DamageAmount = (int)damage, Times = times, DotDamageAmount = (int)dot, DotTimes = ticks,
            };
        }

        Dictionary<string, int> uses = Uses(skills, casts, battleStart, durationMs, ranges);
        DetailModel model = DetailModel.Compute(table, [], [], 0, null, 0, 0, grantedBy: grantedBy);
        return model.Skills.Select(g =>
        {
            List<string> cast = g.Merged.IsDot ? [] : g.Children.Select(c => c.Name).Distinct().Where(uses.ContainsKey).ToList();
            int? used = cast.Count > 0 ? cast.Sum(n => uses[n]) : null;
            return new RangeSkillRow(
                g.Merged.Name, g.Merged.GrantedBy, used, g.Merged.Hits, used * 60 / seconds, g.Merged.Hits * 60 / seconds,
                g.Merged.Damage, g.Merged.Ratio);
        }).ToList();
    }

    /// <summary>
    /// 스킬 이름 → 구간 안에서 쓴 횟수. 이 전투에서 피해를 낸 스킬만 센다(시전 방송에는 진언·정령 교감처럼 누르지 않은 것도 온다).
    /// <para>한 번 쓴 스킬이 방송을 여러 번 내는 일이 많다(실측: 조준 화살은 쿨 27번에 방송 54번). 쿨타임을 돌린 적이 있는
    /// 스킬은 돌린 횟수가 곧 쓴 횟수이고, 쿨타임이 없는 스킬은 방송 수를 그대로 센다.</para>
    /// </summary>
    private static Dictionary<string, int> Uses(
        IReadOnlyDictionary<string, AnalyzedSkill> skills, IReadOnlyList<SkillCastRow> casts,
        long battleStart, int durationMs, IReadOnlyList<TimeRange> ranges)
    {
        HashSet<string?> damaging = skills.Values.Where(s => s.DamageAmount > 0 || s.DotDamageAmount > 0).Select(s => s.Name).ToHashSet();
        var uses = new Dictionary<string, int>();
        foreach (IGrouping<string, SkillCastRow> g in casts.Where(c => damaging.Contains(c.Name)).GroupBy(c => c.Name))
        {
            bool hasCooldown = g.Any(c => c.StartsCooldown);
            uses[g.Key] = g.Count(c => (c.StartsCooldown || !hasCooldown)
                && Inside(Math.Clamp(c.TimestampMs - battleStart, 0, durationMs), ranges, durationMs));
        }

        return uses;
    }

    private static (long Damage, int Hits) Sum(SkillHits? skill, IReadOnlyList<TimeRange> ranges, int durationMs)
    {
        long damage = 0;
        int count = 0;
        foreach ((int at, int amount) in skill?.Hits() ?? [])
        {
            if (Inside(at, ranges, durationMs))
            {
                damage += amount;
                count++;
            }
        }

        return (damage, count);
    }

    /// <summary>끝은 포함하지 않는다. 다만 전투 끝까지 고른 구간은 마지막 타격(= 전투가 끝난 시각)을 담는다.</summary>
    private static bool Inside(long at, IReadOnlyList<TimeRange> ranges, int durationMs)
    {
        foreach (TimeRange r in ranges)
        {
            if (at >= r.FromMs && (at < r.ToMs || (r.ToMs >= durationMs && at <= r.ToMs)))
            {
                return true;
            }
        }

        return false;
    }

    private static double Seconds(IReadOnlyList<TimeRange> ranges) => Math.Max(ranges.Sum(r => r.LengthMs), 1) / 1000.0;
}
