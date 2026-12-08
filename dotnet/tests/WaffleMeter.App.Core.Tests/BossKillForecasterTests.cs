using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// 보스칸 처치 예측(<see cref="BossKillForecaster"/>) — 최근 파티 피해 속도, 상태(이른 추정·멈춤·HP 대기),
/// 서버 광폭화 시각에서 나오는 여유·필요 DPS·진행 마커.
/// </summary>
public sealed class BossKillForecasterTests
{
    private const int Boss = 16497;
    private const int Code = 2300154;
    private const long Start = 1_789_900_000_000L;
    private const long MaxHp = 10_000_000;

    /// <summary>시작부터 <paramref name="seconds"/> 초 동안 0.5초 틱으로 <paramref name="dps"/> 를 넣는다(HP 도 같이 준다).</summary>
    private static BossForecast Run(BossKillForecaster f, double dps, double seconds, ref double damage, ref long now,
        long? hpOverride = null, BossEnrageTimer? enrage = null, long battleStart = Start)
    {
        BossForecast last = default;
        int ticks = (int)(seconds * 2);
        for (int k = 0; k < ticks; k++)
        {
            now += 500;
            damage += dps * 0.5;
            long hp = hpOverride ?? (long)(MaxHp - damage);
            last = f.Observe(Boss, Code, battleStart, hp, MaxHp, damage, 0, now, enrage);
        }

        return last;
    }

    [Fact]
    public void Steady_damage_gives_remaining_hp_over_the_recent_rate()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        BossForecast r = Run(f, 10_000, 20, ref damage, ref now);

