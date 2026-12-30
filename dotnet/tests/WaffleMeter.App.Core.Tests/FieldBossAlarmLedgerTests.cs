using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// 제보(2026-12-30): "나흐마가 중층에 2마리, 하층에 3마리 동시에 뜨는데 알림이 그만큼 한번에 뜬다."
/// 한 번의 출현에는 알림도 한 번이어야 한다 — 피커에서 몇 줄을 켜 두었든.
/// </summary>
public sealed class FieldBossAlarmLedgerTests
{
    private const long Now = 1_783_000_000_000L;
    private const long Spawn = Now + 5 * 60_000L - 1_000; // 5분 전 구간 안

    private static readonly int[] Lower = [2600084, 2600093, 2600094]; // 수호신장 나흐마 (하층)
    private static readonly int[] Middle = [2600479, 2600480];         // 분노한 수호신장 나흐마 (중층)
    private static readonly int[] Leads = [5, 10, 30];

    private static IReadOnlyList<FieldBossAlarm.Due> Poll(
        FieldBossAlarmLedger ledger, long nowMs, params (int Code, long TargetMs)[] timers) =>
        ledger.Admit(
            FieldBossAlarm.DueAlerts(timers.ToDictionary(t => t.Code, t => t.TargetMs), nowMs, Leads), nowMs);

    [Fact]
    public void The_group_is_every_nahma_row_of_the_catalog_and_nothing_else()
    {
        int[] grouped = FieldBossCatalog.All()
            .Where(b => FieldBossCatalog.AlarmGroup(b.Code) != 0)
            .Select(b => b.Code)
            .ToArray();

        Assert.Equal(Lower.Concat(Middle), grouped);
        Assert.All(grouped, code => Assert.Equal(FieldBossCatalog.NahmaAlarmGroup, FieldBossCatalog.AlarmGroup(code)));
        Assert.Equal(0, FieldBossCatalog.AlarmGroup(2600068)); // 정령왕 아그로
        Assert.Equal(0, FieldBossCatalog.AlarmGroup(1));       // 모르는 코드
    }

    [Fact]
    public void Five_nahma_slots_due_at_once_ring_once()
    {
        var ledger = new FieldBossAlarmLedger();

        IReadOnlyList<FieldBossAlarm.Due> fired = Poll(
            ledger, Now, Lower.Concat(Middle).Select(c => (c, Spawn)).ToArray());

        FieldBossAlarm.Due only = Assert.Single(fired);
        Assert.Equal("수호신장 나흐마", FieldBossCatalog.Name(only.Code)); // 표 순서로 가장 앞선 것(하층)
        Assert.Equal(5, only.LeadMinutes);

        // 다음 틱에도, 그다음 틱에도 다시 울리지 않는다.
        Assert.Empty(Poll(ledger, Now + 1_000, Lower.Concat(Middle).Select(c => (c, Spawn)).ToArray()));
    }

    [Fact]
    public void Each_lead_of_the_same_spawn_still_rings_once()
    {
        var ledger = new FieldBossAlarmLedger();
        long spawn = Now + 30 * 60_000L - 1_000;
        (int, long)[] timers = Lower.Concat(Middle).Select(c => (c, spawn)).ToArray();

        Assert.Equal(30, Assert.Single(Poll(ledger, Now, timers)).LeadMinutes);
        Assert.Equal(10, Assert.Single(Poll(ledger, Now + 20 * 60_000L, timers)).LeadMinutes);
        Assert.Equal(5, Assert.Single(Poll(ledger, Now + 25 * 60_000L, timers)).LeadMinutes);
    }

    [Fact]
    public void Slots_whose_times_differ_by_seconds_are_still_one_spawn()
    {
        // 하층과 중층은 서로 다른 맵의 표다. 몇 초 어긋나면 N분 전 구간에 들어오는 틱도 어긋난다.
        var ledger = new FieldBossAlarmLedger();
        (int, long)[] timers = [(Middle[0], Spawn), (Lower[0], Spawn + 20_000)];

        FieldBossAlarm.Due first = Assert.Single(Poll(ledger, Now, timers));           // 중층만 구간 안
        Assert.Equal(Middle[0], first.Code);
        Assert.Empty(Poll(ledger, Now + 20_000, timers));                              // 하층이 뒤따라 들어와도 조용하다
    }

    [Fact]
    public void The_row_that_rings_is_the_first_ticked_one_in_catalog_order()
    {
        // 호출자는 피커에서 끈 줄을 넘기지 않는다. 하층을 전부 껐으면 중층 이름으로 한 번 울린다.
        var ledger = new FieldBossAlarmLedger();

        FieldBossAlarm.Due only = Assert.Single(Poll(ledger, Now, Middle.Select(c => (c, Spawn)).ToArray()));

        Assert.Equal(Middle[0], only.Code);
        Assert.Equal("분노한 수호신장 나흐마", FieldBossCatalog.Name(only.Code));
    }

    [Fact]
    public void The_next_spawn_rings_again()
    {
        var ledger = new FieldBossAlarmLedger();
        Assert.Single(Poll(ledger, Now, Lower.Select(c => (c, Spawn)).ToArray()));

        long twoDays = 2 * 24 * 3_600_000L;
        Assert.Single(Poll(ledger, Now + twoDays, Lower.Select(c => (c, Spawn + twoDays)).ToArray()));
    }

    [Fact]
    public void A_muted_alert_that_was_never_admitted_can_still_ring_later()
    {
        // 전투 중 음소거: 호출자가 아예 넘기지 않으므로 장부에 남지 않는다. 전투가 끝나고 아직 구간 안이면 울린다.
        var ledger = new FieldBossAlarmLedger();
        Assert.Empty(ledger.Admit([], Now));

        Assert.Single(Poll(ledger, Now + 30_000, Lower.Select(c => (c, Spawn)).ToArray()));
    }

    [Fact]
    public void Ordinary_bosses_keep_ringing_one_by_one()
    {
        // 묶음이 아닌 보스는 종전 그대로다 — 같은 순간에 리젠해도 각자 울리고, 같은 이름의 다른 지역 보스도 따로다.
        var ledger = new FieldBossAlarmLedger();
        (int, long)[] timers = [(2101131, Spawn), (2400853, Spawn), (2406034, Spawn)]; // 군단장 라그타 ×2 지역, 파르곤

        Assert.Equal(3, Poll(ledger, Now, timers).Count);
        Assert.Empty(Poll(ledger, Now + 1_000, timers));

        // 같은 보스의 리젠 시각이 바뀌면(다시 잡힘) 그 시각의 알림은 새로 울린다.
        Assert.Single(Poll(ledger, Now + 2_000, (2406034, Spawn - 30_000)));
    }

    [Fact]
    public void Nahma_does_not_swallow_another_boss_due_at_the_same_moment()
    {
        var ledger = new FieldBossAlarmLedger();

        IReadOnlyList<FieldBossAlarm.Due> fired = Poll(
            ledger, Now, (Lower[0], Spawn), (Lower[1], Spawn), (2600068, Spawn)); // + 정령왕 아그로

        Assert.Equal(2, fired.Count);
        Assert.Contains(fired, d => d.Code == 2600068);
    }
}
