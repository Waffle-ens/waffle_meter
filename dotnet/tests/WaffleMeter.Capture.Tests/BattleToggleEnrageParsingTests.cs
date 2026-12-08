using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.Capture.Tests;

/// <summary>
/// 0x8D21 교전 토글의 광폭화 꼬리.
/// <code>
/// [entity varint][flags u8][toggle u8][flags&amp;1 → 광폭화 시각 I64 LE(서버축 epoch ms)]
/// </code>
/// <para>파서는 flags 를 varint 로 건너뛰고 toggle 만 읽어, 꼬리의 I64 를 버리고 있었다. 이 테스트들은 두 가지를
/// 고정한다: (1) 꼬리가 없는 프레임은 종전과 <b>똑같이</b> 전투를 열고 닫는다, (2) 꼬리는 모양이 정확히 맞을 때만
/// 읽고 서버 시계(0x3600) 오프셋으로 로컬 시각축에 옮긴다.</para>
/// </summary>
public sealed class BattleToggleEnrageParsingTests
{
    private const int BossCode = 2300154;
    private const int Boss = 16497;          // varint F1 80 01

    /// <summary>에폭 하한(2020-01-01) 위.</summary>
    private const long T = 1_789_900_000_000L;

    /// <summary>실측 오프셋(서버 − 로컬)은 세션 중앙값 0.99~4.36초다.</summary>
    private const long ClockOffsetMs = 1000;

    private sealed class RecordingData : ICaptureGameData
    {
        public bool MobRegistered = true;
        public readonly List<string> Calls = [];
        public readonly List<(int Entity, long EnrageAt, long ArrivedAt)> Enrages = [];

        public Mob? GetMob(int code) => code == BossCode ? new Mob(BossCode, "보스", Boss: true) : null;
        public int? GetMobId(int instanceId) => MobRegistered && instanceId == Boss ? BossCode : null;
        public void SaveMobId(int instanceId, int mobCode) { }
        public bool SkillExists(long code) => false;
        public long CurrentEpoch() => 0;
        public void SaveDamage(ParsedDamagePacket pdp, long epoch) { }
        public void StartBattle(int target) => Calls.Add($"start:{target}");
        public void EndBattle(int target) => Calls.Add($"end:{target}");
        public void RememberUnresolvedBattleStart(int mobId) => Calls.Add($"unresolved:{mobId}");
        public void SaveBossEnrageAt(int entityId, long enrageAtMs, long arrivedAt) => Enrages.Add((entityId, enrageAtMs, arrivedAt));
        public void ClearBossEnrage(int entityId) => Calls.Add($"clear:{entityId}");
        public void SaveNickname(int uid, string nickname, bool isExecutor, int server, int jobByte) { }
        public void SaveUserPower(int uid, int power) { }
        public void SaveSummon(int summonId, int ownerId) { }
        public void SaveMobHp(int instanceId, long hp) { }
        public void SaveUseBuff(int uid, int skillCode, long buffStart, long buffEnd, long duration, int actorId) { }
        public void RequestOfficialCharacterLookup(int uid) { }
        public void SavePartyRoster(IReadOnlyList<(string Nickname, int Server, int Slot)> members) { }
        public void SaveAetherStatus(int baseVal, int bonus) { }
        public void SaveShugoKey(int baseVal, int bonus) { }
        public void SaveFieldBossTimers(IReadOnlyList<(int Code, long TargetMs)> timers) { }
    }

    private static void WriteVarInt(List<byte> to, int value)
    {
        uint v = (uint)value;
        while (v >= 0x80)
        {
            to.Add((byte)(v | 0x80));
            v >>= 7;
        }

        to.Add((byte)v);
    }

    private static void WriteU64(List<byte> to, long value)
    {
        for (int i = 0; i < 8; i++)
        {
            to.Add((byte)((value >> (8 * i)) & 0xFF));
        }
    }

    private static byte[] Frame(List<byte> body)
    {
        var frame = new List<byte>();
        // 와이어 규칙(StreamAssembler): 실제 길이 = 값 + 길이바이트 수 − 4. 몸통이 짧아 길이바이트가 1이므로 값 = 몸통 + 4.
        // 실캡처 0x8D21 꼬리 프레임(엔티티 3바이트)이 0x13 으로 오는 것과 같은 규칙이다.
        WriteVarInt(frame, body.Count + 4);
        frame.AddRange(body);
        return frame.ToArray();
    }

    private static byte[] Toggle(int entity, byte flags, byte toggle, long? enrageAt = null, params byte[] trailing)
    {
        var body = new List<byte> { 0x21, 0x8D };
        WriteVarInt(body, entity);
        body.Add(flags);
        body.Add(toggle);
        if (enrageAt is { } at)
        {
            WriteU64(body, at);
        }

        body.AddRange(trailing);
        return Frame(body);
    }

    private static byte[] ServerClock(long serverNowMs)
    {
        var body = new List<byte> { 0x00, 0x36 };
        WriteU64(body, serverNowMs);
        return Frame(body);
    }

    private static RecordingData Feed(RecordingData data, params (byte[] Frame, long ArrivedAt)[] frames)
    {
        var processor = new StreamProcessor(NullStreamProcessorSink.Instance, data);
        foreach ((byte[] frame, long arrivedAt) in frames)
        {
            processor.OnPacketReceived(frame, arrivedAt);
        }

        return data;
    }

