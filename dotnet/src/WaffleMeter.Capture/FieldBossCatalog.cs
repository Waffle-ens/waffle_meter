using System.Globalization;

namespace WaffleMeter.Capture;

/// <summary>The world map region a field boss belongs to. The 0x9101 timer broadcast is scoped to the map
/// the character is standing in, so the region is also what the alarm picker groups by. 어비스 하층/중층은
/// 서로 다른 맵(20/22)이지만 한 탭으로 묶어 보여준다.</summary>
public enum FieldBossRegion
{
    Verteron,
    Altgard,
    Eltnen,
    Morheim,
    Abyss,
}

/// <summary>One field boss: its mob code, display name, the code the timer packet carries for it
/// (<see cref="TimerCode"/>, 0 when the packet uses the mob code itself), its region and the world map id.</summary>
public readonly record struct FieldBossInfo(int Code, string Name, int TimerCode, FieldBossRegion Region, int MapId)
{
    /// <summary>The value the 0x9101 record actually carries for this boss.</summary>
    public int WireCode => TimerCode > 0 ? TimerCode : Code;
}

/// <summary>
/// Field-boss table for the respawn-timer alerts: boss code → name, region and the code the timer packet
/// carries. Lives in the capture assembly because <see cref="FieldBossTimerParser"/> needs the set of valid
/// wire codes — 베르테론/알트가르드는 몹 코드가 아니라 <b>맵별 슬롯 코드</b>(맵id×100+순번, 예 1010→101001)를
/// 싣고, 어비스는 2001·2201처럼 아주 작은 값이라 숫자 범위만으로는 잡음과 구분되지 않는다.
/// <para>이름은 클라이언트 데이터마인(<c>Assets/json/mobs.json</c>) 기준이며, 지역·슬롯코드·고정 스케줄은
/// 실캡처(모르헤임 맵 1111, 12엔트리)로 교차검증했다.</para>
/// </summary>
public static class FieldBossCatalog
{
    private static readonly FieldBossInfo[] Bosses =
    {
        // ---- 베르테론 (map 1010) ----
        new(2100040, "썩은 쿠타르", 101002, FieldBossRegion.Verteron, 1010),
        new(2100076, "광투사 쿠산", 101004, FieldBossRegion.Verteron, 1010),
        new(2100003, "동쪽의 네이켈", 101001, FieldBossRegion.Verteron, 1010),
        new(2100050, "서쪽의 케르논", 101003, FieldBossRegion.Verteron, 1010),
        new(2100077, "제사장 가르심", 101005, FieldBossRegion.Verteron, 1010),
        new(2100079, "호위병 티간트", 101006, FieldBossRegion.Verteron, 1010),
        new(2100141, "만개한 코린", 101007, FieldBossRegion.Verteron, 1010),
        new(2100177, "분노한 사루스", 101008, FieldBossRegion.Verteron, 1010),
        new(2100178, "피송곳니 프닌", 101009, FieldBossRegion.Verteron, 1010),
        new(2100582, "배교자 레일라", 101010, FieldBossRegion.Verteron, 1010),
        new(2100617, "검은 촉수 라와", 101011, FieldBossRegion.Verteron, 1010),
        new(2100661, "환몽의 카시아", 101012, FieldBossRegion.Verteron, 1010),
        new(2100708, "백부장 데미로스", 101013, FieldBossRegion.Verteron, 1010),
        new(2100718, "신성한 안사스", 101014, FieldBossRegion.Verteron, 1010),
        new(2100876, "수확관리자 모샤브", 101015, FieldBossRegion.Verteron, 1010),
        new(2100877, "감시병기 크나쉬", 101016, FieldBossRegion.Verteron, 1010),
        new(2100988, "학자 라울라", 101017, FieldBossRegion.Verteron, 1010),
        new(2100989, "숲전사 우라무", 101018, FieldBossRegion.Verteron, 1010),
        new(2100991, "추격자 타울로", 101019, FieldBossRegion.Verteron, 1010),
        new(2101016, "연구관 세트람", 101020, FieldBossRegion.Verteron, 1010),
        new(2101074, "영원의 가르투아", 101021, FieldBossRegion.Verteron, 1010),
        new(2101120, "침묵의 타르탄", 101022, FieldBossRegion.Verteron, 1010),
        new(2101122, "영혼 지배자 카샤파", 101023, FieldBossRegion.Verteron, 1010),
        new(2101131, "군단장 라그타", 101024, FieldBossRegion.Verteron, 1010),

        // ---- 알트가르드 (map 1110) ----
        new(2400017, "녹아내린 다나르", 111001, FieldBossRegion.Altgard, 1110),
        new(2400074, "검은 전사 아에드", 111002, FieldBossRegion.Altgard, 1110),
        new(2400140, "충실한 라지트", 111003, FieldBossRegion.Altgard, 1110),
        new(2400141, "광전사 발그", 111004, FieldBossRegion.Altgard, 1110),
        new(2400212, "포식자 가르산", 111005, FieldBossRegion.Altgard, 1110),
        new(2400223, "혈전사 란나르", 111006, FieldBossRegion.Altgard, 1110),
        new(2400274, "기만자 트리드", 111007, FieldBossRegion.Altgard, 1110),
        new(2400335, "푸른물결 켈피나", 111008, FieldBossRegion.Altgard, 1110),
        new(2400353, "총감독관 누타", 111009, FieldBossRegion.Altgard, 1110),
        new(2400358, "참모관 르사나", 111010, FieldBossRegion.Altgard, 1110),
        new(2400419, "별동대장 링크스", 111011, FieldBossRegion.Altgard, 1110),
        new(2400424, "모독자 노블루드", 111012, FieldBossRegion.Altgard, 1110),
        new(2400425, "망혼의 아칸 악시오스", 111013, FieldBossRegion.Altgard, 1110),
        new(2400474, "중독된 하디룬", 111014, FieldBossRegion.Altgard, 1110),
        new(2400504, "처형자 바르시엔", 111015, FieldBossRegion.Altgard, 1110),
        new(2400593, "드라칸 부대병기 구루타", 111016, FieldBossRegion.Altgard, 1110),
        new(2400607, "백전노장 슈자칸", 111017, FieldBossRegion.Altgard, 1110),
        new(2400608, "비전의 카루카", 111018, FieldBossRegion.Altgard, 1110),
        new(2400659, "흑암의 비슈베다", 111019, FieldBossRegion.Altgard, 1110),
        new(2400709, "예리한 쉬라크", 111020, FieldBossRegion.Altgard, 1110),
        new(2400800, "불멸의 가르투아", 111021, FieldBossRegion.Altgard, 1110),
        new(2400853, "군단장 라그타", 111022, FieldBossRegion.Altgard, 1110),
        new(2400854, "영혼 지배자 카샤파", 111023, FieldBossRegion.Altgard, 1110),
        new(2400855, "침묵의 타르탄", 111024, FieldBossRegion.Altgard, 1110),

        // ---- 엘테넨 (map 1011) ----
        // 2026-11-04 업데이트(엘테넨 2부)로 12종 → 17종. 모르헤임과 같이 클라 WorldMapFieldNamed 의 이 맵 ID 가 몹
        // 코드(2101xxx)에서 슬롯 코드(101101~101117)로 바뀌었다. 옛 몹 코드도 계속 받는다(MobCodeWireMaps).
        new(2101217, "응집된 베레놈", 101101, FieldBossRegion.Eltnen, 1011),
        new(2101218, "옛 두목 비고르", 101102, FieldBossRegion.Eltnen, 1011),
        new(2101257, "꺾인 날개 츠바인", 101103, FieldBossRegion.Eltnen, 1011),
        new(2101278, "탐욕의 이게티스", 101107, FieldBossRegion.Eltnen, 1011),
        new(2101279, "생명의 신수 수페르비아", 101106, FieldBossRegion.Eltnen, 1011),
        new(2101306, "썩은 뿌리 멜트림", 101108, FieldBossRegion.Eltnen, 1011),
        // 슬롯 101109 의 NPC 는 클라 표상 2101349(옛 와이어 코드)지만 정본은 같은 이름의 실보스 2101343 — WireAliases 참고.
        new(2101343, "니호그", 101109, FieldBossRegion.Eltnen, 1011),
        new(2101350, "최초의 실험체 크티마", 101110, FieldBossRegion.Eltnen, 1011),
        new(2101415, "세 개의 뿔 마이노", 101104, FieldBossRegion.Eltnen, 1011),
        new(2101416, "고통의 람푸스", 101105, FieldBossRegion.Eltnen, 1011),
        new(2101708, "최초의 라토하 아르히즈", 101111, FieldBossRegion.Eltnen, 1011),
        new(2101748, "신전 수호상 가르넥스", 101112, FieldBossRegion.Eltnen, 1011),
        new(2101749, "분열된 카푸트", 101113, FieldBossRegion.Eltnen, 1011),
        new(2101770, "엘테넨 특임관 파룸", 101114, FieldBossRegion.Eltnen, 1011),
        new(2101600, "3부대장 카르코티", 101115, FieldBossRegion.Eltnen, 1011),
        new(2101601, "부군단장 비바츠라", 101116, FieldBossRegion.Eltnen, 1011),
        new(2101602, "군단장 타르나", 101117, FieldBossRegion.Eltnen, 1011),

        // ---- 모르헤임 (map 1111) ----
        // 2026-11-04 업데이트(모르헤임 2부)로 12종 → 17종. 그때 클라 WorldMapFieldNamed 의 이 맵 ID 가 몹 코드
        // (2406xxx)에서 베르테론·알트가르드와 같은 슬롯 코드(맵id×100+순번 = 111101~111117)로 바뀌었다 — 그래서
        // 2부만이 아니라 1부 열두 줄도 슬롯 코드를 단다. 슬롯 → NPC 는 그 표의 FieldNamedName ↔ NpcData.Name 이 정본.
        // ⚠️ 업데이트 뒤 모르헤임 0x9101 실캡처는 아직 없다. 그래서 옛 몹 코드도 계속 받는다(MobCodeWireMaps).
        new(2406034, "경계의 방랑자 파르곤", 111101, FieldBossRegion.Morheim, 1111),
        new(2406035, "포식의 거수 발라크", 111102, FieldBossRegion.Morheim, 1111),
        new(2406071, "핏빛 눈보라 레눌프", 111103, FieldBossRegion.Morheim, 1111),
        new(2406093, "서리갑옷 하르칸", 111104, FieldBossRegion.Morheim, 1111),
        new(2406094, "푸른 눈물 글레이시아", 111105, FieldBossRegion.Morheim, 1111),
        new(2406129, "업화의 날개 피오스", 111106, FieldBossRegion.Morheim, 1111),
        new(2406131, "용암심장 바투", 111107, FieldBossRegion.Morheim, 1111),
        new(2406132, "정예 심문관 브란트", 111108, FieldBossRegion.Morheim, 1111),
        new(2406181, "미쳐버린 파수꾼 불라간", 111109, FieldBossRegion.Morheim, 1111),
        new(2406182, "화산 군주 그림니르", 111110, FieldBossRegion.Morheim, 1111),
        new(2406235, "형벌 집행관 거트리드", 111111, FieldBossRegion.Morheim, 1111),
        new(2406236, "집정관 히고스", 111112, FieldBossRegion.Morheim, 1111),
        new(2406276, "대전사 칸두카", 111113, FieldBossRegion.Morheim, 1111),
        new(2406277, "대치유사 자라키", 111114, FieldBossRegion.Morheim, 1111),
        new(2406990, "3부대장 미나사라", 111115, FieldBossRegion.Morheim, 1111),
        new(2406991, "부군단장 사르바카", 111116, FieldBossRegion.Morheim, 1111),
        new(2406992, "군단장 테이트라", 111117, FieldBossRegion.Morheim, 1111),

        // ---- 어비스 하층 (map 20) ----
        // 슬롯 → NPC 정본은 클라 WorldMapFieldNamed. 2026-11-11 패치(클라 125)로 이 맵 슬롯이 다시 매겨졌다:
        // 2003 = 둘째 감시자 카이라(BeritraD_01_003), 2004~2006 = 수호신장 나흐마 ×3(AbBoss_01_1~3), 옛 2006~2008
        // (집행자 셋)은 표에서 빠졌다. 그 전엔 나흐마가 2003~2005 였다. 옛 번호를 그대로 두면 2003(둘째 카이라, 서버가
        // 시각 0 으로 보냄)이 '나흐마'로 풀려 고정 스케줄 22:05 가 지어지고, 셋째 나흐마(2006)는 제거된 '집행자
        // 타마사'로 풀려 알림에서 빠진다 — 2026-11-26 실캡처에서 그대로 보였다.
        new(2600068, "정령왕 아그로", 2001, FieldBossRegion.Abyss, AbyssLowerMapId),
        new(2600089, "감시자 카이라", 2002, FieldBossRegion.Abyss, AbyssLowerMapId),
        // 클라 125(2026-11-11) 신설 — 감시자 카이라의 두 번째 개체. 2600089 와 이름이 같고 알림도 같은 것을
        // 쓴다(OwnAlarmCodes) — 타이머 알림·피커에서 빠지므로 이 슬롯은 "나흐마로 오인되지 않게" 하는 역할이다.
        new(2600099, "감시자 카이라", 2003, FieldBossRegion.Abyss, AbyssLowerMapId),
        new(2600084, "수호신장 나흐마", 2004, FieldBossRegion.Abyss, AbyssLowerMapId),
        new(2600093, "수호신장 나흐마", 2005, FieldBossRegion.Abyss, AbyssLowerMapId),
        new(2600094, "수호신장 나흐마", 2006, FieldBossRegion.Abyss, AbyssLowerMapId),
        // 게임에서 제거된 집행자 셋(RemovedFromGameCodes). 슬롯이 없어졌으니 와이어 코드도 없다(0 = 몹 코드, 이
        // 맵 표에 올 일이 없는 값). 옛 2006 을 남겨 두면 지금의 셋째 나흐마를 가로챈다.
        new(2600096, "집행자 타마사", 0, FieldBossRegion.Abyss, AbyssLowerMapId),
        new(2600097, "집행자 아그로", 0, FieldBossRegion.Abyss, AbyssLowerMapId),
        new(2600098, "집행자 카이라", 0, FieldBossRegion.Abyss, AbyssLowerMapId),

        // ---- 어비스 중층 (map 22) ----
        // 슬롯 → NPC 는 클라 WorldMapFieldNamed(ID = 0x9101 와이어 슬롯) + NpcData 가 정본이다. 2026-10-07 까지
        // 이 다섯 줄은 2201→2600150, 2202→2600520, 2203→2600521, 2204→2600156 으로 잘못 짝지어져 2202/2203/2204
        // 알림이 다른 보스 이름을 말했다(2600150/2600156 은 M_AR2 — 이 맵의 NPC 가 아니다). 옛 코드로 저장된
        // 알림 제외 설정은 App.Core FieldBossCodeMigration 이 옮긴다.
        new(2600479, "분노한 수호신장 나흐마", 2201, FieldBossRegion.Abyss, AbyssMiddleMapId),
        new(2600480, "분노한 수호신장 나흐마", 2202, FieldBossRegion.Abyss, AbyssMiddleMapId),
        new(2600520, "처형관 드라모스", 2203, FieldBossRegion.Abyss, AbyssMiddleMapId),
        new(2600521, "반역자 듀칼", 2204, FieldBossRegion.Abyss, AbyssMiddleMapId),
        new(2600522, "파멸자 마라카", 2205, FieldBossRegion.Abyss, AbyssMiddleMapId),
    };

