using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>Spec for the pure field-boss reminder schedule (<see cref="FieldBossAlarm"/>) and the boss
/// catalog it reads names and regions from.</summary>
public class FieldBossAlarmTests
{
    private const long Now = 1_783_000_000_000L;

    [Fact]
    public void Catalog_lists_every_boss_split_by_region()
    {
        var all = FieldBossCatalog.All();
        // 85 + 감시자 카이라의 둘째 개체 2600099 (클라 125) + 엘테넨·모르헤임 2부 5종씩 (2026-11-04)
        Assert.Equal(96, all.Count);
        Assert.Equal(24, FieldBossCatalog.InRegion(FieldBossRegion.Verteron).Count);
        Assert.Equal(24, FieldBossCatalog.InRegion(FieldBossRegion.Altgard).Count);
        Assert.Equal(17, FieldBossCatalog.InRegion(FieldBossRegion.Eltnen).Count);
        Assert.Equal(17, FieldBossCatalog.InRegion(FieldBossRegion.Morheim).Count);
        Assert.Equal(14, FieldBossCatalog.InRegion(FieldBossRegion.Abyss).Count);
        Assert.All(all, b => Assert.False(string.IsNullOrWhiteSpace(b.Name)));
        Assert.Equal(all.Count, all.Select(b => b.Code).Distinct().Count());
        Assert.Equal(all.Count, all.Select(b => b.WireCode).Distinct().Count());
    }

    [Fact]
    public void Every_region_maps_to_the_world_map_ids_the_broadcast_carries()
    {
        Assert.True(FieldBossCatalog.TryResolveRegionForMap(1010, out FieldBossRegion verteron));
        Assert.Equal(FieldBossRegion.Verteron, verteron);
        Assert.True(FieldBossCatalog.TryResolveRegionForMap(1011, out FieldBossRegion eltnen));
        Assert.Equal(FieldBossRegion.Eltnen, eltnen);
        Assert.True(FieldBossCatalog.TryResolveRegionForMap(1110, out FieldBossRegion altgard));
        Assert.Equal(FieldBossRegion.Altgard, altgard);
        Assert.True(FieldBossCatalog.TryResolveRegionForMap(1111, out FieldBossRegion morheim));
        Assert.Equal(FieldBossRegion.Morheim, morheim);
        Assert.True(FieldBossCatalog.TryResolveRegionForMap(FieldBossCatalog.AbyssLowerMapId, out FieldBossRegion low));
        Assert.Equal(FieldBossRegion.Abyss, low);
        Assert.True(FieldBossCatalog.TryResolveRegionForMap(FieldBossCatalog.AbyssMiddleMapId, out FieldBossRegion mid));
        Assert.Equal(FieldBossRegion.Abyss, mid);

        Assert.False(FieldBossCatalog.TryResolveRegionForMap(9999, out _));
    }

    [Fact]
    public void Wire_codes_resolve_slot_codes_mob_codes_and_the_legacy_alias()
    {
        // 베르테론/알트가르드/어비스 ride a per-map slot code…
        Assert.True(FieldBossCatalog.TryResolveWireCode(101002, out int kutar));
        Assert.Equal(2100040, kutar);
        Assert.True(FieldBossCatalog.TryResolveWireCode(111001, out int danar));
        Assert.Equal(2400017, danar);
        Assert.True(FieldBossCatalog.TryResolveWireCode(2002, out int kaira));
        Assert.Equal(2600089, kaira);

        // 엘테넨 switched to slot codes with the 2026-11-04 update (2부), and still takes the old mob code.
        Assert.True(FieldBossCatalog.TryResolveWireCode(101101, 1011, out int beremon));
        Assert.Equal(2101217, beremon);
        Assert.True(FieldBossCatalog.TryResolveWireCode(2101217, 1011, out int beremonByMobCode));
        Assert.Equal(2101217, beremonByMobCode);
        Assert.True(FieldBossCatalog.TryResolveWireCode(101109, 1011, out int nidhoggBySlot));
        Assert.Equal(2101343, nidhoggBySlot);
        Assert.True(FieldBossCatalog.TryResolveWireCode(101117, 1011, out int tarna));
        Assert.Equal(2101602, tarna);

        // 모르헤임 switched to slot codes with the 2026-11-04 update (2부), and still takes the old mob code.
        Assert.True(FieldBossCatalog.TryResolveWireCode(111101, 1111, out int pargon));
        Assert.Equal(2406034, pargon);
        Assert.True(FieldBossCatalog.TryResolveWireCode(2406034, 1111, out int pargonByMobCode));
        Assert.Equal(2406034, pargonByMobCode);
        Assert.True(FieldBossCatalog.TryResolveWireCode(111117, 1111, out int teitra));
        Assert.Equal(2406992, teitra);
        Assert.True(FieldBossCatalog.TryResolveWireCode(2406992, 1111, out int teitraByMobCode));
        Assert.Equal(2406992, teitraByMobCode);

        // the pre-datamine 니호그 code still resolves to the corrected one
        Assert.True(FieldBossCatalog.TryResolveWireCode(2101349, out int nidhogg));
        Assert.Equal(2101343, nidhogg);

        Assert.False(FieldBossCatalog.TryResolveWireCode(424242, out _));
    }

