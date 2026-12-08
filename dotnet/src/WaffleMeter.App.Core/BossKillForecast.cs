using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>보스칸 처치 예측의 상태. 숫자를 얼마나 믿어도 되는지를 말한다.</summary>
public enum BossForecastState
{
    /// <summary>타깃이 없거나 예측할 근거(남은 HP)가 없다.</summary>
    None,

    /// <summary>타깃은 있는데 아직 피해 속도를 모른다.</summary>
    Collecting,

    /// <summary>숫자는 있지만 너무 이르다(활동 시간 <see cref="BossKillForecaster.InitialMs"/> 미만) — 첫 몇 초는
    /// 버프·폭딜 구간이라 몇 배씩 틀린다.</summary>
    InitialEstimate,

    /// <summary>믿을 만한 숫자.</summary>
    Live,

    /// <summary>피해가 <see cref="BossKillForecaster.PauseMs"/> 넘게 안 들어온다 — 무적·이동 페이즈. 처치까지 숫자는
    /// 멈추기 직전 속도로 계속 계산하지만, 시간이 흐르는 동안 그 숫자는 사실이 아니다.</summary>
    Paused,

    /// <summary>피해는 계속 들어오는데 보스 HP 가 <see cref="BossKillForecaster.HpStaleMs"/> 넘게 그대로다 — HP 갱신을
    /// 못 받는 중(시야 밖·패킷 유실). 남은 HP 가 낡았다.</summary>
    WaitingForHp,

    /// <summary>끝난 전투. 예측할 미래가 없다.</summary>
    Finished,
}

/// <summary>
/// 한 틱의 처치 예측. 시간은 모두 ms, 속도는 초당 피해량.
/// <para>표시 전용이다 — 집계·전투 기록·업로드 어디에도 들어가지 않는다.</para>
/// </summary>
/// <param name="KillMs">처치까지 남은 시간. 모르면 null.</param>
/// <param name="EnrageMs">광폭화까지 남은 시간(0 = 이미 광폭화). 서버가 말해 주지 않았으면 null — 몹별 추정 표는
/// 두지 않는다.</param>
/// <param name="EnrageTotalMs">서버가 시각을 알려 준 순간부터 광폭화까지의 전체 길이. 진행 마커의 분모.</param>
/// <param name="PartyDps">최근 파티 피해 속도(평활). 어비스 군중전처럼 파티 피해가 실제 속도의 일부일 때는 null.</param>
/// <param name="RequiredDps">광폭화 전에 잡으려면 필요한 속도 = 남은 HP ÷ 광폭화까지 남은 시간.</param>
public readonly record struct BossForecast(
    BossForecastState State,
    long? KillMs = null,
    long? EnrageMs = null,
    long? EnrageTotalMs = null,
    double? PartyDps = null,
    double? RequiredDps = null)
{
    public static readonly BossForecast Empty = new(BossForecastState.None);

    /// <summary>광폭화까지 남은 시간 − 처치까지 남은 시간. 양수 = 여유, 음수 = 그만큼 모자람.</summary>
    public long? MarginMs => KillMs is { } kill && EnrageMs is { } enrage && enrage > 0 ? enrage - kill : null;

    /// <summary>필요 속도에서 지금 속도를 뺀 부족분(0 이상). 둘 중 하나라도 모르면 null.</summary>
    public double? ShortfallDps => RequiredDps is { } req && PartyDps is { } dps ? Math.Max(0, req - dps) : null;

    public bool HasEnrage => EnrageMs is not null;

    public bool Enraged => EnrageMs is 0;

    /// <summary>처치 숫자를 지금 그대로 믿어도 되는가 — 여유(±) 표시는 이때만 낸다.</summary>
    public bool KillTrusted => KillMs is not null && State is BossForecastState.Live or BossForecastState.InitialEstimate;

    /// <summary>광폭화 진행 마커 위치(1 = 막 시작, 0 = 광폭화). HP 막대 위에 그리면 "광폭화에 딱 맞춰 잡으려면
    /// 지금 HP 가 여기 있어야 한다"는 선이 된다 — 채움이 마커보다 왼쪽이면 앞서 있다.</summary>
    public double? PaceRatio => EnrageMs is { } e && EnrageTotalMs is { } total && total > 0
        ? Math.Clamp((double)e / total, 0.0, 1.0)
        : null;
}