    /// <summary>혼돈의 에레슈란타 하층.</summary>
    public const int AbyssLowerMapId = 20;

    /// <summary>혼돈의 에레슈란타 중층.</summary>
    public const int AbyssMiddleMapId = 22;

    /// <summary>감시자 카이라 (어비스 하층). The server sends a ZEROED timestamp for this one boss in every
    /// capture, so it has no respawn time to remind against. It therefore gets its own clock-based reminder
    /// and is kept out of the boss picker and the timer-driven alarm — see <c>KairaAlarm</c>.
    /// <para>2026-09-02 패치로 <b>정해진 시각에 100% 확정 출현</b>이 됐다(시각은 <c>KairaAlarm.Spawners</c> 가
    /// 정본이니 여기에 다시 적지 마라 — 2026-11-11 에 4시간마다에서 12시간마다로 바뀌었다).
    /// 종전 이름은 <c>HourlySpawnCode</c> 였는데, 그 이름이 남아 있으면 '매시 정각'이라는 죽은 전제를 계속
    /// 퍼뜨린다 — 이 저장소는 "주석으로만 두면 회귀한다"가 명문 규칙이라 이름 쪽을 고쳤다.</para>
    /// <para>⚠️ 그렇다고 <c>FieldBossFixedSchedule</c> 표에 넣지 마라. 넣는 순간
    /// <c>FieldBossTimerParser</c> 의 폴백이 <b>서버가 명시적으로 0으로 보낸 보스에 미터가 타이머를 지어내고</b>,
    /// 그게 서버 사실인 척 흘러간다. 게다가 그 알림은 그 지역에 있을 때만 울려서 "어디에 있든 울린다"와도
    /// 충돌한다.</para></summary>
    public const int ScheduledSpawnCode = 2600089;

