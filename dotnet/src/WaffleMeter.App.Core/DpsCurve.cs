namespace WaffleMeter.App.Core;

/// <summary>DPS 그래프가 한 시점의 값을 무엇으로 그리나.</summary>
public enum DpsCurveMode
{
    /// <summary>3초씩 묶은 평균. 손을 놓은 구간이 선의 끊김으로 드러난다.</summary>
    ThreeSeconds,

    /// <summary>그 시점까지의 최근 10초 평균.</summary>
    RecentTen,

    /// <summary>전투 시작부터 그 시점까지의 평균 — 그 순간 미터에 떠 있던 DPS.</summary>
    Cumulative,
}

/// <summary>
/// 한 사람의 초당 피해를 곡선으로 바꾼 것. 시각은 전부 <b>전투 시작부터 흐른 초</b>다.
/// <para>원본 배열의 칸은 벽시계의 1초이고 전투는 그 중간에 시작하고 끝난다. 그래서 첫 칸과 끝 칸은 1초보다 짧고,
/// 칸 수로 나누면 미터의 DPS 와 어긋난다. 나눗셈은 언제나 그 창에 실제로 든 시간으로 한다 — 전투 초반의
/// 「최근 10초」도 10이 아니라 흐른 시간으로 나눈다.</para>
/// </summary>
public sealed class DpsCurve
{
    /// <summary>나누는 시간의 하한. 첫 칸이 0.05초일 때 한 방이 20배로 튀지 않게 한다.</summary>
    private const double MinSeconds = 1.0;

    private const int RecentWindow = 10;
    private const int BucketSeconds = 3;

    private DpsCurve(double[] times, double[] values, IReadOnlyList<(double Sec, double Value)> points, double average)
    {
        Times = times;
        Values = values;
        Points = points;
        Average = average;
    }

    /// <summary>칸마다 그 칸이 끝나는 시각(초). 끝 칸은 전투가 끝난 시각이다.</summary>
    public IReadOnlyList<double> Times { get; }

    /// <summary><see cref="Times"/> 의 각 시각에서 읽는 DPS.</summary>
    public IReadOnlyList<double> Values { get; }

    /// <summary>선이 지나는 점.</summary>
    public IReadOnlyList<(double Sec, double Value)> Points { get; }

    /// <summary>전투 전체 평균 = 미터의 DPS.</summary>
    public double Average { get; }

    /// <summary>칸이 끝나는 시각들. 사람과 무관하게 전투 하나에 하나뿐이라 곡선끼리 같은 칸 번호를 쓸 수 있다.</summary>
    public static double[] SlotTimes(int slots, long battleStartMs, long battleEndMs)
    {
        double duration = Math.Max(battleEndMs - battleStartMs, 0) / 1000.0;
        double lead = battleStartMs % 1000L / 1000.0;
        var times = new double[slots];
        for (int i = 0; i < slots; i++)
        {
            times[i] = Math.Clamp(i + 1 - lead, 0.0, duration);
        }

        return times;
    }

    public static DpsCurve Build(IReadOnlyList<long> perSecond, long battleStartMs, long battleEndMs, DpsCurveMode mode)
    {
        int n = perSecond.Count;
        double[] times = SlotTimes(n, battleStartMs, battleEndMs);
        double duration = Math.Max(battleEndMs - battleStartMs, 0) / 1000.0;
        double StartOf(int slot) => slot <= 0 ? 0.0 : times[slot - 1];

        // 앞에서부터의 합. 창의 합은 두 값의 차다.
        var total = new long[n + 1];
        for (int i = 0; i < n; i++)
        {
            total[i + 1] = total[i] + perSecond[i];
        }

        double Mean(int from, int toExclusive) =>
            (total[toExclusive] - total[from]) / Math.Max(times[toExclusive - 1] - StartOf(from), MinSeconds);

        var values = new double[n];
        var points = new List<(double Sec, double Value)>(n);
        for (int i = 0; i < n; i++)
        {
            int from = mode switch
            {
                DpsCurveMode.Cumulative => 0,
                DpsCurveMode.RecentTen => Math.Max(i + 1 - RecentWindow, 0),
                _ => i / BucketSeconds * BucketSeconds,
            };
            int to = mode == DpsCurveMode.ThreeSeconds ? Math.Min(from + BucketSeconds, n) : i + 1;
            values[i] = Mean(from, to);
            if (mode != DpsCurveMode.ThreeSeconds)
            {
                points.Add((times[i], values[i]));
            }
            else if (i == from)
            {
                points.Add(((StartOf(from) + times[to - 1]) / 2.0, values[i]));
            }
        }

        return new DpsCurve(times, values, points, n > 0 && duration > 0 ? total[n] / duration : 0.0);
    }

    /// <summary>
    /// 세로축의 꼭대기. 「최근 10초」와 「누적 평균」은 시작 직후 몇 초를 아주 짧은 시간으로 나누므로 첫 폭딜이 전투 내내의
    /// 값보다 몇 배 높게 튄다. 거기에 축을 맞추면 나머지가 바닥에 깔리니, 전투가 충분히 길면 처음 10초는 축을 정할 때
    /// 빼고 넘치는 부분은 위로 잘려 나가게 둔다. 시점 값은 자르지 않는다.
    /// </summary>
    public static double ScaleTop(IEnumerable<DpsCurve> curves, DpsCurveMode mode)
    {
        double top = 0;
        foreach (DpsCurve c in curves)
        {
            double end = c.Times.Count > 0 ? c.Times[^1] : 0;
            double skipUntil = mode != DpsCurveMode.ThreeSeconds && end >= RecentWindow * 2 ? RecentWindow : 0;
            foreach ((double sec, double value) in c.Points)
            {
                if (sec >= skipUntil)
                {
                    top = Math.Max(top, value);
                }
            }
        }

        return Math.Max(top, 1.0);
    }

    /// <summary>시각(초)에 가장 가까운 칸. 칸이 없으면 -1.</summary>
    public static int SlotAt(IReadOnlyList<double> times, double sec)
    {
        int best = -1;
        double distance = double.MaxValue;
        for (int i = 0; i < times.Count; i++)
        {
            double d = Math.Abs(times[i] - sec);
            if (d >= distance)
            {
                break; // 오름차순이라 멀어지기 시작하면 끝이다
            }

            best = i;
            distance = d;
        }

        return best;
    }

    /// <summary>한 칸에서 DPS 가 높은 순으로 세운 번호들(동점이면 원래 순서). 값이 없는 사람은 0으로 친다.</summary>
    public static IReadOnlyList<int> RankAt(IReadOnlyList<DpsCurve> curves, int slot) =>
        Enumerable.Range(0, curves.Count)
            .OrderByDescending(i => curves[i].ValueAt(slot))
            .ToList();

    public double ValueAt(int slot) => slot >= 0 && slot < Values.Count ? Values[slot] : 0.0;
}
