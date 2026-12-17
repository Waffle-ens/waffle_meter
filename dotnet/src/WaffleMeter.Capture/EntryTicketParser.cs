namespace WaffleMeter.Capture;

/// <summary>The entry/clear counters the 컨텐츠 관리 panel shows beside 오드. Each is one row of the client's
/// <c>ContentsTicket</c> table, identified on the wire by that row's ID.</summary>
public enum EntryTicketKind
{
    /// <summary>[악몽] 악몽 도전 횟수 — <c>Contents_Ticket_BossChallenge</c>, ID <b>4</b>. Per character.</summary>
    Nightmare = 0,

    /// <summary>각성전 입장 횟수 — <c>Contents_Ticket_Awaken</c>, ID <b>80000001</b>. The client table says
    /// <c>OwnerType::Server</c>: shared by an account's characters on one server, like the 슈고 열쇠.</summary>
    Awakening = 1,

    /// <summary>[초월] 최종 보스 처치 횟수 — <c>Contents_Ticket_Party_Dungeon_Grade</c>, ID <b>60000012</b>
    /// (에라쿠스 유적). Per character.</summary>
    Eracus = 2,

    /// <summary>하층 심연의 열쇠 — currency ID <b>208</b>. Opens one 심연의 상자 in 혼돈의 에레슈란타 하층's 어비스 회랑
    /// (2026-12-16 patch: the corridor's 130-second clock was replaced by keys). Per character, granted at the end of
    /// 점령전 — 2 per artifact our side holds, 1 per artifact the other side holds — and deleted at the next 점령전.
    /// Measured 2026-12-17: 6 → 0 one per box inside map 504013, each step a 0x610C delta (reason 3).</summary>
    AbyssLowerKey = 3,

    /// <summary>중층 심연의 열쇠 — currency ID <b>209</b>, the 중층 corridor's key (map 504014). Same rules as
    /// <see cref="AbyssLowerKey"/>.</summary>
    AbyssMiddleKey = 4,
}

/// <summary>One counter as the server stated it. Both pools are authoritative: a pool the record leaves out is
/// ZERO, never "unchanged" (the field mask omits an empty pool).</summary>
public readonly record struct EntryTicketReading(EntryTicketKind Kind, int Base, int Bonus)
{
    public int Total => Base + Bonus;
}

/// <summary>
/// Decodes the 악몽 / 각성전 / 에라쿠스 유적 counters and the two 심연의 열쇠 carried in the SAME 0x610B/0x610C resource family as 오드,
/// 슈고 열쇠, the weekly 성역 counters and the 어비스 회랑 clocks: <c>[u8 fieldMask][u32-LE ticketId][fields…]</c>
/// with <c>0x01</c>/<c>0x02</c> = fixed u64, <c>0x04</c> = base count (varint), <c>0x08</c> = bonus count (varint).
///
/// <para><b>Walk only — never a byte scan.</b> The 악몽 id is <c>4</c>, i.e. the needle <c>04 00 00 00</c>, which
/// occurs all over every snapshot (it is half the padding of the u64 fields). A scan would invent counts from
/// whatever followed it. So this parser accepts a frame only when it walks the record list from the first body
/// byte to the LAST byte exactly (the gate <see cref="AbyssCorridorParser"/> measured on the corpus: every
/// snapshot walks to its declared count and ends precisely on the last byte), and returns -1 — nothing at all,
/// not even a zero — for any frame that does not. There is deliberately no fallback.</para>
///
/// <para><b>Mask 0x00 inside a clean walk = 0.</b> Spending the last entry arrives as a record with no fields.
/// Only a proven walk can tell that from noise, which is the second reason there is no scan.</para>
///
/// <para>A duplicate id inside one snapshot rejects the whole frame — a resource list names each ticket once, so
/// a second copy means the frame is not the list we think it is.</para>
///
/// <para><b>⚠️ Live-unverified.</b> Every capture this repo still has predates these tickets' current form (the
/// local corpus was lost 2026-09-28), so the id → counter mapping comes from the client table
/// (<c>ContentsTicket</c> 2026-12-02: names, owner type, recharge rows) and the record layout from the four
/// sibling parsers. The walk gate is what makes that safe: a wrong guess reads nothing rather than garbage.</para>
///
/// Pure and allocation-free; the caller gates it behind the resource opcode. It shares nothing with the 오드
/// parser, so a frame this rejects cannot disturb the 오드 reading taken from the same packet.
/// </summary>
public static class EntryTicketParser
{
    public const uint NightmareId = 4;
    public const uint AwakeningId = 80_000_001;
    public const uint EracusId = 60_000_012;
    public const uint AbyssLowerKeyId = 208;
    public const uint AbyssMiddleKeyId = 209;

    /// <summary>How many readings one frame can yield — one per kind.</summary>
    public const int MaxReadings = 5;