    private static RecordingData Feed(params (byte[] Frame, long ArrivedAt)[] frames) => Feed(new RecordingData(), frames);

    // ---- 꼬리 없는 프레임: 종전 그대로 ----

    [Fact]
    public void Golden_start_frame_without_the_enrage_flag_opens_the_battle_and_stores_nothing()
    {
        // len=0x0B | 21 8D | entity F1 80 01 (16497) | flags 00 | toggle 01
        byte[] golden = [0x0B, 0x21, 0x8D, 0xF1, 0x80, 0x01, 0x00, 0x01];
        Assert.Equal(golden, Toggle(Boss, 0x00, 0x01)); // 조립 헬퍼가 실측 모양과 같다

        RecordingData data = Feed((golden, T));

        Assert.Equal(["start:16497"], data.Calls);
        Assert.Empty(data.Enrages);
    }

    [Fact]
    public void Golden_end_frame_closes_the_battle_and_drops_the_enrage_time()
    {
        byte[] golden = [0x0B, 0x21, 0x8D, 0xF1, 0x80, 0x01, 0x00, 0x00];

        RecordingData data = Feed((golden, T));

        Assert.Equal(["clear:16497", "end:16497"], data.Calls);
        Assert.Empty(data.Enrages);
    }

    // ---- 꼬리 있는 프레임 ----

    [Fact]
    public void Golden_start_frame_with_the_enrage_flag_opens_the_battle_the_same_way_and_stores_the_time()
    {
        // len=0x13 | 21 8D | F1 80 01 | flags 01 | toggle 01 | I64 LE 1,789,900,300,000 (도착 + 5분)
        byte[] golden =
        [
            0x13, 0x21, 0x8D, 0xF1, 0x80, 0x01, 0x01, 0x01,
            0xE0, 0x1E, 0x5F, 0xBE, 0xA0, 0x01, 0x00, 0x00,
        ];
        Assert.Equal(golden, Toggle(Boss, 0x01, 0x01, T + 300_000));

        RecordingData data = Feed((golden, T));

        Assert.Equal(["start:16497"], data.Calls); // 전투 경로는 꼬리 없는 프레임과 똑같다
        // 0x3600 을 아직 못 봤으면 원값 그대로(오차 = 오프셋뿐).
        Assert.Equal([(Boss, T + 300_000, T)], data.Enrages);
    }

    [Fact]
    public void The_enrage_time_is_moved_onto_the_local_clock_with_the_server_offset()
    {
        // 서버가 로컬보다 1초 빠르다: 서버축 T+1000 = 로컬 T. 광폭화 서버축 T+301000 → 로컬 T+300000.
        RecordingData data = Feed(
            (ServerClock(T + ClockOffsetMs), T),
            (Toggle(Boss, 0x01, 0x01, T + ClockOffsetMs + 300_000), T + 50));

        Assert.Equal([(Boss, T + 300_000, T + 50)], data.Enrages);
    }

    [Fact]
    public void An_unresolved_boss_still_keeps_its_enrage_time_for_the_retro_promotion()
    {
        var data = new RecordingData { MobRegistered = false };
        Feed(data, (Toggle(Boss, 0x01, 0x01, T + 300_000), T));

        Assert.Equal(["unresolved:16497"], data.Calls);
        Assert.Equal([(Boss, T + 300_000, T)], data.Enrages);
    }

    // ---- fail-closed ----

    [Fact]
    public void Unknown_flag_bits_are_not_read_as_an_enrage_time()
    {
        RecordingData data = Feed((Toggle(Boss, 0x03, 0x01, T + 300_000), T));

        Assert.Equal(["start:16497"], data.Calls);
        Assert.Empty(data.Enrages);
    }

    [Fact]
    public void A_tail_that_does_not_end_the_frame_exactly_is_ignored()
    {
        RecordingData longer = Feed((Toggle(Boss, 0x01, 0x01, T + 300_000, 0x00), T));
        Assert.Empty(longer.Enrages);
        Assert.Equal(["start:16497"], longer.Calls);

        byte[] shorter = Toggle(Boss, 0x01, 0x01, T + 300_000);
        RecordingData cut = Feed((shorter[..^1], T)); // 7바이트만
        Assert.Empty(cut.Enrages);
        Assert.Equal(["start:16497"], cut.Calls);
    }

    [Fact]
    public void The_flag_without_a_tail_still_opens_the_battle()
    {
        RecordingData data = Feed((Toggle(Boss, 0x01, 0x01), T));

        Assert.Equal(["start:16497"], data.Calls);
        Assert.Empty(data.Enrages);
    }

    [Fact]
    public void Implausible_enrage_times_are_rejected()
    {
        Assert.Empty(Feed((Toggle(Boss, 0x01, 0x01, T - 1), T)).Enrages);                     // 이미 지남
        Assert.Empty(Feed((Toggle(Boss, 0x01, 0x01, T), T)).Enrages);                         // 0초
        Assert.Empty(Feed((Toggle(Boss, 0x01, 0x01, T + 2 * 3_600_000L + 1), T)).Enrages);    // 2시간 초과
        Assert.Empty(Feed((Toggle(Boss, 0x01, 0x01, 12345), T)).Enrages);                     // 에폭이 아님
        Assert.Single(Feed((Toggle(Boss, 0x01, 0x01, T + 2 * 3_600_000L), T)).Enrages);       // 상한 경계는 받는다
    }
}