    /// <summary>감시자 카이라의 두 번째 개체 (클라 125, 2026-11-11). 같은 어비스 하층에 같은 이름으로 서고,
    /// 클라 <c>PeriodSpawn</c> 표가 둘 다 시계 주기 출현(<c>FieldBoss_AR1_CycleBoss_01</c>/<c>_02</c>)으로 적는다.
    /// 그래서 리젠 타이머 알림이 아니라 <see cref="ScheduledSpawnCode"/> 와 <b>같은 전용 알림</b>에 묶는다 —
    /// 발화가 이름으로 만들어지므로("감시자 카이라, N분 뒤 출현합니다") 이미 구워 둔 클립이 그대로 쓰인다.
    /// <para>⚠️ 일반 행으로 두면 "감시자 카이라, N분 뒤 리젠" 을 말하게 되는데 그 클립은 은퇴시킨 것이라
    /// (<c>Assets/voice-retired</c>) 팩에 없다.</para></summary>
    public const int ScheduledSpawnTwinCode = 2600099;

    private static readonly HashSet<int> OwnAlarmCodes = [ScheduledSpawnCode, ScheduledSpawnTwinCode];

    /// <summary>True when this boss is driven by its own alarm instead of the shared respawn-timer one.</summary>
    public static bool HasOwnAlarm(int code) => OwnAlarmCodes.Contains(code);