    [Fact]
    public void Map_scoped_resolution_rejects_a_code_from_another_region()
    {
        Assert.True(FieldBossCatalog.TryResolveWireCode(101002, 1010, out int onItsOwnMap));
        Assert.Equal(2100040, onItsOwnMap);
        Assert.False(FieldBossCatalog.TryResolveWireCode(101002, 1111, out _)); // 베르테론 슬롯코드 in a 모르헤임 table
    }

    [Fact]
    public void A_lead_is_due_inside_its_one_minute_window()
    {
        var timers = new Dictionary<int, long> { [2406034] = Now + 10 * 60_000L - 5_000 }; // 9m55s out
        var due = FieldBossAlarm.DueAlerts(timers, Now, new[] { 10 });

        FieldBossAlarm.Due d = Assert.Single(due);
        Assert.Equal(2406034, d.Code);
        Assert.Equal(10, d.LeadMinutes);
    }

    [Fact]
    public void A_lead_is_not_due_before_or_after_its_window()
    {
        var timers = new Dictionary<int, long> { [2406034] = Now + 12 * 60_000L }; // 12m out
        Assert.Empty(FieldBossAlarm.DueAlerts(timers, Now, new[] { 10 }));         // before the (9,10] window

        var past = new Dictionary<int, long> { [2406034] = Now - 60_000L };        // already spawned
        Assert.Empty(FieldBossAlarm.DueAlerts(past, Now, new[] { 10 }));
    }

    [Fact]
    public void Multiple_leads_can_each_fire()
    {
        var timers = new Dictionary<int, long>
        {
            [2406034] = Now + 5 * 60_000L - 1_000,   // in the 5-min window
            [2101217] = Now + 30 * 60_000L - 1_000,  // in the 30-min window
        };
        var due = FieldBossAlarm.DueAlerts(timers, Now, new[] { 5, 10, 30 });
        Assert.Equal(2, due.Count);
        Assert.Contains(due, d => d.Code == 2406034 && d.LeadMinutes == 5);
        Assert.Contains(due, d => d.Code == 2101217 && d.LeadMinutes == 30);
    }

    [Fact]
    public void Key_is_stable_per_boss_respawn_lead()
    {
        var d = new FieldBossAlarm.Due(2406034, Now, 10);
        Assert.Equal(FieldBossAlarm.Key(d), FieldBossAlarm.Key(new FieldBossAlarm.Due(2406034, Now, 10)));
        Assert.NotEqual(FieldBossAlarm.Key(d), FieldBossAlarm.Key(new FieldBossAlarm.Due(2406034, Now, 5)));
    }

    [Fact]
    public void Catalog_resolves_known_and_unknown_codes()
    {
        Assert.Equal("경계의 방랑자 파르곤", FieldBossCatalog.Name(2406034));
        Assert.True(FieldBossCatalog.IsKnown(2406034));
        Assert.False(FieldBossCatalog.IsKnown(9999999));
        Assert.Contains("9999999", FieldBossCatalog.Name(9999999));
        Assert.Equal(FieldBossRegion.Morheim, FieldBossCatalog.Region(2406034));
        Assert.Null(FieldBossCatalog.Region(9999999));
    }

