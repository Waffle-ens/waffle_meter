using System.Text.Json.Serialization;

namespace WaffleMeter.Data;

/// <summary>구간 띠 한 칸의 종류 — 상세창 가동률 막대가 색을 고르는 기준.</summary>
public enum UptimeSegmentKind
{
    Active,
    Gap,
    Immune,
}

/// <summary>전투 시작 기준 [StartMs, EndMs) 한 칸.</summary>
public readonly record struct UptimeSegment(UptimeSegmentKind Kind, int StartMs, int EndMs)
{
    public int LengthMs => EndMs - StartMs;
}

/// <summary>
/// 보스 「공격 가동률」 — 한 플레이어가 전투 중 <b>보스를 치고 있던 시간</b>의 비율. 상세창 표시 전용이다:
/// DPS 도, 업로드 페이로드도 이 값을 읽지 않는다.
///
/// <para><b>정의.</b> 직접 타격 하나가 그 시각부터 <see cref="HitWindowMs"/>(3초) 동안을 "치고 있었다"로 덮는다.
/// 덮인 구간의 합집합이 <see cref="ActiveMs"/>, 분모는 전투 시간에서 보스 무적 시간을 뺀 <see cref="AvailableMs"/>다.
/// 3초인 이유: AION2 의 평타·연계 주기가 1~2초대라, 쉬지 않고 치는 사람은 창이 끊기지 않고 이어지고 손을 놓은
/// 구간만 공백으로 드러난다. 창이 너무 짧으면 시전 모션이 긴 스킬 사이가 공백으로 잡히고, 너무 길면 실제 공백을 덮는다.</para>
///
/// <para><b>무적 구간의 처리.</b> 무적 안에 떨어진 타격은 세지 않고, 무적 직전 타격의 3초 창은 무적 시작에서 자른다 —
/// 그래야 활동 구간이 무적 구간과 절대 겹치지 않아 "활동 + 공백 + 무적 = 전투 시간"이 성립한다.</para>
///
/// <para><b>저장 포맷.</b> 구간을 <c>[s0, e0, s1, e1, …]</c> 평탄 int 배열(전투 시작 기준 ms)로 둔다. 튜플 목록은
/// System.Text.Json 이 필드로 보고 <c>{}</c>로 써 버리는 함정이 있어(BattleHistoryStore 주석) 피했고, 전투 하나에
/// 수백 구간이라 이 모양이 파일 크기로도 가장 싸다. 계산 프로퍼티는 <see cref="JsonIgnoreAttribute"/>로 뺀다 —
/// 안 빼면 get 전용 프로퍼티까지 직렬화돼 파일에 중복 값이 실린다.</para>
/// </summary>
/// <param name="DurationMs">전투 시간(ms). 구간은 전부 [0, DurationMs] 안에 있다.</param>
/// <param name="Active">치고 있던 구간들(정렬·병합됨).</param>
/// <param name="Immune">보스 무적 구간들(정렬·병합됨).</param>
public sealed record AttackUptime(int DurationMs, int[] Active, int[] Immune)
{
    /// <summary>직접 타격 하나가 덮는 시간.</summary>
    public const int HitWindowMs = 3000;

    /// <summary>하루를 넘는 전투는 시계 사고다 — 계산하지 않는다.</summary>
    public const int MaxDurationMs = 86_400_000;

    [JsonIgnore]
    public int ActiveMs => Length(Active);

    [JsonIgnore]
    public int ImmuneMs => Length(Immune);

    /// <summary>칠 수 있었던 시간 = 전투 시간 − 무적 시간.</summary>
    [JsonIgnore]
    public int AvailableMs => Math.Max(DurationMs - ImmuneMs, 0);

    /// <summary>가동률(0~1). 칠 수 있었던 시간이 0이면 정의되지 않으므로 null.</summary>
    [JsonIgnore]
    public double? Rate => AvailableMs > 0 ? Math.Min((double)ActiveMs / AvailableMs, 1.0) : null;

    /// <summary>가장 긴 공백(활동도 무적도 아닌 연속 구간).</summary>
    [JsonIgnore]
    public int LongestGapMs => Segments().Where(s => s.Kind == UptimeSegmentKind.Gap).Select(s => s.LengthMs).DefaultIfEmpty(0).Max();

    /// <summary>[0, DurationMs] 를 활동·공백·무적으로 빈틈없이 나눈 띠. 시각 오름차순.</summary>
    public IReadOnlyList<UptimeSegment> Segments()
    {
        var marks = new List<(int Start, int End, UptimeSegmentKind Kind)>(Active.Length / 2 + Immune.Length / 2);
        for (int i = 0; i + 1 < Active.Length; i += 2) marks.Add((Active[i], Active[i + 1], UptimeSegmentKind.Active));
        for (int i = 0; i + 1 < Immune.Length; i += 2) marks.Add((Immune[i], Immune[i + 1], UptimeSegmentKind.Immune));
        marks.Sort((a, b) => a.Start.CompareTo(b.Start));

        var result = new List<UptimeSegment>(marks.Count * 2 + 1);
        int cursor = 0;
        foreach ((int start, int end, UptimeSegmentKind kind) in marks)
        {
            int s = Math.Clamp(start, cursor, DurationMs);
            int e = Math.Clamp(end, s, DurationMs);
            if (s > cursor) result.Add(new UptimeSegment(UptimeSegmentKind.Gap, cursor, s));
            if (e > s) result.Add(new UptimeSegment(kind, s, e));
            cursor = Math.Max(cursor, e);
        }

        if (cursor < DurationMs) result.Add(new UptimeSegment(UptimeSegmentKind.Gap, cursor, DurationMs));
        return result;
    }