/// <summary>
/// 보스칸 처치 예측기 — 최근 파티 피해 속도로 남은 HP 를 나눈다. 종전 공식(남은 HP ÷ 전투 전체 평균 파티 DPS)은
/// 전투가 길어질수록 지난 구간에 묶여 움직이지 않았고, 무적 페이즈에도 평균이 깎여 숫자가 늘어지기만 했다.
/// <para><b>속도</b>: 틱마다 파티 누적 피해(리포트 Amount 합)를 표본으로 쌓고, 최근 <see cref="WindowMs"/> 의
/// <b>활동 시간</b>으로 나눈다. 피해가 안 들어온 구간은 표본 간격 하나당 <see cref="PauseMs"/> 까지만 시간으로
/// 친다 — 무적 페이즈 20초가 창 안에 들어와도 재개 직후 속도가 반토막 나지 않는다.</para>
/// <para><b>첫 표본</b>은 전투 시작 시각을 닻(누적 0)으로 삼는다. 그래서 전투 중간에 미터를 켜도 첫 숫자가 전투
/// 평균과 같고, 창이 차면서 최근 속도로 옮겨 간다. 간격이 0 이라 속도를 못 구하는 첫 틱만 리포트의 전투 평균
/// DPS(종전 공식)를 빌린다.</para>
/// <para><b>광폭화</b>는 서버가 준 시각만 쓴다(<see cref="BossEnrageTimer"/>). 그 시각이 지금 전투가 시작하기도
/// 전에 지나 있으면 지난 교전 것이라 버린다(<see cref="ResolveEnrage"/>).</para>
/// <para>UI 스레드 전용, 상태 있음. 순수 시계 주입 — 테스트가 시간을 몬다.</para>
/// </summary>
public sealed class BossKillForecaster
{
    /// <summary>속도를 재는 활동 시간 창.</summary>
    public const long WindowMs = 30_000;

    /// <summary>피해가 이만큼 안 들어오면 멈춤. 로테이션 사이의 정상 공백(이동·회피)보다 길다.</summary>
    public const long PauseMs = 5_000;

    /// <summary>활동 시간이 이보다 짧으면 이른 추정.</summary>
    public const long InitialMs = 5_000;

    /// <summary>피해가 들어오는데 HP 가 이만큼 그대로면 HP 대기.</summary>
    public const long HpStaleMs = 10_000;

    /// <summary>이보다 긴 처치 시간은 숫자로서 의미가 없다(딜이 거의 안 들어가는 중).</summary>
    public const long MaxKillMs = 3_600_000;

    private readonly List<(long T, double Damage, long Active)> _samples = new();
    private (int Id, int Code, long Start) _key;
    private double _lastDamage = -1;
    private long _lastDamageAt;
    private long _lastHp = -1;
    private long _lastHpChangeAt;

    public void Reset()
    {
        _samples.Clear();
        _key = default;
        _lastDamage = -1;
        _lastDamageAt = 0;
        _lastHp = -1;
        _lastHpChangeAt = 0;
    }

    /// <summary>한 틱의 관측.</summary>
    /// <param name="partyDamage">이 전투의 파티 누적 피해(리포트 Amount 합).</param>
    /// <param name="averageDps">리포트의 전투 평균 파티 DPS — 첫 틱에서만 빌린다.</param>
    /// <param name="enrage">그 엔티티의 광폭화 시각(없으면 null).</param>
    public BossForecast Observe(
        int targetId, int mobCode, long battleStartMs, long remainHp, long maxHp,
        double partyDamage, double averageDps, long nowMs, BossEnrageTimer? enrage)
    {
        if (targetId <= 0)
        {
            Reset();
            return BossForecast.Empty;
        }

        if (_key != (targetId, mobCode, battleStartMs) || partyDamage < _lastDamage)
        {
            // 다른 보스·새 전투(재풀은 시작 시각이 바뀐다)·누적이 줄었다(리포트가 새 전투로 넘어감) — 처음부터.
            Reset();
            _key = (targetId, mobCode, battleStartMs);
        }

        TrackHp(remainHp, nowMs);
        TrackDamage(partyDamage, battleStartMs, nowMs);

        (long? enrageMs, long? enrageTotal) = ResolveEnrage(enrage, battleStartMs, nowMs);
        bool hpKnown = remainHp > 0 && maxHp > 0;
        if (!hpKnown)
        {
            return new BossForecast(BossForecastState.None, EnrageMs: enrageMs, EnrageTotalMs: enrageTotal);
        }

        double? dps = Rate(averageDps);
        long activeMs = _samples.Count > 0 ? _samples[^1].Active : 0;
        long? killMs = dps is > 0 ? (long)(remainHp / dps.Value * 1000.0) : null;
        if (killMs > MaxKillMs)
        {
            killMs = null;
        }

        double? required = enrageMs is > 0 ? remainHp / (enrageMs.Value / 1000.0) : null;

        BossForecastState state;
        if (dps is not > 0)
        {
            state = BossForecastState.Collecting;
        }
        else if (nowMs - _lastDamageAt > PauseMs)
        {
            state = BossForecastState.Paused;
        }
        else if (_lastDamageAt - _lastHpChangeAt > HpStaleMs)
        {
            state = BossForecastState.WaitingForHp;
        }
        else if (activeMs < InitialMs)
        {
            state = BossForecastState.InitialEstimate;
        }
        else
        {
            state = BossForecastState.Live;
        }

        return new BossForecast(state, killMs, enrageMs, enrageTotal, dps is > 0 ? dps : null, required);
    }

