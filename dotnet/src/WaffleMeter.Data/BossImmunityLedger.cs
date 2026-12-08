namespace WaffleMeter.Data;

/// <summary>
/// 보스 엔티티별 <b>무적 구간</b> 장부. 상세창 「공격 가동률」(<see cref="AttackUptime"/>)이 분모에서 뺄 시간을 여기서 읽는다.
///
/// <para><b>왜 버프 저장소(<see cref="UseBuffRepository"/>)를 안 쓰나.</b> 그 저장소는 가동률 표·nDPS/rDPS·업로드
/// <c>OperatingRate</c>의 단일 원천이라, 무적 코드를 거기 넣으면 보스 디버프 표에 「무적」 행이 생기고 업로드 값까지
/// 따라 움직인다. 이 기능은 "업로드되는 것은 아무것도 안 바뀐다"가 전제라 따로 둔다.</para>
///
/// <para><b>구간을 믿는 기준.</b> 열림 = 적용(0x382A/0x382B), 닫힘 = 같은 slot 을 지목하는 제거(0x382C).
/// ① 선언 만료보다 <see cref="LateEndToleranceMs"/>(1초) 넘게 늦게 온 제거는 그 구간을 통째로 버린다 — 이미 끝난 무적의
/// slot 이 재사용됐거나 우리가 놓친 갱신이 끼었다는 뜻이라, 그 사이를 무적으로 세면 실제로 칠 수 있던 시간을 지운다.
/// ② 제거가 끝내 안 온 구간은 선언 만료에서 끝난 것으로 본다. 무기한(만료 모름)이면 제거 없이는 세지 않는다.
/// ③ 같은 slot·같은 코드의 갱신이 아직 살아 있는 구간 위로 오면 시작 시각을 이어 붙인다(만료만 늘어난다).</para>
///
/// <para>쓰기는 캡처 소비자 스레드, 읽기는 UI 스레드(상세창)라 락으로 감싼다 — <see cref="UseBuffRepository"/>와 같은 이유.</para>
/// </summary>
public sealed class BossImmunityLedger
{
    /// <summary>선언 만료 뒤 이만큼까지 늦게 온 제거는 정상 종료로 받는다.</summary>
    public const long LateEndToleranceMs = 1000L;

    /// <summary>하루를 넘는 구간은 시계 사고다.</summary>
    private const long MaxSpanMs = 86_400_000L;

    /// <summary>닫힌 구간 보존 상한. 넘치면 오래된 것부터 버린다(전투 하나에 수십 건이 고작이다).</summary>
    private const int MaxClosed = 16_384;

    /// <summary>열린 구간 상한. 제거를 못 받은 slot 이 쌓여 무한히 자라는 것만 막는다.</summary>
    private const int MaxOpen = 8_192;

    private readonly Dictionary<(int Entity, int Slot), (int Code, long Start, long Limit)> _open = new();
    private readonly Queue<(int Entity, long Start, long End)> _closed = new();
    private readonly Lock _gate = new();

    /// <summary>무적 적용·갱신. <paramref name="limitAt"/> 0 = 만료 모름.</summary>
    public void Apply(int entity, int slot, int code, long at, long limitAt)
    {
        if (entity <= 0 || slot <= 0)
        {
            return; // slot 을 모르면 제거와 짝을 지을 수 없다
        }

        long limit = limitAt > at && limitAt - at <= MaxSpanMs ? limitAt : 0L;
        lock (_gate)
        {
            long start = at;
            if (_open.TryGetValue((entity, slot), out var prev)
                && prev.Code == code && prev.Start <= at && (prev.Limit == 0 || prev.Limit >= at))
            {
                start = prev.Start; // 살아 있는 구간의 갱신 — 시작을 잇는다
            }
            else if (prev.Limit > 0 && prev.Limit < at)
            {
                // 같은 slot 의 앞 구간이 제거 없이 만료됐다. 만료에서 끝난 것으로 닫아 두고 새로 연다.
                CloseLocked(entity, prev.Start, prev.Limit);
            }

            if (_open.Count >= MaxOpen && !_open.ContainsKey((entity, slot)))
            {
                _open.Clear();
            }

            _open[(entity, slot)] = (code, start, limit);
        }
    }

    /// <summary>0x382C 제거. 무적 slot 이 아니면 아무것도 안 한다.</summary>
    public void End(int entity, int slot, long at)
    {
        lock (_gate)
        {
            if (!_open.Remove((entity, slot), out var row))
            {
                return;
            }

            if (at <= row.Start || at - row.Start > MaxSpanMs)
            {
                return;
            }

            if (row.Limit > 0 && at > row.Limit + LateEndToleranceMs)
            {
                return; // 너무 늦은 제거 — 클래스 주석 ①
            }

            CloseLocked(entity, row.Start, at);
        }
    }

    /// <summary>
    /// [battleStart, battleEnd] 전투에 속한 이 엔티티의 무적 구간을, 전투 시작 기준 ms 평탄 배열로 돌려준다.
    /// <para>전투에 속한다 = 끝이 (battleStart, battleEnd] 안. 전투가 끝난 뒤에 끝난 구간은 아직 진행 중이던 페이즈라
    /// 이 전투의 분모를 줄이지 않는다. 앞쪽은 0으로 자른다.</para>
    /// </summary>
    public int[] Snapshot(int entity, long battleStart, long battleEnd)
    {
        if (entity <= 0 || battleEnd <= battleStart)
        {
            return [];
        }

        var rows = new List<(long Start, long End)>();
        lock (_gate)
        {
            foreach ((int e, long s, long end) in _closed)
            {
                if (e == entity) rows.Add((s, end));
            }

            // 제거가 안 온 채 만료가 지난 구간은 만료에서 끝난 것으로 센다 — 클래스 주석 ②.
            foreach (KeyValuePair<(int Entity, int Slot), (int Code, long Start, long Limit)> kv in _open)
            {
                if (kv.Key.Entity == entity && kv.Value.Limit > 0)
                {
                    rows.Add((kv.Value.Start, kv.Value.Limit));
                }
            }
        }

        rows.Sort((a, b) => a.Start.CompareTo(b.Start));
        var flat = new List<int>();
        foreach ((long s, long e) in rows)
        {
            if (e <= battleStart || e > battleEnd)
            {
                continue;
            }

            AttackUptime.Append(flat, (int)Math.Max(0L, s - battleStart), (int)(e - battleStart));
        }

        return flat.ToArray();
    }

    public void Flush()
    {
        lock (_gate)
        {
            _open.Clear();
            _closed.Clear();
        }
    }

    private void CloseLocked(int entity, long start, long end)
    {
        _closed.Enqueue((entity, start, end));
        while (_closed.Count > MaxClosed || (_closed.Count > 0 && end - _closed.Peek().End > MaxSpanMs))
        {
            _closed.Dequeue();
        }
    }
}