    [Fact]
    public void Fixed_schedule_only_covers_the_abyss_fortress_bosses()
    {
        Assert.True(FieldBossFixedSchedule.HasFixedSchedule(2600084));   // 수호신장 나흐마 — 요새 공성
        Assert.False(FieldBossFixedSchedule.HasFixedSchedule(2406034));  // 모르헤임은 일반 리스폰 타이머
        Assert.Equal("금·일 22:05", FieldBossFixedSchedule.Describe(2600480));   // 실캡처: 슬롯 2202 금 22:05
        // 수·토 그룹은 서버 그룹별 아티쟁 시각을 따라가므로(2026-10-07) 배지에 고정 시각을 적지 않는다.
        Assert.Equal("수·토 아티쟁 종료 후", FieldBossFixedSchedule.Describe(2600520)); // 처형관 드라모스, 슬롯 2203
        Assert.Null(FieldBossFixedSchedule.Describe(2406034));

        // 감시자 카이라는 리젠 타이머가 아니라 시계로 도는 출현 알림으로 다룬다 — 여기에도, picker에도 없다.
        Assert.False(FieldBossFixedSchedule.HasFixedSchedule(FieldBossCatalog.ScheduledSpawnCode));
        Assert.True(FieldBossCatalog.HasOwnAlarm(FieldBossCatalog.ScheduledSpawnCode));
        Assert.False(FieldBossCatalog.HasOwnAlarm(2600098));   // 집행자 카이라는 전용 알림이 아니다(11-11 제거됨 — 아래)
    }

    /// <summary>2026-11-11 패치 공지가 이름으로 적은 제거 보스 6종. 기댓값을 다른 상수에서 파생시키지 않고
    /// 리터럴로 박는다 — 같이 틀리면 영영 그린이다(카이라 앵커 선례).</summary>
    [Fact]
    public void The_six_post_war_bosses_are_removed_from_the_game_but_still_resolve()
    {
        int[] removed = [2600096, 2600097, 2600098, 2600520, 2600521, 2600522];
        string[] names = ["집행자 타마사", "집행자 아그로", "집행자 카이라", "처형관 드라모스", "반역자 듀칼", "파멸자 마라카"];

        Assert.Equal(
            removed,
            FieldBossCatalog.All().Where(b => FieldBossCatalog.IsRemovedFromGame(b.Code)).Select(b => b.Code).Order());
        for (int i = 0; i < removed.Length; i++)
        {
            Assert.True(FieldBossCatalog.IsKnown(removed[i]));                 // 행은 남는다 — 옛 기록이 이름으로 풀려야 한다
            Assert.Equal(names[i], FieldBossCatalog.Name(removed[i]));
            Assert.True(FieldBossCatalog.IsAbyss(removed[i]));
        }

        // 이름이 닮은 현역 보스는 건드리지 않는다.
        Assert.False(FieldBossCatalog.IsRemovedFromGame(2600068));  // 정령왕 아그로 — 매일 09·21시
        Assert.False(FieldBossCatalog.IsRemovedFromGame(FieldBossCatalog.ScheduledSpawnCode));      // 감시자 카이라
        Assert.False(FieldBossCatalog.IsRemovedFromGame(FieldBossCatalog.ScheduledSpawnTwinCode));  // 감시자 카이라 둘째
        Assert.False(FieldBossCatalog.IsRemovedFromGame(2600479));  // 분노한 수호신장 나흐마
    }