    /// <summary>아티팩트 점령전에 이어 나오던 보스 6종 — 2026-11-11 패치로 <b>게임에서 제거됐다</b>(패치 공지
    /// "스케줄 부담 완화를 위해 아티팩트 점령전에 이어서 등장하던 다음 보스 몬스터가 제거됩니다": 하층 집행자
    /// 카이라·아그로·타마사, 중층 처형관 드라모스·반역자 듀칼·파멸자 마라카). 클라 125 도 같다 — <c>PeriodSpawn</c>
    /// 1018~1020·1153~1155 행과 두 맵의 스포너가 함께 사라졌다.
    /// <para>행은 지우지 않는다: 저장된 옛 전투·알림 설정이 이 코드를 이름으로 풀어야 하고, 군중전 스코프
    /// (<see cref="IsAbyss"/>)도 이 표를 쓴다. 대신 피커에 줄을 만들지 않고 알림도 울리지 않는다 — 안 나오는
    /// 보스를 "N분 뒤 리젠"이라고 부르는 게 이 표가 막아야 할 일이다.</para></summary>
    private static readonly HashSet<int> RemovedFromGameCodes =
        [2600096, 2600097, 2600098, 2600520, 2600521, 2600522];

    /// <summary>True for a boss the game no longer spawns (<see cref="RemovedFromGameCodes"/>) — no picker row,
    /// no alarm.</summary>
    public static bool IsRemovedFromGame(int code) => RemovedFromGameCodes.Contains(code);