    /// <summary>
    /// 광폭화까지 남은 시간과 전체 길이. 지금 전투의 값이 아니면 둘 다 null.
    /// <para>"지금 전투의 값"의 기준은 하나다 — <b>광폭화 시각이 이 전투의 시작보다 뒤인가</b>. 저장된 시각은 서버가
    /// 교전 시작 토글에 실어 준 것이고 종료 토글에서 지워지므로(<c>DataManager.ClearBossEnrage</c>), 남아 있다는 것
    /// 자체가 "끝났다는 말을 못 들은 교전"이라는 뜻이다. 그래서 남은 위험은 종료 토글을 놓친 지난 교전의 값뿐이고,
    /// 그건 시각이 이미 지나 있는 것으로 걸러진다.</para>
    /// <para>⚠️ "받은 시각이 전투 시작보다 N초 넘게 이르면 버린다"는 조건을 다시 넣지 마라(3.5.0 에 60초로 있었다).
    /// 전투 시작 스탬프는 첫 피해 기준이라, 교전이 걸린 뒤 보스에 첫 타격이 들어가기까지 오래 걸리는 전투(쫄부터
    /// 치는 도입부, 앞 보스에 타깃이 잠겨 있던 두 번째 보스)에서는 토글이 한참 앞선다 — 그 조건이 그 전투 내내
    /// 타이머를 숨겼다. 틀린 값을 보여 준 것은 아니지만, 있어야 할 타이머가 없었다.</para>
    /// </summary>
    public static (long? RemainMs, long? TotalMs) ResolveEnrage(BossEnrageTimer? enrage, long battleStartMs, long nowMs)
    {
        if (enrage is not { } t || t.TotalMs <= 0)
        {
            return (null, null);
        }

        if (battleStartMs > 0 && t.EnrageAtMs <= battleStartMs)
        {
            return (null, null); // 이 전투가 시작하기 전에 이미 지난 시각 = 지난 교전의 값
        }

        return (Math.Max(0, t.EnrageAtMs - nowMs), t.TotalMs);
    }

    private void TrackHp(long remainHp, long nowMs)
    {
        if (remainHp != _lastHp)
        {
            _lastHp = remainHp;
            _lastHpChangeAt = nowMs;
        }
    }

    private void TrackDamage(double partyDamage, long battleStartMs, long nowMs)
    {
        if (partyDamage <= _lastDamage)
        {
            return;
        }

        if (partyDamage > 0)
        {
            long active;
            if (_samples.Count == 0)
            {
                // 닻 = 전투 시작(누적 0). 이 첫 구간은 공백 상한을 걸지 않는다 — 전투 중간에 켠 미터라면 그 사이가
                // 통째로 활동이었고, 상한을 걸면 몇 분치 피해를 5초로 나누게 된다.
                active = battleStartMs > 0 && nowMs > battleStartMs ? nowMs - battleStartMs : 0;
            }
            else
            {
                (long prevT, _, long prevActive) = _samples[^1];
                active = prevActive + Math.Min(Math.Max(0, nowMs - prevT), PauseMs);
            }

            _samples.Add((nowMs, partyDamage, active));
            _lastDamageAt = nowMs;

            // 창 밖 표본은 버리되 창 경계 바로 앞 하나는 닻으로 남긴다.
            while (_samples.Count > 2 && _samples[1].Active <= active - WindowMs)
            {
                _samples.RemoveAt(0);
            }
        }

        _lastDamage = partyDamage;
    }

    private double? Rate(double averageDps)
    {
        if (_samples.Count == 0)
        {
            return null;
        }

        (long _, double lastDamage, long lastActive) = _samples[^1];
        double fromDamage = 0;
        long fromActive = 0;
        // 맨 앞 표본이 창 경계 안쪽이면 창이 아직 안 찼다 — 전투 시작 닻(0, 0)부터 잰다. 경계 위나 바깥이면 그게 닻이다
        // (TrackDamage 의 정리 루프가 경계 바로 앞 하나를 남겨 둔다).
        if (_samples.Count >= 2 && _samples[0].Active <= lastActive - WindowMs)
        {
            (_, fromDamage, fromActive) = _samples[0];
        }

        long span = lastActive - fromActive;
        if (span <= 0)
        {
            return averageDps > 0 ? averageDps : null;
        }

        double rate = (lastDamage - fromDamage) / (span / 1000.0);
        return rate > 0 ? rate : null;
    }
}