    /// <summary>클라 125(2026-11-11)의 두 번째 감시자 카이라(2600099). 첫째와 같은 전용 알림에 묶여
    /// picker·타이머 알림·고정 스케줄 어디에도 따로 서지 않는다 — 한 보스가 두 번 울리면 안 된다.</summary>
    [Fact]
    public void The_second_kaira_shares_the_firsts_own_alarm()
    {
        Assert.Equal(2600099, FieldBossCatalog.ScheduledSpawnTwinCode);
        Assert.True(FieldBossCatalog.IsKnown(2600099));
        Assert.Equal(FieldBossCatalog.Name(FieldBossCatalog.ScheduledSpawnCode), FieldBossCatalog.Name(2600099));
        Assert.True(FieldBossCatalog.HasOwnAlarm(2600099));
        Assert.False(FieldBossFixedSchedule.HasFixedSchedule(2600099));
        Assert.True(FieldBossCatalog.IsAbyss(2600099));
        Assert.DoesNotContain(
            FieldBossCatalog.InRegion(FieldBossRegion.Abyss).Where(b => !FieldBossCatalog.HasOwnAlarm(b.Code)),
            b => b.Name == FieldBossCatalog.Name(2600099));

        // 0x9101 슬롯 코드는 아직 모른다. 2002 는 여전히 첫째만 가리키고, 2009 는 지어내지 않았다.
        Assert.True(FieldBossCatalog.TryResolveWireCode(2002, out int first));
        Assert.Equal(FieldBossCatalog.ScheduledSpawnCode, first);
        Assert.False(FieldBossCatalog.TryResolveWireCode(2009, out _));
    }

    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);

    /// <summary>KST 벽시계 시각을 Unix ms 로. 테스트가 실행 머신 시간대에 좌우되면 안 되므로 오프셋을
    /// 명시한다 — 이 저장소는 CI 에서 테스트를 돌리지 않아 그런 드리프트를 아무도 못 잡는다.</summary>
    private static long KstMs(int h, int m, int day = 2) =>
        new DateTimeOffset(2026, 9, day, h, m, 0, Kst).ToUnixTimeMilliseconds();

    /// <summary>일정의 정본은 <see cref="KairaAlarm.Spawners"/> 하나다. 시각을 어딘가에 또 적으면 그 사본이
    /// 로직과 갈라진다 — 2026-09-22 에 실제로 갈라졌다(로직은 0시 앵커, 실제 출현은 1시 앵커).
    /// <para>값은 클라 125(2026-11-11) <c>PeriodSpawn</c> 의 두 행이다: <c>FieldBoss_AR1_CycleBoss_01</c>
    /// (M_AR1_BeritraD_01_001 = 2600089) 01:00 / Cycle 720, <c>FieldBoss_AR1_CycleBoss_02</c>
    /// (M_AR1_BeritraD_01_003 = 2600099) 09:00 / Cycle 720. 직전 패치까지는 첫 행 하나가 01:00 / 240 이었다.</para></summary>
    [Fact]
    public void The_two_kairas_spawn_twelve_hours_apart_each_at_one_nine_thirteen_twenty_one()
    {
        Assert.Equal(
            new[]
            {
                new KairaSpawner(2600089, FirstHourKst: 1, IntervalHours: 12),
                new KairaSpawner(2600099, FirstHourKst: 9, IntervalHours: 12),
            },
            KairaAlarm.Spawners);
        Assert.Equal(new[] { 1, 9, 13, 21 }, KairaAlarm.SpawnHoursKst);

        // 설정 화면 문구도 같은 목록에서 나온다 — 손으로 적어 두면 거기만 옛 시각이 남는다.
        Assert.Equal("1·9·13·21", KairaAlarm.SpawnHoursText);
    }

    /// <summary>2026-11-11 변경의 핵심 회귀 그물. 4시간마다이던 시절의 05시·17시 슬롯은 이제 없다 — 거기서
    /// 울리면 아무도 없는 어비스로 사람을 보낸다.</summary>
    [Fact]
    public void The_five_and_seventeen_oclock_slots_of_the_four_hour_grid_are_gone()
    {
        var leads = new[] { 10, 5, 1 };

        foreach ((int h, int m) in new[] { (4, 50), (4, 55), (4, 59), (16, 50), (16, 55), (16, 59) })
        {
            Assert.Null(KairaAlarm.DueLead(KstMs(h, m), leads));
        }

        // 남은 네 슬롯은 그대로 울린다.
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(0, 50), leads));    // 01시 — 첫째
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(8, 50), leads));    // 09시 — 둘째
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(12, 50), leads));   // 13시 — 첫째
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(20, 50), leads));   // 21시 — 둘째

        // 05시·17시를 건너뛴 다음 출현: 01시 뒤는 09시, 13시 뒤는 21시(8시간 간격).
        Assert.Equal(KstMs(9, 0), KairaAlarm.NextSpawnMs(KstMs(1, 1)));
        Assert.Equal(KstMs(9, 0), KairaAlarm.NextSpawnMs(KstMs(5, 0)));
        Assert.Equal(KstMs(21, 0), KairaAlarm.NextSpawnMs(KstMs(13, 1)));
        Assert.Equal(KstMs(21, 0), KairaAlarm.NextSpawnMs(KstMs(17, 0)));
        Assert.Equal(KstMs(13, 0), KairaAlarm.NextSpawnMs(KstMs(9, 1)));   // 09시 뒤는 4시간 간격
    }

    /// <summary>이번 수정의 핵심 회귀 그물. 종전 구현은 0시 앵커라 여섯 슬롯이 전부 <b>한 시간 일찍</b>
    /// 울렸다. 옛 슬롯의 리드 분은 조용하고, 정확히 한 시간 뒤가 울려야 한다.</summary>
    [Fact]
    public void The_old_midnight_anchored_slots_no_longer_fire()
    {
        var leads = new[] { 10, 5, 1 };

        // 옛 격자(0·4·8·12·16·20시)의 10분 전 — 지금은 전부 조용해야 한다.
        Assert.Null(KairaAlarm.DueLead(KstMs(23, 50, day: 1), leads));   // 옛 0시 슬롯
        Assert.Null(KairaAlarm.DueLead(KstMs(3, 50), leads));            // 옛 4시 슬롯
        Assert.Null(KairaAlarm.DueLead(KstMs(19, 50), leads));           // 옛 20시 슬롯

        // 1시 앵커 쪽 — 정확히 한 시간 뒤가 슬롯이다(5시 슬롯은 2026-11-11 에 없어져 여기서 뺐다).
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(0, 50), leads));       // 1시 슬롯
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(20, 50), leads));      // 21시 슬롯
    }

    [Fact]
    public void Kaira_leads_are_due_only_before_a_spawn_slot()
    {
        var leads = new[] { 10, 5, 1 };

        // 21시는 출현 슬롯 — 리드가 맞는 분에만 뜬다.
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(20, 50), leads));
        Assert.Equal(5, KairaAlarm.DueLead(KstMs(20, 55), leads));
        Assert.Equal(1, KairaAlarm.DueLead(KstMs(20, 59), leads));
        Assert.Null(KairaAlarm.DueLead(KstMs(20, 52), leads));   // 리드에 없는 분
        Assert.Null(KairaAlarm.DueLead(KstMs(21, 0), leads));    // 출현 정각 자체는 0 lead → 켜진 리드가 없다

        // 22시는 슬롯이 아니다 — 옛 '매시 정각' 구현이라면 여기서 울렸다.
        Assert.Null(KairaAlarm.DueLead(KstMs(21, 50), leads));
        Assert.Null(KairaAlarm.DueLead(KstMs(21, 55), leads));
        Assert.Null(KairaAlarm.DueLead(KstMs(21, 59), leads));
    }

    /// <summary>하루 24시간을 전부 훑어 슬롯 집합이 <see cref="KairaAlarm.SpawnHoursKst"/> 와 정확히 같음을
    /// 확인한다. 00:00~00:59 는 첫 슬롯(01:00)보다 <b>이전</b>이고 21:01~23:59 는 마지막 슬롯 <b>이후</b>라
    /// 답이 자정을 넘는다 — 하루 중 계산 경로가 갈리는 두 구간이 다 여기 걸린다.</summary>
    [Fact]
    public void Every_hour_of_the_day_matches_the_declared_slot_list()
    {
        var leads = new[] { 10 };

        for (int hour = 0; hour < 24; hour++)
        {
            // 그 시각 정각의 10분 전 = (hour-1):50. 0시의 10분 전은 전날 23:50 이다.
            long tenBefore = KstMs(hour == 0 ? 23 : hour - 1, 50, day: hour == 0 ? 1 : 2);
            int? due = KairaAlarm.DueLead(tenBefore, leads);
            if (KairaAlarm.SpawnHoursKst.Contains(hour))
            {
                Assert.Equal(10, due);
            }
            else
            {
                Assert.Null(due);
            }
        }
    }

    /// <summary>첫 슬롯이 0시가 아니므로 자정 횡단이 <b>정상 경로</b>다: 21시 슬롯 다음은 익일 1시다.
    /// NextSpawnMs 는 날짜를 만지지 않고 "이번 분 + 남은 분"으로 더하므로 여기서 끊기기 쉽다.</summary>
    [Fact]
    public void The_first_slot_of_the_day_rolls_over_from_the_previous_evening()
    {
        var leads = new[] { 10, 5, 1 };

        long firstSlot = new DateTimeOffset(2026, 9, 2, 1, 0, 0, Kst).ToUnixTimeMilliseconds();
        Assert.Equal(firstSlot, KairaAlarm.NextSpawnMs(KstMs(21, 1, day: 1)));    // 전날 21시 슬롯 직후
        Assert.Equal(firstSlot, KairaAlarm.NextSpawnMs(KstMs(23, 59, day: 1)));   // 자정 직전
        Assert.Equal(firstSlot, KairaAlarm.NextSpawnMs(KstMs(0, 0)));             // 자정 직후
        Assert.Equal(firstSlot, KairaAlarm.NextSpawnMs(KstMs(0, 50)));            // 그날 첫 슬롯 이전

        // 리드도 자정을 넘겨 이어진다 — 00:50 은 같은 날 01:00 의 10분 전이다.
        Assert.Equal(10, KairaAlarm.DueLead(KstMs(0, 50), leads));
        Assert.Equal(1, KairaAlarm.DueLead(KstMs(0, 59), leads));
    }

    /// <summary>격자는 머신 시간대가 아니라 서버(KST)에 걸려 있다. 로컬 시로 재면 UTC+8 사용자는 모든
    /// 슬롯이 한 시간 어긋난다 — timeBasis 결정 전체를 지키는 그물이다.</summary>
    [Fact]
    public void The_grid_is_anchored_to_kst_not_to_the_machine_timezone()
    {
        var leads = new[] { 10 };

        // 같은 순간을 UTC+8 벽시계로 쓰면 20:50 이 아니라 19:50 이다. 그래도 KST 20:50 이므로 떠야 한다.
        long sameInstantFromPlus8 =
            new DateTimeOffset(2026, 9, 2, 19, 50, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
        Assert.Equal(KstMs(20, 50), sameInstantFromPlus8);
        Assert.Equal(10, KairaAlarm.DueLead(sameInstantFromPlus8, leads));

        // 반대로 UTC+8 사용자의 로컬 20:50 은 KST 21:50 이라 슬롯이 아니다.
        long localEveningInPlus8 =
            new DateTimeOffset(2026, 9, 2, 20, 50, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
        Assert.Null(KairaAlarm.DueLead(localEveningInPlus8, leads));
    }

    /// <summary>하루치를 분 단위로 훑어 두 스케줄이 실제로 갈렸음을 고정한다. 슈고는 매시 정각 그대로
    /// (24슬롯 × 3리드 = 72회), 카이라는 01·09·13·21시(4슬롯 × 3리드 = 12회).
    /// <para>⚠️ <b>개수만 세면 시각을 못 잡는다.</b> 4시간마다이던 시절엔 1440 = 6 × 240 이라 앵커가 0시든
    /// 1시든 하루 큐가 똑같이 18회였다 — 2026-09-02 의 틀린 앵커를 그린으로 통과시킨 게 정확히 이 착시였다.
    /// 그래서 개수가 아니라 <b>큐가 뜬 분의 집합</b>을 고정한다. 기댓값은 상수에서 파생시키지 않고 리터럴로
    /// 적는다(파생시키면 표가 틀릴 때 기댓값도 같이 틀려 계속 그린이다).</para></summary>
    [Fact]
    public void A_full_day_gives_kaira_twelve_cues_at_exactly_these_minutes()
    {
        var leads = new[] { 10, 5, 1 };
        var kairaAt = new List<int>();   // KST 자정으로부터 몇 분째에 큐가 떴나
        int shugo = 0;

        for (int minute = 0; minute < 24 * 60; minute++)
        {
            long ms = KstMs(0, 0) + (minute * 60_000L);
            if (KairaAlarm.DueLead(ms, leads) is not null)
            {
                kairaAt.Add(minute);
            }

            // 슈고는 사용자 벽시계 기준이므로 같은 분을 KST 벽시계로 그대로 넘긴다.
            DateTime wall = new DateTimeOffset(2026, 9, 2, 0, 0, 0, Kst).AddMinutes(minute).DateTime;
            if (ShugoAlarm.DueLead(wall, leads) is not null)
            {
                shugo++;
            }
        }

        Assert.Equal(
            new[]
            {
                50, 55, 59,           // 00:50/00:55/00:59 → 01시 슬롯 (첫째 2600089)
                530, 535, 539,        // 08:50…           → 09시 (둘째 2600099)
                770, 775, 779,        // 12:50…           → 13시 (첫째)
                1250, 1255, 1259,     // 20:50…           → 21시 (둘째)
            },
            kairaAt);
        Assert.Equal(72, shugo);
    }

    /// <summary>토스트가 찍는 "· HH:mm" 의 근거. DueLead 와 같은 격자를 공유해야 한다.</summary>
    [Fact]
    public void The_next_spawn_is_the_slot_the_lead_is_counting_down_to()
    {
        long spawn21 = new DateTimeOffset(2026, 9, 2, 21, 0, 0, Kst).ToUnixTimeMilliseconds();
        Assert.Equal(spawn21, KairaAlarm.NextSpawnMs(KstMs(20, 50)));
        Assert.Equal(spawn21, KairaAlarm.NextSpawnMs(KstMs(20, 59)));
        Assert.Equal(spawn21, KairaAlarm.NextSpawnMs(KstMs(13, 1)));   // 13시 슬롯 직후 → 다음은 21시
        Assert.Equal(spawn21, KairaAlarm.NextSpawnMs(KstMs(21, 0)));   // 정각 자신
    }

    /// <summary>시각 목록이 말없이 기대는 전제. 개체의 주기가 24시간을 나누어떨어뜨리지 않으면(예: 5시간)
    /// 출현 시각이 날마다 밀려 "하루의 시각 목록"이라는 것 자체가 없어지고, 설정 화면은 첫날의 시각만 계속
    /// 인쇄한다. 조용히 깨지는 자리라 전제를 그물로 세워 둔다.</summary>
    [Fact]
    public void Every_spawner_interval_divides_the_day_so_the_hours_repeat_daily()
    {
        Assert.All(KairaAlarm.Spawners, s =>
        {
            Assert.InRange(s.IntervalHours, 1, 24);
            Assert.Equal(0, 24 % s.IntervalHours);
            Assert.InRange(s.FirstHourKst, 0, 23);
        });

        // 두 개체의 슬롯이 겹치지 않는다 — 겹치면 한 시각에 알림은 하나만 울리고 목록도 줄어든다.
        Assert.Equal(KairaAlarm.Spawners.Sum(s => 24 / s.IntervalHours), KairaAlarm.SpawnHoursKst.Count);
    }

    /// <summary>화면 문구가 상수에서 파생된다는 이번 설계의 유일한 실효 그물. App.Wpf 엔 테스트 프로젝트가
    /// 없어 바인딩 자체는 못 돌려 보므로, 대신 <c>SettingsWindow.xaml</c> 소스를 읽어 <b>출현 시각을 손으로
    /// 적은 리터럴이 다시 들어오지 않았는지</b>를 본다. 2026-09-22 이전엔 거기 "0·4·8·12·16·20시"가 박혀
    /// 있어서, 로직만 고치면 화면은 계속 옛 시각을 주장하는 상태였다.</summary>
    [Fact]
    public void The_settings_screen_does_not_hardcode_the_spawn_hours()
    {
        string xaml = RepoFile("dotnet", "src", "WaffleMeter.App.Wpf", "SettingsWindow.xaml");

        Assert.Contains("{Binding KairaScheduleDesc}", xaml, StringComparison.Ordinal);
        foreach (string literal in new[] { "0·4·8", "1·5·9", "00·04·08", "01·05·09", "1·9·13", "01·09·13" })
        {
            Assert.DoesNotContain(literal, xaml, StringComparison.Ordinal);
        }
    }

    /// <summary>그 바인딩이 실제로 무언가에 닿는지까지 본다. <b>WPF 바인딩 경로는 런타임에 풀리므로
    /// 오타가 나도 컴파일은 되고, 예외도 로그도 없이 설명이 통째 빈칸으로 렌더된다.</b> 하필 이번 변경의
    /// 핵심이 "화면 문구를 상수에서 파생시킨다"인데, App.Wpf 엔 테스트 프로젝트가 없어 바인딩을 실제로
    /// 돌려 볼 수가 없다. 그래서 양쪽 소스를 읽어 <b>이름이 서로 맞는지</b>만이라도 고정한다.</summary>
    [Fact]
    public void Every_binding_the_kaira_settings_block_uses_resolves_to_a_public_property()
    {
        string xaml = RepoFile("dotnet", "src", "WaffleMeter.App.Wpf", "SettingsWindow.xaml");
        string vm = RepoFile("dotnet", "src", "WaffleMeter.App.Wpf", "SettingsViewModel.cs");

        // 설정 화면의 감시자 카이라 블록이 쓰는 바인딩 전부.
        string[] paths = { "KairaScheduleDesc", "KairaAlarmEnabled", "KairaLead10", "KairaLead5", "KairaLead1" };

        foreach (string path in paths)
        {
            Assert.Contains($"{{Binding {path}}}", xaml, StringComparison.Ordinal);
            Assert.Matches($@"public\s+\w+\??\s+{path}\b", vm);
        }
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, Path.Combine(parts));
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"{parts[^1]} 를 찾지 못했습니다 — 테스트가 저장소 밖에서 실행됐습니다.");
    }

    [Fact]
    public void Weekly_schedule_returns_the_next_matching_day_and_time()
    {
        // 2026-07-27 is a Monday → the 금·일 group's next spawn is Friday the 31st 22:05, the value the real
        // 2026-07-27 어비스 capture carried for that group, so the schedule reproduces the wire.
        long monday = new DateTimeOffset(2026, 7, 27, 9, 0, 0, TimeSpan.FromHours(9)).ToUnixTimeMilliseconds();
        Assert.True(FieldBossFixedSchedule.TryNextSpawn(2600479, monday, out long friday));
        Assert.Equal(new DateTimeOffset(2026, 7, 31, 22, 5, 0, TimeSpan.FromHours(9)).ToUnixTimeMilliseconds(), friday);

        // Same day but past the time → rolls to the pair's other day.
        long friLate = new DateTimeOffset(2026, 7, 31, 23, 0, 0, TimeSpan.FromHours(9)).ToUnixTimeMilliseconds();
        Assert.True(FieldBossFixedSchedule.TryNextSpawn(2600479, friLate, out long after));
        Assert.Equal(new DateTimeOffset(2026, 8, 2, 22, 5, 0, TimeSpan.FromHours(9)).ToUnixTimeMilliseconds(), after);

        // The 수·토 group used to answer Wednesday 22:35 here. Since 2026-10-07 it has no clock at all: its spawn
        // hangs off the server's own war start (21:20 / 21:50 / 22:20 by group), which only App.Core can see —
        // see ArtifactWarBossTests. A guessed 22:35 would be wrong for two groups out of three.
        Assert.False(FieldBossFixedSchedule.TryNextSpawn(2600521, monday, out long none));
        Assert.Equal(0, none);
        Assert.True(FieldBossFixedSchedule.HasFixedSchedule(2600521));
        Assert.True(FieldBossFixedSchedule.IsArtifactWarTied(2600521));
        Assert.True(FieldBossFixedSchedule.IsArtifactWarTied(2600520));   // 처형관 드라모스 — 슬롯 2203, 아티쟁 연동
        Assert.False(FieldBossFixedSchedule.IsArtifactWarTied(2600479));  // 분노한 수호신장 나흐마 — 금·일
    }

    /// <summary>정령왕 아그로 (2026-10-28 패치) — 매일 KST 09:00·21:00. Pinned with literal times, not values derived
    /// from <see cref="FieldBossFixedSchedule.DailySpawnHoursKst"/>: the 감시자 카이라 grid stayed green for three weeks
    /// with the wrong anchor because its test only re-read the constant.</summary>
    [Theory]
    [InlineData(10, 28, 0, 30, 10, 28, 9)]   // 자정 뒤 → 같은 날 09시
    [InlineData(10, 28, 8, 59, 10, 28, 9)]
    [InlineData(10, 28, 9, 0, 10, 28, 9)]    // 정각 그 자체는 아직 그 슬롯
    [InlineData(10, 28, 9, 1, 10, 28, 21)]
    [InlineData(10, 28, 20, 59, 10, 28, 21)]
    [InlineData(10, 28, 21, 1, 10, 29, 9)]   // 21시 뒤 → 이튿날 09시
    [InlineData(10, 31, 23, 59, 11, 1, 9)]   // 달이 넘어가도
    public void The_daily_agro_spawns_at_nine_and_twenty_one_kst(int mo, int d, int h, int mi, int eMo, int eD, int eH)
    {
        var kst = TimeSpan.FromHours(9);
        long from = new DateTimeOffset(2026, mo, d, h, mi, 0, kst).ToUnixTimeMilliseconds();

        Assert.True(FieldBossFixedSchedule.TryNextSpawn(2600068, from, out long target));
        Assert.Equal(new DateTimeOffset(2026, eMo, eD, eH, 0, 0, kst).ToUnixTimeMilliseconds(), target);
    }

    [Fact]
    public void The_daily_agro_is_a_fixed_schedule_of_its_own()
    {
        Assert.True(FieldBossFixedSchedule.HasFixedSchedule(2600068));
        Assert.True(FieldBossFixedSchedule.IsDaily(2600068));
        Assert.False(FieldBossFixedSchedule.IsArtifactWarTied(2600068));
        Assert.Equal("매일 09:00·21:00", FieldBossFixedSchedule.Describe(2600068));
        Assert.Equal([2600068], FieldBossFixedSchedule.DailyCodes);

        // 집행자 아그로(2600097, 슬롯 2007)는 이름만 닮은 다른 보스 — 여전히 아티쟁 그룹이다.
        Assert.False(FieldBossFixedSchedule.IsDaily(2600097));
        Assert.True(FieldBossFixedSchedule.IsArtifactWarTied(2600097));
    }
}
