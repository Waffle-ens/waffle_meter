using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.Capture.Tests;

/// <summary>
/// 보스 무적 어보노멀(<see cref="BossImmunityCatalog"/>)이 코드 대역 게이트에 버려지지 않고 무적 장부로만 간다는 계약.
/// <para>다섯 코드 모두 대역 밖이라 종전에는 버프 저장소에 닿기 전에 사라졌다. 이 가로채기는 버프 저장소로는
/// 보내지 않는다 — 보내면 보스 디버프 표에 「무적」 행이 생기고 업로드 값이 움직인다.</para>
/// </summary>
public sealed class BossImmunityParsingTests
{
    private const long ClockOffsetMs = 1000;
    private const long T = 1_789_900_000_000L;
    private const int Boss = 100;
    private const int Actor = 100;
    private const int Slot = 5;

    private sealed class RecordingData : ICaptureGameData
    {
        public readonly List<(int Entity, int Slot, int Code, long At, long Limit)> Immunity = [];
        public readonly List<int> Buffs = [];

        public void SaveBossImmunity(int entityId, int slot, int skillCode, long arrivedAt, long limitAt) =>
            Immunity.Add((entityId, slot, skillCode, arrivedAt, limitAt));

        public void SaveUseBuff(int uid, int skillCode, long buffStart, long buffEnd, long duration, int actorId) =>
            Buffs.Add(skillCode);

        public Mob? GetMob(int code) => null;
        public int? GetMobId(int instanceId) => null;
        public void SaveMobId(int instanceId, int mobCode) { }
        public bool SkillExists(long code) => false;
        public long CurrentEpoch() => 0;
        public void SaveDamage(ParsedDamagePacket pdp, long epoch) { }
        public void StartBattle(int target) { }
        public void EndBattle(int target) { }
        public void SaveNickname(int uid, string nickname, bool isExecutor, int server, int jobByte) { }
        public void SaveUserPower(int uid, int power) { }
        public void SaveSummon(int summonId, int ownerId) { }
        public void SaveMobHp(int instanceId, long hp) { }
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

    private static void WriteLe(List<byte> to, long value, int bytes)
    {
        for (int i = 0; i < bytes; i++)
        {
            to.Add((byte)((value >> (8 * i)) & 0xFF));
        }
    }

    private static byte[] Frame(List<byte> body)
    {
        var frame = new List<byte>();
        WriteVarInt(frame, body.Count + 3);
        frame.AddRange(body);
        return frame.ToArray();
    }

    private static byte[] ServerClock(long serverNowMs)
    {
        var body = new List<byte> { 0x00, 0x36 };
        WriteLe(body, serverNowMs, 8);
        return Frame(body);
    }

    /// <summary>0x382A / 0x382B — <c>BuffExpiryServerAnchorTests</c> 와 같은 레이아웃.</summary>
    private static byte[] Buff(bool refresh, int skillCode, long durationMs, long serverExpiryMs)
    {
        var body = new List<byte> { refresh ? (byte)0x2B : (byte)0x2A, 0x38 };
        WriteVarInt(body, Boss);
        body.Add(0x11);
        if (!refresh)
        {
            body.Add(0x01);
        }

        WriteVarInt(body, Slot);
        WriteLe(body, skillCode, 4);
        WriteLe(body, durationMs, 4);
        WriteLe(body, 0, 4);
        WriteLe(body, serverExpiryMs, 8);
        WriteVarInt(body, Actor);
        return Frame(body);
    }

    private static RecordingData Feed(params (byte[] Frame, long ArrivedAt)[] frames)
    {
        var data = new RecordingData();
        var processor = new StreamProcessor(NullStreamProcessorSink.Instance, data);
        foreach ((byte[] frame, long arrivedAt) in frames)
        {
            processor.OnPacketReceived(frame, arrivedAt);
        }

        return data;
    }

    [Theory]
    [InlineData(483)]
    [InlineData(599)]
    [InlineData(12_000_401)]
    [InlineData(18_011_901)]
    [InlineData(18_018_924)]
    public void Each_immunity_code_reaches_the_immunity_ledger_and_not_the_buff_store(int code)
    {
        RecordingData data = Feed((Buff(refresh: false, code, durationMs: 8000, serverExpiryMs: 0), T));

        (int entity, int slot, int recorded, long at, long limit) = Assert.Single(data.Immunity);
        Assert.Equal(Boss, entity);
        Assert.Equal(Slot, slot);
        Assert.Equal(code, recorded);
        Assert.Equal(T, at);
        Assert.Equal(T + 8000, limit);
        Assert.Empty(data.Buffs);
    }

    [Fact]
    public void A_refresh_takes_its_limit_from_the_server_expiry()
    {
        RecordingData data = Feed(
            (ServerClock(T + ClockOffsetMs), T),
            (Buff(refresh: true, 599, durationMs: 10_000, serverExpiryMs: T + 9000), T + 5000));

        (int _, int _, int _, long _, long limit) = Assert.Single(data.Immunity);
        Assert.Equal(T + 8000, limit); // 서버 만료 − 오프셋
    }

    [Fact]
    public void An_indefinite_immunity_has_no_limit()
    {
        RecordingData data = Feed((Buff(refresh: false, 599, durationMs: 4294967295L, serverExpiryMs: 0), T));

        (int _, int _, int _, long _, long limit) = Assert.Single(data.Immunity);
        Assert.Equal(0, limit);
    }

    [Fact]
    public void A_neighbouring_non_immunity_code_is_not_intercepted()
    {
        RecordingData data = Feed((Buff(refresh: false, 600, durationMs: 8000, serverExpiryMs: 0), T));

        Assert.Empty(data.Immunity);
    }
}
