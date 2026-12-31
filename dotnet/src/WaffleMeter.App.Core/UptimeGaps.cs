using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>손을 놓은 구간 하나(전투 시작 기준 ms).</summary>
public readonly record struct UptimeGap(int StartMs, int EndMs)
{
    public int LengthMs => EndMs - StartMs;

    /// <summary>"1:05 – 1:18".</summary>
    public string RangeText => $"{Clock(StartMs)} – {Clock(EndMs)}";

    public string LengthText => AttackUptimeSummary.Seconds(LengthMs);

    private static string Clock(int ms) => $"{ms / 60_000}:{ms / 1000 % 60:D2}";
}

/// <summary>가동률 띠에서 공백을 찾고 확대할 범위를 정한다.</summary>
public static class UptimeGaps
{
    /// <summary>확대할 때 공백 앞뒤로 함께 보여 주는 시간.</summary>
    public const int ZoomPaddingMs = 5_000;

    /// <summary>긴 순. 길이가 같으면 먼저 온 것부터.</summary>
    public static IReadOnlyList<UptimeGap> Longest(AttackUptime? uptime) =>
        uptime is null
            ? []
            : uptime.Segments()
                .Where(s => s.Kind == UptimeSegmentKind.Gap)
                .Select(s => new UptimeGap(s.StartMs, s.EndMs))
                .OrderByDescending(g => g.LengthMs)
                .ThenBy(g => g.StartMs)
                .ToList();

    /// <summary>그 시각의 공백. 띠에서 1~2px 로 그려지는 짧은 공백도 누를 수 있게 <paramref name="toleranceMs"/> 만큼
    /// 빗나간 것까지 받고, 여럿이면 가장 가까운 것을 고른다.</summary>
    public static UptimeGap? At(AttackUptime? uptime, double ms, double toleranceMs)
    {
        UptimeGap? best = null;
        double distance = double.MaxValue;
        foreach (UptimeGap g in Longest(uptime))
        {
            double d = ms < g.StartMs ? g.StartMs - ms : ms > g.EndMs ? ms - g.EndMs : 0;
            if (d <= toleranceMs && d < distance)
            {
                best = g;
                distance = d;
            }
        }

        return best;
    }

    /// <summary>공백과 그 앞뒤 5초. 전투 밖으로는 나가지 않는다.</summary>
    public static (int FromMs, int ToMs) Zoom(UptimeGap gap, int durationMs) =>
        (Math.Max(gap.StartMs - ZoomPaddingMs, 0), Math.Min(gap.EndMs + ZoomPaddingMs, durationMs));
}