    /// <summary>수호신장 나흐마 묶음의 번호(<see cref="AlarmGroup"/>).</summary>
    public const int NahmaAlarmGroup = 1;

    /// <summary>수호신장 나흐마(하층 ×3)와 분노한 수호신장 나흐마(중층 ×2) — 같은 시각에 여러 슬롯으로 한꺼번에 뜬다.
    /// <para>코드를 적지 않고 <b>이름에서</b> 뽑는다. 이 슬롯들은 패치마다 번호가 다시 매겨졌고(2026-10-07·11-11),
    /// 손으로 적은 목록은 그때마다 한 줄씩 어긋난다.</para></summary>
    private static readonly HashSet<int> NahmaCodes =
        Bosses.Where(b => b.Name.EndsWith("수호신장 나흐마", StringComparison.Ordinal)).Select(b => b.Code).ToHashSet();

    /// <summary>
    /// 리젠 알림을 <b>한 번으로 묶는</b> 보스 묶음의 번호, 묶음이 없으면 0.
    /// <para>나흐마는 하층에 셋, 중층에 둘이 같은 시각에 뜬다. 피커에는 슬롯마다 줄이 있어 여러 개를 켤 수 있는데,
    /// 켠 만큼 알림이 같은 순간에 겹쳐 울렸다(오너 제보 2026-12-30). 한 번의 출현은 알림도 한 번이다 —
    /// 접는 일은 App.Core <c>FieldBossAlarmLedger</c> 가 한다.</para>
    /// </summary>
    public static int AlarmGroup(int code) => NahmaCodes.Contains(code) ? NahmaAlarmGroup : 0;

