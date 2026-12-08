using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>
/// 보스칸 '처치까지' 숫자와 광폭화 예측. 어비스 필드보스(<see cref="CrowdFightPolicy.IsAbyssFieldBoss"/>)는 보스 HP
/// 기울기(<see cref="BossHpSlope"/>), 그 밖의 전투는 최근 파티 피해 속도(<see cref="BossKillForecaster"/>).
/// <para>표본은 <b>라이브 리포트</b>로만 쌓는다. 기록에서 연 저장 전투는 HP 한 점으로 얼어 있어 속도가 없으므로
/// 어비스 필드보스면 숨기고 그 밖에는 종전 공식(<see cref="PartyDpsEta"/>)을 쓰며, 라이브 표본도 건드리지 않는다
/// (재생을 닫고 돌아왔을 때 이어서 잰다). 광폭화 시각은 라이브 상태라 저장 전투에는 붙이지 않는다.</para>
/// <para>UI 스레드 전용, 상태 있음 — 표시 계층(OverlayViewModel)이 한 인스턴스를 든다.</para>
/// </summary>
public sealed class KillEtaEstimator
{
    private readonly BossHpSlope _slope = new();
    private readonly BossKillForecaster _forecaster = new();

    /// <summary>처치까지 남은 ms, 또는 숨길 때 null. <paramref name="liveFeed"/> 는 이 리포트가 라이브 경로에서
    /// 왔는지(기록 재생이면 false), <paramref name="nowMs"/> 는 관측 시각(벽시계 ms).</summary>
    public long? Estimate(DpsReport report, bool liveFeed, long nowMs) => Forecast(report, liveFeed, nowMs, null).KillMs;

    /// <summary>한 틱의 처치 예측. <paramref name="enrage"/> 는 그 타깃 엔티티의 광폭화 시각(라이브에서만 넘긴다).</summary>
    public BossForecast Forecast(DpsReport report, bool liveFeed, long nowMs, BossEnrageTimer? enrage)
    {
        if (report.Target is not { } target)
        {
            if (liveFeed)
            {
                _slope.Reset();
                _forecaster.Reset();
            }

            return BossForecast.Empty;
        }

        if (!liveFeed)
        {
            // 저장 전투: 얼어 있는 한 점. 어비스는 기울기가 없으니 숨기고, 그 밖은 종전 공식.
            return CrowdFightPolicy.IsAbyssFieldBoss(report)
                ? BossForecast.Empty
                : StaticForecast(report);
        }

        if (report.BattleFinished)
        {
            // 끝난 전투가 화면에 남아 있는 동안 — 예측할 미래가 없다. 다음 전투는 처음부터 잰다.
            _slope.Reset();
            _forecaster.Reset();
            return new BossForecast(BossForecastState.Finished);
        }

        if (!CrowdFightPolicy.IsAbyssFieldBoss(report))
        {
            _slope.Reset();
            double damage = 0, avgDps = 0;
            foreach (DpsInformation info in report.Information.Values)
            {
                damage += info.Amount;
                avgDps += info.Dps;
            }

            return _forecaster.Observe(
                target.Id, target.Mob.Code, report.BattleStart, target.RemainHp, target.MaxHp,
                damage, avgDps, nowMs, enrage);
        }

        // 군중전: 파티 피해는 실제 속도의 일부라 속도·부족분 비교를 내지 않는다(PartyDps = null).
        _forecaster.Reset();
        long? kill = _slope.Observe(target.Id, target.Mob.Code, target.RemainHp, target.MaxHp, nowMs);
        (long? enrageMs, long? enrageTotal) = BossKillForecaster.ResolveEnrage(enrage, report.BattleStart, nowMs);
        double? required = enrageMs is > 0 && target.RemainHp > 0 ? target.RemainHp / (enrageMs.Value / 1000.0) : null;
        return new BossForecast(
            kill is null ? BossForecastState.Collecting : BossForecastState.Live,
            kill, enrageMs, enrageTotal, null, required);
    }

    private static BossForecast StaticForecast(DpsReport report)
    {
        long? kill = PartyDpsEta(report);
        return kill is null ? BossForecast.Empty : new BossForecast(BossForecastState.Live, kill);
    }

    /// <summary>종전 공식: 남은 HP ÷ 지금 파티 DPS. 파티 DPS 나 남은 HP 가 0 이면 null. 이제는 기록 재생과 라이브
    /// 첫 틱(속도를 잴 간격이 아직 없을 때)에만 쓴다.
    /// ⚠️ 보스 최대 HP 가 틀리면(포화·미측정) 이 값도 같이 틀린다 — 그래서 남은 HP 를 모르는 상황에서는 아예
    /// 감춘다. 틀린 값을 자신 있게 보여주는 것보다 안 보여주는 게 낫다.</summary>
    public static long? PartyDpsEta(DpsReport report)
    {
        if (report.Target is not { } target)
        {
            return null;
        }

        double partyDps = report.Information.Values.Sum(i => i.Dps);
        return partyDps > 0 && target.RemainHp > 0
            ? (long)(target.RemainHp / partyDps * 1000.0)
            : null;
    }
}