    /// <summary>
    /// 타격 시각들(전투 시작 기준 ms)과 무적 구간으로 가동률을 만든다.
    /// <para>타격은 [0, DurationMs) 안의 것만 센다(끝 시각 정각의 타격은 덮을 시간이 없다). 각 타격은
    /// <c>[t, min(t + 3초, 다음 무적 시작))</c>을 덮고, 무적 안에 떨어진 타격은 버린다.</para>
    /// </summary>
    public static AttackUptime Build(int durationMs, IEnumerable<int> hitOffsets, IReadOnlyList<int> immune)
    {
        int[] im = Normalize(immune, durationMs);
        var active = new List<int>();
        int i = 0;
        foreach (int hit in hitOffsets.Order())
        {
            if (hit < 0 || hit >= durationMs)
            {
                continue;
            }

            // 이 타격보다 먼저 끝난 무적은 지나간다. 남은 첫 무적이 이 타격을 품으면 버리고, 아니면 그 시작이 창의 상한이다.
            while (i < im.Length && im[i + 1] <= hit) i += 2;
            if (i < im.Length && im[i] <= hit)
            {
                continue;
            }

            int ceiling = i < im.Length ? im[i] : durationMs;
            Append(active, hit, Math.Min(hit + HitWindowMs, ceiling));
        }

        return new AttackUptime(durationMs, active.ToArray(), im);
    }

    /// <summary>
    /// 피해가 <b>실제로 들어간</b> 무적 구간을 버린다. 무적인데 피해가 들어갔다면 그 구간은 우리 해석(코드·slot
    /// 매칭·만료 추정)이 틀린 것이다 — 그대로 두면 분모가 줄어 가동률이 부풀고, 그 안의 타격은 "무적 중"이라며 버려진다.
    /// <paramref name="damageOffsets"/> 는 누구의 것이든 피해 &gt; 0 인 타격 시각(전투 시작 기준 ms)이다.
    /// </summary>
    public static int[] ExcludeContradicted(IReadOnlyList<int> immune, IEnumerable<int> damageOffsets)
    {
        if (immune.Count == 0)
        {
            return [];
        }

        int[] im = Normalize(immune, int.MaxValue);
        var contradicted = new HashSet<int>();
        foreach (int t in damageOffsets)
        {
            int idx = Array.BinarySearch(im, t);
            int at = idx >= 0 ? idx : ~idx - 1;

            // 짝수 인덱스 = 어떤 구간의 시작 이상 · 그 끝 미만(정확히 끝 값이면 홀수 인덱스로 떨어진다).
            // 시작 정각의 피해는 무적 직전 타격의 도착 지연일 수 있어 경계는 반열림 [s, e) 로 둔다 — 시작값과 같으면
            // BinarySearch 가 짝수 인덱스를 돌려주므로 모순으로 센다.
            if (at >= 0 && at % 2 == 0)
            {
                contradicted.Add(at);
            }
        }

        if (contradicted.Count == 0)
        {
            return im;
        }

        var kept = new List<int>(im.Length);
        for (int k = 0; k < im.Length; k += 2)
        {
            if (!contradicted.Contains(k))
            {
                kept.Add(im[k]);
                kept.Add(im[k + 1]);
            }
        }

        return kept.ToArray();
    }

    /// <summary>정렬된 입력에 구간 하나를 붙인다. 직전 구간과 맞닿거나 겹치면 합친다.</summary>
    public static void Append(List<int> ranges, int start, int end)
    {
        if (end <= start)
        {
            return;
        }

        if (ranges.Count > 0 && ranges[^1] >= start)
        {
            ranges[^1] = Math.Max(ranges[^1], end);
            return;
        }

        ranges.Add(start);
        ranges.Add(end);
    }

    /// <summary>평탄 구간 배열을 [0, limit] 로 자르고 시작 순 정렬 + 병합한다. 짝이 안 맞는 꼬리는 버린다.</summary>
    private static int[] Normalize(IReadOnlyList<int> flat, int limit)
    {
        var pairs = new List<(int S, int E)>(flat.Count / 2);
        for (int k = 0; k + 1 < flat.Count; k += 2)
        {
            int s = Math.Max(flat[k], 0);
            int e = Math.Min(flat[k + 1], limit);
            if (e > s) pairs.Add((s, e));
        }

        pairs.Sort((a, b) => a.S.CompareTo(b.S));
        var merged = new List<int>(pairs.Count * 2);
        foreach ((int s, int e) in pairs) Append(merged, s, e);
        return merged.ToArray();
    }

    private static int Length(int[] intervals)
    {
        int total = 0;
        for (int k = 0; k + 1 < intervals.Length; k += 2)
        {
            total += intervals[k + 1] - intervals[k];
        }

        return total;
    }
}