    /// <summary>표에 적힌 순서(= 피커에 보이는 순서). 모르는 코드는 맨 뒤.</summary>
    public static int DisplayOrder(int code)
    {
        int index = Array.FindIndex(Bosses, b => b.Code == code);
        return index >= 0 ? index : int.MaxValue;
    }

    /// <summary>Wire codes the boss table does not list directly, kept so a record that still carries the old
    /// value resolves. 2101349는 옛 표가 쓰던 "맹목적인 니호그" 코드인데 현행 데이터마인엔 보스가 아니고,
    /// 같은 이름의 실보스는 2101343이라 그쪽을 정본으로 삼되 옛 코드도 받아 준다.</summary>
    private static readonly Dictionary<int, int> WireAliases = new() { [2101349] = 2101343 };

    /// <summary>Maps whose 0x9101 records used to carry the mob code and now carry a slot code. The mob code is
    /// still accepted alongside the slot code. 엘테넨(1011)·모르헤임(1111)은 2026-11-04 업데이트 전 실캡처가 몹 코드를 실었고
    /// (회귀 픽스처 <c>RealMorheimBody</c>), 업데이트 뒤 클라 표는 슬롯 코드로 바뀌었다. 클라 표 ID = 와이어 값은
    /// 다른 지역에서 실측된 규칙이지만 이 두 맵의 업데이트 뒤 캡처로는 아직 확인하지 못했다. 둘 다 받아 두면 어느 쪽이어도
    /// 알림이 끊기지 않는다(두 값은 범위가 겹치지 않는다). 실캡처로 슬롯 코드가 확인되면 이 집합에서 빼도 된다.</summary>
    private static readonly HashSet<int> MobCodeWireMaps = [1011, 1111];

    private static readonly Dictionary<int, FieldBossInfo> ByCode =
        Bosses.ToDictionary(b => b.Code);

    private static readonly Dictionary<int, int> BossByWireCode = BuildWireIndex();

    private static readonly Dictionary<int, FieldBossRegion> RegionByMap =
        Bosses.GroupBy(b => b.MapId).ToDictionary(g => g.Key, g => g.First().Region);