        Assert.Equal(BossForecastState.Live, r.State);
        Assert.Equal(10_000, r.PartyDps!.Value, 1);
        Assert.Equal((long)((MaxHp - damage) / 10_000.0 * 1000), r.KillMs);
    }

    [Fact]
    public void The_first_seconds_are_flagged_as_an_early_estimate()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        Assert.Equal(BossForecastState.InitialEstimate, Run(f, 10_000, 3, ref damage, ref now).State);
        Assert.Equal(BossForecastState.Live, Run(f, 10_000, 3, ref damage, ref now).State);
    }

    [Fact]
    public void The_very_first_tick_borrows_the_report_average()
    {
        // 간격이 0 이라 속도를 못 잰다 — 리포트의 전투 평균 DPS(종전 공식)를 빌린다.
        var f = new BossKillForecaster();
        BossForecast r = f.Observe(Boss, Code, Start, 900_000, MaxHp, 100_000, 2_994, Start, null);

        Assert.Equal(BossForecastState.InitialEstimate, r.State);
        Assert.Equal((long)(900_000 / 2994.0 * 1000.0), r.KillMs);
    }

    [Fact]
    public void A_meter_opened_mid_battle_starts_from_the_battle_average()
    {
        // 3분 전에 시작된 전투에서 처음 본 누적 1.8M → 10k/s. 공백 상한(5초)으로 나누면 360k/s 가 나온다.
        var f = new BossKillForecaster();
        long now = Start + 180_000;
        BossForecast r = f.Observe(Boss, Code, Start, 5_000_000, MaxHp, 1_800_000, 0, now, null);

        Assert.Equal(10_000, r.PartyDps!.Value, 1);
        Assert.Equal(BossForecastState.Live, r.State);
    }

    [Fact]
    public void The_rate_follows_a_pace_change_within_the_window()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        Run(f, 10_000, 60, ref damage, ref now);
        BossForecast r = Run(f, 20_000, 31, ref damage, ref now);

        // 종전 공식(전투 평균)이면 91초 평균 ≈ 13.4k/s 에 묶여 있다.
        Assert.InRange(r.PartyDps!.Value, 19_500, 20_500);
    }

    [Fact]
    public void No_damage_for_a_while_pauses_the_forecast_but_keeps_the_last_pace()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        BossForecast before = Run(f, 10_000, 20, ref damage, ref now);

        BossForecast paused = default;
        for (int k = 0; k < 12; k++) // 6초 무적
        {
            now += 500;
            paused = f.Observe(Boss, Code, Start, (long)(MaxHp - damage), MaxHp, damage, 0, now, null);
        }

        Assert.Equal(BossForecastState.Paused, paused.State);
        Assert.Equal(before.KillMs, paused.KillMs);
        Assert.Equal(before.PartyDps, paused.PartyDps);
    }

    [Fact]
    public void A_long_immunity_phase_does_not_halve_the_rate_after_it()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        Run(f, 10_000, 30, ref damage, ref now);
        now += 20_000; // 20초 무적 — 틱은 오지만 누적이 그대로라 표본이 안 쌓인다
        BossForecast r = Run(f, 10_000, 2, ref damage, ref now);

        // 공백을 그대로 시간으로 치면 30초 창 중 20초가 0 이라 ~4k/s 가 나온다. 공백은 5초까지만 친다.
        Assert.True(r.PartyDps > 8_000, $"rate {r.PartyDps}");
        Assert.NotEqual(BossForecastState.Paused, r.State);
    }

    [Fact]
    public void Damage_without_hp_updates_waits_for_hp()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        Run(f, 10_000, 5, ref damage, ref now);
        BossForecast r = Run(f, 10_000, 11, ref damage, ref now, hpOverride: 7_777_777);

        Assert.Equal(BossForecastState.WaitingForHp, r.State);
    }

    [Fact]
    public void Server_enrage_time_gives_countdown_margin_required_dps_and_pace()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        var enrage = new BossEnrageTimer(Start + 300_000, Start);
        BossForecast r = Run(f, 10_000, 60, ref damage, ref now, enrage: enrage);

        long hp = (long)(MaxHp - damage); // 9.4M
        Assert.Equal(240_000, r.EnrageMs);
        Assert.Equal(300_000, r.EnrageTotalMs);
        Assert.Equal(0.8, r.PaceRatio!.Value, 6);
        Assert.Equal(hp / 240.0, r.RequiredDps!.Value, 3);
        Assert.Equal(240_000 - r.KillMs, r.MarginMs);
        Assert.True(r.MarginMs < 0); // 940초 걸릴 보스를 240초에 — 모자란다
        Assert.Equal(hp / 240.0 - 10_000, r.ShortfallDps!.Value, 1);
        Assert.True(r.KillTrusted);
    }

    [Fact]
    public void Margin_is_positive_when_the_party_is_ahead()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        var enrage = new BossEnrageTimer(Start + 600_000, Start);
        BossForecast r = Run(f, 100_000, 20, ref damage, ref now, enrage: enrage); // 8M 남음, 80초

        Assert.Equal(80_000, r.KillMs);
        Assert.Equal(580_000 - 80_000, r.MarginMs);
        Assert.Equal(0, r.ShortfallDps);
    }

    [Fact]
    public void Past_the_enrage_time_the_countdown_sits_at_zero_and_margin_is_gone()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        BossForecast r = Run(f, 1_000, 40, ref damage, ref now, enrage: new BossEnrageTimer(Start + 30_000, Start));

        Assert.True(r.Enraged);
        Assert.Equal(0, r.EnrageMs);
        Assert.Null(r.MarginMs);
        Assert.Null(r.RequiredDps);
    }

    [Fact]
    public void An_enrage_time_received_long_before_the_first_hit_still_counts()
    {
        // 교전은 걸렸는데 보스에 첫 타격이 들어가기까지 오래 걸리는 전투(쫄부터 치는 도입부, 앞 보스에 타깃이 잠겨
        // 있던 두 번째 보스): 토글은 전투 시작 스탬프(첫 피해)보다 한참 앞선다. 3.5.0 은 60초가 넘으면 그 전투
        // 내내 타이머를 숨겼다.
        var early = new BossEnrageTimer(Start + 300_000, Start - 180_000);
        (long? RemainMs, long? TotalMs) expected = (299_000L, 480_000L);
        Assert.Equal(expected, BossKillForecaster.ResolveEnrage(early, Start, Start + 1_000));
    }

    [Fact]
    public void An_enrage_time_from_an_earlier_pull_is_ignored()
    {
        (long? RemainMs, long? TotalMs) none = (null, null);

        // 전투 시작 전에 이미 지난 광폭화 = 종료 토글을 놓친 지난 교전의 값.
        var before = new BossEnrageTimer(Start - 1, Start - 50_000);
        Assert.Equal(none, BossKillForecaster.ResolveEnrage(before, Start, Start + 1_000));
        var exactly = new BossEnrageTimer(Start, Start - 300_000);
        Assert.Equal(none, BossKillForecaster.ResolveEnrage(exactly, Start, Start + 1_000));

        // 시작 토글과 거의 같은 순간에 받은 값은 받아 준다.
        var fresh = new BossEnrageTimer(Start + 300_000, Start - 200);
        (long? RemainMs, long? TotalMs) expected = (299_000L, 300_200L);
        Assert.Equal(expected, BossKillForecaster.ResolveEnrage(fresh, Start, Start + 1_000));
    }

    [Fact]
    public void No_server_enrage_means_no_enrage_numbers()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        BossForecast r = Run(f, 10_000, 10, ref damage, ref now);

        Assert.False(r.HasEnrage);
        Assert.Null(r.MarginMs);
        Assert.Null(r.RequiredDps);
        Assert.Null(r.PaceRatio);
    }

    [Fact]
    public void A_new_battle_or_target_starts_over()
    {
        var f = new BossKillForecaster();
        double damage = 0;
        long now = Start;
        Run(f, 10_000, 20, ref damage, ref now);

        // 재풀: 시작 시각이 바뀌고 누적이 0 부터 — 첫 틱은 새 전투의 평균으로.
        long restart = now + 10_000;
        BossForecast r = f.Observe(Boss, Code, restart, MaxHp - 50_000, MaxHp, 50_000, 0, restart + 1_000, null);
        Assert.Equal(50_000, r.PartyDps!.Value, 1);
        Assert.Equal(BossForecastState.InitialEstimate, r.State);

        // 타깃이 없으면 비운다.
        Assert.Equal(BossForecast.Empty, f.Observe(0, 0, 0, 0, 0, 0, 0, restart + 2_000, null));
    }

    [Fact]
    public void Unknown_hp_gives_no_kill_estimate_but_keeps_the_countdown()
    {
        var f = new BossKillForecaster();
        BossForecast r = f.Observe(Boss, Code, Start, 0, 0, 100_000, 10_000, Start + 10_000,
            new BossEnrageTimer(Start + 300_000, Start));

        Assert.Equal(BossForecastState.None, r.State);
        Assert.Null(r.KillMs);
        Assert.Equal(290_000, r.EnrageMs);
    }

    // ---- KillEtaEstimator 조립 ----

    private static DpsReport Report(long remainHp, long battleStart, double amount, bool finished = false)
    {
        var report = new DpsReport
        {
            BattleStart = battleStart,
            BattleFinished = finished,
            Target = new MobInfo(Boss, new Mob(Code, "보스", Boss: true), remainHp, MaxHp),
        };
        report.Contributors.Add(new User(1, "p1", 2003));
        report.Information[1] = new DpsInformation(amount, 1_000, 1, 1);
        return report;
    }

    [Fact]
    public void A_finished_battle_shows_no_forecast()
    {
        var est = new KillEtaEstimator();
        BossForecast r = est.Forecast(Report(500_000, Start, 1_000_000, finished: true), true, Start + 60_000,
            new BossEnrageTimer(Start + 300_000, Start));

        Assert.Equal(BossForecastState.Finished, r.State);
        Assert.Null(r.KillMs);
        Assert.False(r.HasEnrage);
    }

    [Fact]
    public void A_saved_battle_uses_the_old_formula_and_never_an_enrage_time()
    {
        var est = new KillEtaEstimator();
        DpsReport saved = Report(900_000, Start, 1_000_000);
        BossForecast r = est.Forecast(saved, liveFeed: false, Start + 60_000, new BossEnrageTimer(Start + 300_000, Start));

        Assert.Equal(KillEtaEstimator.PartyDpsEta(saved), r.KillMs);
        Assert.False(r.HasEnrage);
    }

    [Fact]
    public void A_live_battle_carries_the_enrage_time_through()
    {
        var est = new KillEtaEstimator();
        BossForecast r = est.Forecast(Report(9_000_000, Start, 1_000_000), true, Start + 100_000,
            new BossEnrageTimer(Start + 300_000, Start));

        Assert.Equal(200_000, r.EnrageMs);
        Assert.Equal(10_000, r.PartyDps!.Value, 1);
        Assert.Equal(900_000, r.KillMs);
        Assert.Equal(-700_000, r.MarginMs);
    }
}
