using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.Data.Tests;

/// <summary>
/// 보스 「공격 가동률」 계산(<see cref="AttackUptime"/>)·무적 장부(<see cref="BossImmunityLedger"/>)·라이브/저장 경로.
/// <para>지키는 계약: ① 직접 타격 하나 = 3초, 겹치면 합집합 ② 무적 안의 타격은 버리고, 무적 직전 타격의 창은 무적
/// 시작에서 자른다 ③ 분모 = 전투 − 무적 ④ 활동 + 공백 + 무적 = 전투 시간 ⑤ 저장 전투는 얼린 값만, 옛 기록은 "—".</para>
/// </summary>
public sealed class AttackUptimeTests
{
    // ── 순수 계산 ──────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Each_hit_covers_three_seconds_and_overlapping_windows_union()
    {
        AttackUptime u = AttackUptime.Build(20_000, [0, 1_000, 2_500, 10_000], []);

        Assert.Equal([0, 5_500, 10_000, 13_000], u.Active);
        Assert.Equal(8_500, u.ActiveMs);
        Assert.Equal(20_000, u.AvailableMs);
        Assert.Equal(8_500 / 20_000.0, u.Rate!.Value, 6);
    }

    [Fact]
    public void Windows_touching_end_to_start_merge_into_one_interval()
    {
        AttackUptime u = AttackUptime.Build(10_000, [0, 3_000], []);

        Assert.Equal([0, 6_000], u.Active);
    }

    [Fact]
    public void Hit_order_does_not_matter()
    {
        AttackUptime sorted = AttackUptime.Build(30_000, [1_000, 5_000, 9_000], []);
        AttackUptime shuffled = AttackUptime.Build(30_000, [9_000, 1_000, 5_000], []);

        Assert.Equal(sorted.Active, shuffled.Active);
    }

    [Fact]
    public void Window_is_clipped_at_the_battle_end_and_hits_outside_the_battle_are_ignored()
    {
        // -50: 시작 토글 전의 오프너(전투 창 밖). 10_000: 끝 시각 정각 — 덮을 시간이 없다.
        AttackUptime u = AttackUptime.Build(10_000, [-50, 8_500, 10_000, 12_000], []);

        Assert.Equal([8_500, 10_000], u.Active);
    }

    [Fact]
    public void Immune_time_is_removed_from_the_denominator()
    {
        AttackUptime u = AttackUptime.Build(60_000, [0, 3_000, 6_000], [20_000, 30_000]);

        Assert.Equal(10_000, u.ImmuneMs);
        Assert.Equal(50_000, u.AvailableMs);
        Assert.Equal(9_000 / 50_000.0, u.Rate!.Value, 6);
    }

    [Fact]
    public void A_hit_inside_an_immune_interval_does_not_count()
    {
        AttackUptime u = AttackUptime.Build(30_000, [12_000], [10_000, 15_000]);

        Assert.Empty(u.Active);
        Assert.Equal(0.0, u.Rate!.Value);
    }

    [Fact]
    public void A_hit_just_before_immunity_is_cut_at_the_immunity_start()
    {
        AttackUptime u = AttackUptime.Build(30_000, [9_000], [10_000, 15_000]);

        Assert.Equal([9_000, 10_000], u.Active);
    }

    [Fact]
    public void A_hit_exactly_at_the_immunity_end_counts_again()
    {
        AttackUptime u = AttackUptime.Build(30_000, [15_000], [10_000, 15_000]);

        Assert.Equal([15_000, 18_000], u.Active);
    }

    [Fact]
    public void Unsorted_overlapping_immune_input_is_normalized_and_clipped_to_the_battle()
    {
        AttackUptime u = AttackUptime.Build(30_000, [], [25_000, 40_000, 10_000, 14_000, 12_000, 16_000]);

        Assert.Equal([10_000, 16_000, 25_000, 30_000], u.Immune);
    }

    [Fact]
    public void Active_gap_and_immune_segments_tile_the_whole_battle()
    {
        AttackUptime u = AttackUptime.Build(30_000, [0, 9_000, 20_000], [10_000, 15_000]);

        IReadOnlyList<UptimeSegment> segs = u.Segments();

        Assert.Equal(0, segs[0].StartMs);
        Assert.Equal(30_000, segs[^1].EndMs);
        for (int i = 1; i < segs.Count; i++)
        {
            Assert.Equal(segs[i - 1].EndMs, segs[i].StartMs); // 빈틈도 겹침도 없다
        }

        Assert.Equal(u.ActiveMs, segs.Where(s => s.Kind == UptimeSegmentKind.Active).Sum(s => s.LengthMs));
        Assert.Equal(u.ImmuneMs, segs.Where(s => s.Kind == UptimeSegmentKind.Immune).Sum(s => s.LengthMs));
        // 활동 [0,3000) [9000,10000) [20000,23000) / 무적 [10000,15000) / 공백 [3000,9000) [15000,20000) [23000,30000)
        Assert.Equal(7_000, u.LongestGapMs);
    }