    private static Dictionary<int, int> BuildWireIndex()
    {
        var index = new Dictionary<int, int>(Bosses.Length + WireAliases.Count);
        foreach (FieldBossInfo b in Bosses)
        {
            index[b.WireCode] = b.Code;
            if (MobCodeWireMaps.Contains(b.MapId))
            {
                index.TryAdd(b.Code, b.Code);
            }
        }

        foreach ((int wire, int code) in WireAliases)
        {
            index[wire] = code;
        }

        return index;
    }

    /// <summary>Display name for a boss code, or a generic "필드보스" label with the code when unknown.</summary>
    public static string Name(int code)
        => ByCode.TryGetValue(code, out FieldBossInfo b) ? b.Name : $"필드보스 {code.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>True when the code is a known field boss.</summary>
    public static bool IsKnown(int code) => ByCode.ContainsKey(code);

    /// <summary>Every known boss in catalog (= display) order.</summary>
    public static IReadOnlyList<FieldBossInfo> All() => Bosses;

    /// <summary>The bosses of one region, in catalog order.</summary>
    public static IReadOnlyList<FieldBossInfo> InRegion(FieldBossRegion region)
        => Bosses.Where(b => b.Region == region).ToList();

    /// <summary>The region a boss belongs to, or null when the code is unknown.</summary>
    public static FieldBossRegion? Region(int code)
        => ByCode.TryGetValue(code, out FieldBossInfo b) ? b.Region : null;

    /// <summary>True when the code is an 어비스 필드보스 (이 표의 <see cref="FieldBossRegion.Abyss"/> 행).
    /// <para>군중전 전용 규칙(스폰 HP·HP 상한 1e12·사라진 보스 규칙)의 <b>유일한</b> 스코프 판정이다.
    /// ⚠️ 몹 코드 접두(2600xxx)로 대신하지 마라 — 같은 대역에 비보스·기믹이 섞여 있고, 표에 없는 코드는
    /// 지금 동작을 그대로 지켜야 한다.</para></summary>
    public static bool IsAbyss(int code) => Region(code) == FieldBossRegion.Abyss;

    /// <summary>Korean label for a region tab.</summary>
    public static string RegionName(FieldBossRegion region) => region switch
    {
        FieldBossRegion.Verteron => "베르테론",
        FieldBossRegion.Altgard => "알트가르드",
        FieldBossRegion.Eltnen => "엘테넨",
        FieldBossRegion.Morheim => "모르헤임",
        FieldBossRegion.Abyss => "어비스",
        _ => "기타",
    };

    /// <summary>The regions in tab order.</summary>
    public static IReadOnlyList<FieldBossRegion> Regions { get; } = new[]
    {
        FieldBossRegion.Verteron, FieldBossRegion.Altgard, FieldBossRegion.Eltnen,
        FieldBossRegion.Morheim, FieldBossRegion.Abyss,
    };

    /// <summary>Maps a value carried by a 0x9101 record to the boss code it stands for.</summary>
    public static bool TryResolveWireCode(int wireCode, out int bossCode)
        => BossByWireCode.TryGetValue(wireCode, out bossCode);

    /// <summary>As <see cref="TryResolveWireCode(int,out int)"/> but only accepts a boss that lives on
    /// <paramref name="mapId"/> — the broadcast is map-scoped, so this rejects coincidental matches.</summary>
    public static bool TryResolveWireCode(int wireCode, int mapId, out int bossCode)
    {
        bossCode = 0;
        return BossByWireCode.TryGetValue(wireCode, out int code)
            && ByCode.TryGetValue(code, out FieldBossInfo b)
            && b.MapId == mapId
            && (bossCode = code) != 0;
    }

    /// <summary>The region a world-map id belongs to (1010 베르테론 / 1011 엘테넨 / 1110 알트가르드 /
    /// 1111 모르헤임 / 20·22 어비스). Verified against a real capture for 모르헤임.</summary>
    public static bool TryResolveRegionForMap(int mapId, out FieldBossRegion region)
        => RegionByMap.TryGetValue(mapId, out region);

    /// <summary>True when the map id is one this catalog knows.</summary>
    public static bool IsKnownMap(int mapId) => RegionByMap.ContainsKey(mapId);
}