    /// <summary>Sanity bound on one pool. The client caps are far lower (악몽 base 14 / bonus 30, 각성전 9 / 30,
    /// 에라쿠스 5 / 5); the walk already proved the frame's shape, so this only has to reject a value no counter
    /// could hold, while surviving the game raising a cap in a patch (각성전 went 3 → 9 on 2026-11-11).</summary>
    public const int MaxPool = 99;

    public static uint CurrencyId(EntryTicketKind kind) => kind switch
    {
        EntryTicketKind.Nightmare => NightmareId,
        EntryTicketKind.Awakening => AwakeningId,
        EntryTicketKind.Eracus => EracusId,
        EntryTicketKind.AbyssLowerKey => AbyssLowerKeyId,
        EntryTicketKind.AbyssMiddleKey => AbyssMiddleKeyId,
        _ => 0,
    };

    private static EntryTicketKind? KindOf(uint id) => id switch
    {
        NightmareId => EntryTicketKind.Nightmare,
        AwakeningId => EntryTicketKind.Awakening,
        EracusId => EntryTicketKind.Eracus,
        AbyssLowerKeyId => EntryTicketKind.AbyssLowerKey,
        AbyssMiddleKeyId => EntryTicketKind.AbyssMiddleKey,
        _ => null,
    };

    /// <summary>Decode every tracked counter in one 0x610B snapshot (<paramref name="fromSnapshot"/>) or 0x610C
    /// change notice.</summary>
    /// <param name="packet">The reassembled packet.</param>
    /// <param name="bodyStart">First byte after the opcode.</param>
    /// <param name="fromSnapshot">True for 0x610B (<c>[varint count][record × count]</c>), false for 0x610C
    /// (<c>[u8 optMask ≤ 1][record][u8 reason][u32 when optMask &amp; 1]</c>).</param>
    /// <param name="into">Receives the readings; must hold <see cref="MaxReadings"/>.</param>
    /// <returns>How many readings were written (0 = the frame walked but carries none of ours), or -1 when the
    /// frame does not walk cleanly.</returns>
    public static int TryParse(byte[] packet, int bodyStart, bool fromSnapshot, Span<EntryTicketReading> into)
    {
        if (packet is null || bodyStart < 0 || bodyStart >= packet.Length || into.Length < MaxReadings)
        {
            return -1;
        }

        int offset;
        int records;
        int tail;
        if (fromSnapshot)
        {
            VarIntOutput count = PacketPrimitives.ReadVarInt(packet, bodyStart);
            if (count.Length <= 0 || count.Value <= 0 || count.Value > 4096)
            {
                return -1;
            }

            offset = bodyStart + count.Length;
            records = count.Value;
            tail = 0;
        }
        else
        {
            byte optMask = packet[bodyStart];
            if (optMask > 0x01)
            {
                return -1;
            }

            offset = bodyStart + 1;
            records = 1;
            tail = 1 + ((optMask & 0x01) == 0 ? 0 : 4); // reason byte, plus the optional u32
        }

        int found = 0;
        int seen = 0; // bit per kind, for the duplicate check
        for (int i = 0; i < records; i++)
        {
            if (!TryReadRecord(packet, offset, out uint id, out long baseCount, out long bonusCount, out int next))
            {
                return -1;
            }

            offset = next;
            if (KindOf(id) is not { } kind)
            {
                continue;
            }

            int bit = 1 << (int)kind;
            if ((seen & bit) != 0)
            {
                return -1; // the same ticket twice: not a resource list we understand
            }

            seen |= bit;
            if (baseCount is < 0 or > MaxPool || bonusCount is < 0 or > MaxPool)
            {
                continue; // walked, but a value no counter can hold — drop this one reading, keep the frame
            }

            into[found++] = new EntryTicketReading(kind, (int)baseCount, (int)bonusCount);
        }

        // The frame has to end exactly where the records do; otherwise every value above is suspect.
        return packet.Length - offset == tail ? found : -1;
    }

    private static bool TryReadRecord(
        byte[] packet, int at, out uint id, out long baseCount, out long bonusCount, out int next)
    {
        id = 0;
        baseCount = 0;
        bonusCount = 0;
        next = at;
        if (at < 0 || at + 5 > packet.Length)
        {
            return false;
        }

        byte mask = packet[at];
        if ((mask & 0xF0) != 0)
        {
            return false; // only the four low bits select fields
        }

        id = (uint)PacketPrimitives.ParseUInt32Le(packet, at + 1);
        int o = at + 5;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((mask & (1 << bit)) == 0)
            {
                continue;
            }

            if (bit < 2)
            {
                if (o + 8 > packet.Length)
                {
                    return false;
                }

                o += 8; // 0x01 / 0x02 = u64 time fields, not counts
                continue;
            }

            VarIntOutput v = PacketPrimitives.ReadVarInt(packet, o);
            if (v.Length <= 0 || v.Value < 0)
            {
                return false;
            }

            if (bit == 2)
            {
                baseCount = v.Value;
            }
            else
            {
                bonusCount = v.Value;
            }

            o += v.Length;
        }

        next = o;
        return true;
    }
}