    [Fact]
    public void Rate_is_undefined_when_the_boss_was_immune_the_whole_time()
    {
        AttackUptime u = AttackUptime.Build(10_000, [5_000], [0, 10_000]);

        Assert.Equal(0, u.AvailableMs);
        Assert.Null(u.Rate);
    }

    [Fact]
    public void Immune_intervals_that_took_damage_are_dropped_as_contradicted()
    {
        int[] immune = [10_000, 15_000, 20_000, 25_000];

        int[] kept = AttackUptime.ExcludeContradicted(immune, [12_000, 30_000]);

        Assert.Equal([20_000, 25_000], kept);
    }

    [Fact]
    public void Damage_exactly_at_the_immunity_end_is_not_a_contradiction()
    {
        int[] kept = AttackUptime.ExcludeContradicted([10_000, 15_000], [15_000, 9_999]);

        Assert.Equal([10_000, 15_000], kept);
    }

    // ── 무적 장부 ──────────────────────────────────────────────────────────────────────────────────────────
    private const int BossUid = 100;
    private const long T0 = 1_000_000;

    [Fact]
    public void Confirmed_immunity_inside_the_battle_is_reported_relative_to_the_start()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 599, T0 + 10_000, T0 + 20_000);
        ledger.End(BossUid, 3, T0 + 18_000);

        Assert.Equal([10_000, 18_000], ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void An_end_arriving_more_than_a_second_after_the_declared_expiry_drops_the_interval()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 599, T0 + 10_000, T0 + 20_000);
        ledger.End(BossUid, 3, T0 + 21_001);

        Assert.Empty(ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void An_end_within_the_one_second_tolerance_is_accepted()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 599, T0 + 10_000, T0 + 20_000);
        ledger.End(BossUid, 3, T0 + 21_000);

        Assert.Equal([10_000, 21_000], ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void Immunity_without_a_confirmed_end_is_bounded_by_its_declared_duration()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 483, T0 + 10_000, T0 + 16_000);

        Assert.Equal([10_000, 16_000], ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void Indefinite_immunity_counts_only_once_its_end_is_confirmed()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 483, T0 + 10_000, limitAt: 0);
        Assert.Empty(ledger.Snapshot(BossUid, T0, T0 + 60_000));

        ledger.End(BossUid, 3, T0 + 40_000);
        Assert.Equal([10_000, 40_000], ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void A_refresh_of_a_live_interval_keeps_the_original_start()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 599, T0 + 10_000, T0 + 15_000);
        ledger.Apply(BossUid, 3, 599, T0 + 14_000, T0 + 25_000); // 갱신 — 만료만 늘어난다
        ledger.End(BossUid, 3, T0 + 24_000);

        Assert.Equal([10_000, 24_000], ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void Intervals_ending_after_the_battle_or_belonging_to_another_entity_are_excluded()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 3, 599, T0 + 50_000, T0 + 70_000);   // 전투(60초) 뒤에 끝난다
        ledger.Apply(BossUid + 1, 4, 599, T0 + 10_000, T0 + 20_000); // 다른 엔티티

        Assert.Empty(ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    [Fact]
    public void Unknown_slot_and_non_immunity_removals_are_ignored()
    {
        var ledger = new BossImmunityLedger();
        ledger.Apply(BossUid, 0, 599, T0 + 10_000, T0 + 20_000); // slot 0 = 제거와 짝지을 수 없다
        ledger.End(BossUid, 9, T0 + 15_000);                       // 무적이 아닌 slot 의 제거

        Assert.Empty(ledger.Snapshot(BossUid, T0, T0 + 60_000));
    }

    // ── 라이브 / 저장 경로 ─────────────────────────────────────────────────────────────────────────────────
    private const int Instance = 100;
    private const int BossCode = 2301008;
    private const int Dealer = 5001;
    private const int Summon = 9001;

    private static (DataManager Dm, DpsCalculator Calc, long[] Clock) Boss(bool dummy = false)
    {
        long[] now = { 1_000_000 };
        var dm = new DataManager { Clock = () => now[0] };
        dm.LoadMobs(new Dictionary<int, Mob> { [BossCode] = new Mob(BossCode, "보스", Boss: true, IsDummy: dummy) });
        dm.SaveMobId(Instance, BossCode);
        dm.SaveNickname(Dealer, "딜러", isExecutor: true, server: 2003, jobByte: 32);
        return (dm, new DpsCalculator(dm), now);
    }

    private static void Hit(DataManager dm, long timestamp, int damage, bool dot = false, int actor = Dealer) =>
        dm.SaveDamage(
            new ParsedDamagePacket { ActorId = actor, TargetId = Instance, Damage = damage, Timestamp = timestamp, Dot = dot },
            dm.CurrentEpoch());

    [Fact]
    public void Live_report_counts_direct_hits_only_and_excludes_confirmed_boss_immunity()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss();
        long t = clock[0];
        dm.MobHp(Instance, 1_000_000);
        dm.StartBattle(Instance);
        Hit(dm, t + 1_000, 100);                 // 직접 타격 — [0, 3000)
        Hit(dm, t + 8_000, 100, dot: true);      // 지속 피해 — 가동률에 안 든다(DPS 에는 든다)
        dm.SaveBossImmunity(Instance, 7, 599, t + 10_000, t + 20_000);
        dm.RemoveBuffSlots(Instance, [7], t + 15_000);
        Hit(dm, t + 21_000, 100);                // 마지막 타격 = 전투 끝 → 덮을 시간이 없다

        DpsReport live = calc.GetDps();
        AttackUptime? u = calc.GetAttackUptime(live, Dealer);

        Assert.NotNull(u);
        Assert.Null(live.AttackUptime);           // 진행 중 리포트는 얼리지 않는다
        Assert.Equal(20_000, u!.DurationMs);
        Assert.Equal([0, 3_000], u.Active);
        Assert.Equal([9_000, 14_000], u.Immune);
        Assert.Equal(15_000, u.AvailableMs);
    }

    [Fact]
    public void Saved_report_freezes_the_uptime_and_reads_only_the_frozen_value()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss();
        DpsLog? saved = null;
        calc.OnBattleLogged = l => saved = l;
        long t = clock[0];
        dm.MobHp(Instance, 1_000_000);
        dm.StartBattle(Instance);
        Hit(dm, t + 1_000, 100);
        Hit(dm, t + 2_000, 100);
        Hit(dm, t + 9_000, 100);
        calc.GetDps();

        clock[0] = t + 10_000;
        dm.EndBattle(Instance);
        calc.GetDps();

        Assert.NotNull(saved);
        Assert.NotNull(saved!.Report.AttackUptime);
        AttackUptime frozen = saved.Report.AttackUptime![Dealer];
        Assert.Equal([0, 4_000], frozen.Active);
        Assert.Same(frozen, calc.GetAttackUptime(saved.Report, Dealer));
    }

    [Fact]
    public void A_saved_report_without_a_value_stays_unavailable_instead_of_reading_the_live_cache()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss();
        long t = clock[0];
        dm.MobHp(Instance, 1_000_000);
        dm.StartBattle(Instance);
        Hit(dm, t + 1_000, 100);
        Hit(dm, t + 5_000, 100);
        DpsReport live = calc.GetDps();

        // 이 필드가 생기기 전에 저장된 기록 = 빈 사전(BattleHistoryStore 가 null 을 이렇게 바꾼다).
        var old = new DpsReport
        {
            BattleStart = live.BattleStart, BattleEnd = live.BattleEnd, Target = live.Target,
            AttackUptime = new Dictionary<int, AttackUptime>(),
        };

        Assert.Null(calc.GetAttackUptime(old, Dealer));
    }

    [Fact]
    public void Dummy_targets_have_no_attack_uptime()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss(dummy: true);
        dm.DummyTestMode = true;
        long t = clock[0];
        dm.MobHp(Instance, 1_000_000);
        dm.StartBattle(Instance);
        Hit(dm, t + 1_000, 100);
        Hit(dm, t + 5_000, 100);

        DpsReport live = calc.GetDps();

        Assert.Null(calc.GetAttackUptime(live, Dealer));
    }

    [Fact]
    public void Summon_hits_folded_onto_the_owner_do_not_count_as_the_owners_direct_hits()
    {
        (DataManager dm, DpsCalculator calc, long[] clock) = Boss();
        dm.SaveSummon(Summon, Dealer);
        long t = clock[0];
        dm.MobHp(Instance, 1_000_000);
        dm.StartBattle(Instance);
        Hit(dm, t + 1_000, 100);                 // 본인
        Hit(dm, t + 8_000, 100, actor: Summon);  // 소환수 — 주인 DPS 에는 접히지만 가동률엔 안 든다
        Hit(dm, t + 12_000, 100);

        DpsReport live = calc.GetDps();
        AttackUptime? u = calc.GetAttackUptime(live, Dealer);

        Assert.NotNull(u);
        Assert.Equal([0, 3_000], u!.Active);
    }

    [Fact]
    public void Uptime_survives_the_history_file_round_trip_and_old_files_read_as_unavailable()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wm_uptime_" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new DpsReport
            {
                BattleStart = 1_000_000, BattleEnd = 1_060_000,
                Target = new MobInfo(Instance, new Mob(BossCode, "보스", Boss: true)),
                AttackUptime = new Dictionary<int, AttackUptime>
                {
                    [Dealer] = AttackUptime.Build(60_000, [0, 1_000, 30_000], [10_000, 20_000]),
                },
            };
            var store = new BattleHistoryStore(dir);
            store.Write(1, new DpsLog { Report = report, Packets = [] });
            store.Write(2, new DpsLog { Report = new DpsReport { BattleStart = 2_000_000, BattleEnd = 2_010_000 }, Packets = [] });

            List<(long Id, DpsLog Log)> loaded = store.Load();

            AttackUptime back = loaded[0].Log.Report.AttackUptime![Dealer];
            Assert.Equal(60_000, back.DurationMs);
            Assert.Equal([0, 4_000, 30_000, 33_000], back.Active);
            Assert.Equal([10_000, 20_000], back.Immune);
            Assert.NotNull(loaded[1].Log.Report.AttackUptime);  // null(=라이브)로 남지 않는다
            Assert.Empty(loaded[1].Log.Report.AttackUptime!);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
        }
    }
}
