using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.Data.Tests;

/// <summary>「구간 분석」의 원료(<see cref="BattleTrace"/>)와 보스 HP·그로기 장부(<see cref="BossTraceLedger"/>).</summary>
public sealed class BattleTraceTests
{
    private const int Instance = 100, Other = 101, BossCode = 2301008, Dealer = 5001, Skill = 11_010_047;

    // ── 장부 ────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void A_groggy_window_runs_from_the_start_signal_to_the_first_other_state()
    {
        var ledger = new BossTraceLedger();
        ledger.Groggy(Instance, false, 500);      // 평소의 게이지
        ledger.Groggy(Instance, true, 11_000);
        ledger.Groggy(Instance, true, 11_200);    // 시작이 두 번 와도 처음 것이 시작이다
        ledger.Groggy(Other, false, 12_000);      // 다른 몹의 방송은 닫지 않는다
        ledger.Groggy(Instance, false, 16_150);
        ledger.Groggy(Instance, false, 17_000);

        Assert.Equal([new GroggyWindow(10_000, 15_150, true)], ledger.GroggyIn(Instance, 1_000, 60_000));
        Assert.Empty(ledger.GroggyIn(Other, 1_000, 60_000));
    }

    [Fact]
    public void A_window_without_an_end_signal_counts_only_as_far_as_it_was_watched()
    {
        var ledger = new BossTraceLedger();
        ledger.Groggy(Instance, true, 58_000);

        Assert.Equal([new GroggyWindow(57_000, 59_000, false)], ledger.GroggyIn(Instance, 1_000, 60_000));

        // 전투가 끝난 뒤에야 닫혔어도 이 전투가 본 것은 끝까지다.
        ledger.Groggy(Instance, false, 63_000);
        Assert.Equal([new GroggyWindow(57_000, 59_000, false)], ledger.GroggyIn(Instance, 1_000, 60_000));
    }

    [Fact]
    public void A_window_left_open_by_the_previous_pull_does_not_leak_into_the_next()
    {
        var ledger = new BossTraceLedger();
        ledger.Groggy(Instance, true, 58_000);

        Assert.Empty(ledger.GroggyIn(Instance, 90_000, 120_000));
    }

    [Fact]
    public void Boss_hp_keeps_the_last_sample_of_each_second_and_carries_it_over_gaps()
    {
        var ledger = new BossTraceLedger();
        ledger.Hp(Instance, 2_100, 900);
        ledger.Hp(Instance, 2_900, 800);
        ledger.Hp(Other, 3_000, 10);
        ledger.Hp(Instance, 5_000, 500);

        Assert.Equal([-1, 800, 800, 800, 500, 500], ledger.HpIn(Instance, 1_000, 7_000, 1_000));
        Assert.Empty(ledger.HpIn(Instance, 100_000, 110_000, 1_000));
        Assert.Empty(ledger.HpIn(Instance, 1_000, 7_000, 0));
    }

    [Fact]
    public void The_full_hp_broadcast_of_a_wipe_does_not_end_the_curve_at_full()
    {
        var ledger = new BossTraceLedger();
        ledger.Hp(Instance, 0, 1_000);
        ledger.Hp(Instance, 3_000, 400);
        ledger.Hp(Instance, 8_500, 1_000);

        Assert.Equal([1000, 1000, 1000, 400, 400, 400, 400, 400, 400], ledger.HpIn(Instance, 0, 9_000, 1_000));
    }

    // ── 라이브 / 저장 ───────────────────────────────────────────────────────────────────────────────────────
    private static (DataManager Dm, DpsCalculator Calc, long[] Clock) Boss()
    {
        long[] now = { 1_000_000 };
        var dm = new DataManager { Clock = () => now[0] };
        dm.LoadMobs(new Dictionary<int, Mob> { [BossCode] = new Mob(BossCode, "보스", Boss: true) });
        dm.SaveMobId(Instance, BossCode);
        dm.SaveNickname(Dealer, "딜러", isExecutor: true, server: 2003, jobByte: 32);
        dm.MobHp(Instance, 1_000_000);
        dm.StartBattle(Instance);
        return (dm, new DpsCalculator(dm), now);
    }

    private static void Hit(DataManager dm, long at, int damage, bool dot = false) => dm.SaveDamage(
        new ParsedDamagePacket { ActorId = Dealer, TargetId = Instance, SkillCode = Skill, Damage = damage, Timestamp = at, Dot = dot },
        dm.CurrentEpoch());

    [Fact]
    public void Hits_keep_their_time_and_add_up_to_the_skill_table()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss();
        long t = clock[0];
        Hit(dm, t, 100);
        Hit(dm, t + 1_234, 200);
        Hit(dm, t + 1_234, 300);
        Hit(dm, t + 4_000, 50, dot: true);
        DpsReport live = calc.GetDps();

        Assert.Null(live.Trace);
        BattleTrace trace = calc.GetTrace(live);
        long shift = t - live.BattleStart;
        SkillHits direct = trace.Hits[Dealer].Single(s => !s.Dot);
        Assert.Equal([(0 + (int)shift, 100), (1_234 + (int)shift, 200), (1_234 + (int)shift, 300)], direct.Hits());
        Assert.Equal(50, Assert.Single(trace.Hits[Dealer].Single(s => s.Dot).Hits()).Damage);
        Assert.Equal(650, trace.Hits[Dealer].SelectMany(s => s.Hits()).Sum(h => (long)h.Damage));
    }

    [Fact]
    public void A_saved_battle_keeps_its_own_trace_after_the_next_one_starts()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss();
        DpsLog? saved = null;
        calc.OnBattleLogged = l => saved = l;
        long t = clock[0];
        Hit(dm, t + 1_000, 100);
        dm.MobHp(Instance, 900_000);
        dm.SaveGroggyState(Instance, true, t + 3_000);
        dm.SaveGroggyState(Instance, false, t + 8_150);
        Hit(dm, t + 9_000, 200);
        calc.GetDps();
        clock[0] = t + 10_000;
        dm.EndBattle(Instance);
        calc.GetDps();

        BattleTrace frozen = saved!.Report.Trace!;
        Assert.Equal(5_150, Assert.Single(frozen.Groggy) is var g ? g.EndMs - g.StartMs : 0);
        Assert.Equal(300, frozen.Hits[Dealer].SelectMany(s => s.Hits()).Sum(h => h.Damage));
        Assert.NotEmpty(frozen.BossHp);
        Assert.Same(frozen, calc.GetTrace(saved.Report));
    }
}
