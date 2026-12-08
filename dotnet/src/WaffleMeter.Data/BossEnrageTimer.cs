namespace WaffleMeter.Data;

/// <summary>
/// 서버가 교전 시작 토글(0x8D21)에 실어 보낸 보스 광폭화 시각. 둘 다 <b>로컬 시각축</b> epoch ms 다(파서가 서버
/// 시계 오프셋으로 옮겨 둔다).
/// <para><see cref="ObservedAtMs"/> 는 그 값을 처음 받은 시각 — 광폭화까지의 <b>전체</b> 길이(마커의 분모)와
/// "이 값이 지금 전투의 것인가"를 가르는 데 쓴다. 같은 교전 안에서 같은 시각이 다시 와도 이 값은 바꾸지 않는다.</para>
/// <para>표시 전용이다. 집계·전투 기록·업로드 어디에도 싣지 않는다.</para>
/// </summary>
public readonly record struct BossEnrageTimer(long EnrageAtMs, long ObservedAtMs)
{
    /// <summary>받은 순간부터 광폭화까지의 전체 길이(ms).</summary>
    public long TotalMs => Math.Max(0, EnrageAtMs - ObservedAtMs);
}
