using System.Text.Json.Serialization;

namespace WaffleMeter.Data;

/// <summary>한 스킬이 넣은 타격 전부.</summary>
/// <param name="Code">스킬 표와 같은 코드(<see cref="AnalyzedSkill.SkillCode"/>).</param>
/// <param name="Dot">지속 피해 틱인가. 같은 코드라도 직접 타격과 따로 둔다.</param>
/// <param name="Rows"><c>[앞 타격과의 간격 ms, 피해, …]</c>, 시각 오름차순. 첫 간격은 전투 시작부터다. 절대 시각보다
/// 숫자가 짧아 파일이 작다.</param>
public sealed record SkillHits(int Code, bool Dot, int[] Rows)
{
    /// <summary>타격을 (전투 시작 기준 ms, 피해) 로 푼다.</summary>
    public IEnumerable<(int AtMs, int Damage)> Hits()
    {
        int at = 0;
        for (int i = 0; i + 1 < Rows.Length; i += 2)
        {
            at += Rows[i];
            yield return (at, Rows[i + 1]);
        }
    }
}

/// <summary>보스가 그로기였던 구간(전투 시작 기준 ms). 끝나는 신호를 못 받았으면 <paramref name="EndSeen"/> 이 거짓이고
/// 끝은 전투 종료다.</summary>
public sealed record GroggyWindow(int StartMs, int EndMs, bool EndSeen);

/// <summary>
/// 상세창 「구간 분석」의 원료: 누가 언제 무엇으로 얼마를 넣었나, 그때 보스 HP 와 그로기는 어땠나. 표시 전용이라
/// DPS 도 업로드도 읽지 않는다.
/// <para>1초로 묶지 않고 타격 시각을 그대로 둔다 — 그로기가 5초 남짓이라 1초 칸으로는 구간 피해가 크게 어긋난다.</para>
/// </summary>
/// <param name="Hits">uid → 스킬별 타격.</param>
/// <param name="BossHp">초마다의 보스 HP(최대치의 천분율). 아직 못 받은 초는 -1.</param>
public sealed record BattleTrace(Dictionary<int, List<SkillHits>> Hits, int[] BossHp, List<GroggyWindow> Groggy)
{
    /// <summary>기록에 남기는 사람 수. 수백 명이 치는 필드 보스에서 파일이 한없이 커지지 않게 한다.</summary>
    public const int MaxPlayers = 24;

    public static BattleTrace Empty => new([], [], []);

    [JsonIgnore]
    public bool HasHits => Hits.Count > 0;
}

/// <summary>
/// 엔티티별 HP 표본과 그로기 전이. 전투가 끝날 때 <see cref="BattleTrace"/> 로 잘라 낸다.
/// <para>쓰기는 캡처 소비자 스레드, 읽기는 UI 스레드(진행 중 전투의 상세창)라 락으로 감싼다.</para>
/// </summary>
public sealed class BossTraceLedger
{
    /// <summary>기억하는 HP 표본과 그로기 구간의 상한. 넘치면 오래된 것부터 버린다. HP 는 엔티티마다 초당 하나다.</summary>
    private const int MaxSamples = 14_400, MaxWindows = 1_024;

    /// <summary>전투보다 이만큼 넘게 먼저 시작한 그로기는 앞 전투의 것이다(끝 신호를 놓친 채 재풀).</summary>
    private const long LeadMs = 1_000L;

    private readonly List<(int Entity, long At, long Hp)> _hp = [];
    private readonly Dictionary<int, long> _open = [];
    private readonly Queue<(int Entity, long Start, long End)> _closed = new();
    private readonly Lock _gate = new();

    public void Hp(int entity, long at, long hp)
    {
        lock (_gate)
        {
            // 같은 초의 값은 마지막 것만 남긴다.
            if (_hp.Count > 0 && _hp[^1] is var last && last.Entity == entity && last.At / 1000 == at / 1000)
            {
                _hp[^1] = (entity, at, hp);
                return;
            }

            if (_hp.Count >= MaxSamples)
            {
                _hp.RemoveRange(0, MaxSamples / 4);
            }

            _hp.Add((entity, at, hp));
        }
    }

    /// <summary>그로기 상태 방송. 시작은 상태 3, 끝은 상태 3 이 아닌 첫 방송이다(실측 9회 모두 5.10~5.20초 뒤 만충 게이지).</summary>
    public void Groggy(int entity, bool on, long at)
    {
        lock (_gate)
        {
            if (on)
            {
                _open.TryAdd(entity, at);
            }
            else if (_open.Remove(entity, out long start) && at > start)
            {
                if (_closed.Count >= MaxWindows)
                {
                    _closed.Dequeue();
                }

                _closed.Enqueue((entity, start, at));
            }
        }
    }

    public List<GroggyWindow> GroggyIn(int entity, long start, long end)
    {
        var rows = new List<GroggyWindow>();
        void Add(long from, long to, bool seen)
        {
            if (from >= start - LeadMs && from < end && to > start)
            {
                rows.Add(new GroggyWindow((int)Math.Max(from - start, 0), (int)(Math.Min(to, end) - start), seen && to <= end));
            }
        }

        lock (_gate)
        {
            foreach ((int e, long from, long to) in _closed)
            {
                if (e == entity) Add(from, to, true);
            }

            if (_open.TryGetValue(entity, out long open)) Add(open, end, false);
        }

        return rows;
    }

    /// <summary>초마다의 HP 천분율. 새 값이 없던 초는 앞 값을 잇는다.</summary>
    public int[] HpIn(int entity, long start, long end, long maxHp)
    {
        if (maxHp <= 0 || end <= start)
        {
            return [];
        }

        var result = new int[(int)((end - start - 1) / 1000) + 1];
        Array.Fill(result, -1);
        lock (_gate)
        {
            foreach ((int e, long at, long hp) in _hp)
            {
                if (e == entity && at >= start - LeadMs && at <= end)
                {
                    int slot = (int)Math.Clamp((at - start) / 1000, 0, result.Length - 1);
                    result[slot] = (int)Math.Clamp(Math.Round(hp * 1000.0 / maxHp), 0, 1000);
                }
            }
        }

        if (result.All(v => v < 0))
        {
            return [];
        }

        for (int i = 1; i < result.Length; i++)
        {
            if (result[i] < 0) result[i] = result[i - 1];
        }

        // 전멸하면 보스가 제자리로 돌아가며 만피를 한 번 방송하는데, 종료 신호보다 1~2초 먼저 온다. 그 초는 앞 값으로 둔다.
        for (int i = Math.Max(result.Length - 3, 1); i < result.Length; i++)
        {
            if (result[i] >= 999 && result[i - 1] is >= 0 and < 950) result[i] = result[i - 1];
        }

        return result;
    }

    public void Flush()
    {
        lock (_gate)
        {
            _hp.Clear();
            _open.Clear();
            _closed.Clear();
        }
    }
}
