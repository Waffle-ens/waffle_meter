using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.Capture.Tests;

/// <summary>
/// Spec for <see cref="EntryTicketParser"/> (악몽 4 · 각성전 80000001 · 에라쿠스 유적 60000012).
/// <para>Frames are built from the record layout the sibling parsers measured
/// (<c>[u8 mask][u32-LE id][0x01 u64][0x02 u64][0x04 varint][0x08 varint]</c>). One real 2026-07-27 0x610B
/// snapshot (73 records) was replayed locally and walked exactly — 악몽 mask 0x04 = 14, 각성전 mask 0x00 = 0,
/// 에라쿠스 absent (the ticket did not exist yet) — but it is a third party's capture, so it is not checked in.
/// The 60000012 record and any post-11-11 frame are unverified live.</para>
/// </summary>
public class EntryTicketParserTests
{
    private static readonly byte[] Opcode610B = [0x0B, 0x61];
    private static readonly byte[] Opcode610C = [0x0C, 0x61];

    private static byte[] Record(byte mask, uint id, params long[] fields)
    {
        var bytes = new List<byte> { mask, (byte)id, (byte)(id >> 8), (byte)(id >> 16), (byte)(id >> 24) };
        int f = 0;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((mask & (1 << bit)) == 0)
            {
                continue;
            }

            long v = fields[f++];
            if (bit < 2)
            {
                bytes.AddRange(BitConverter.GetBytes(v));
            }
            else
            {
                bytes.AddRange(VarInt((uint)v));
            }
        }

        return bytes.ToArray();
    }

    private static byte[] VarInt(uint v)
    {
        var o = new List<byte>();
        do
        {
            byte b = (byte)(v & 0x7F);
            v >>= 7;
            o.Add(v != 0 ? (byte)(b | 0x80) : b);
        }
        while (v != 0);
        return o.ToArray();
    }

    /// <summary>[2-byte length placeholder][opcode][body]. bodyStart = 4.</summary>
    private static (byte[] Packet, int BodyStart) Frame(byte[] opcode, byte[] body)
    {
        byte[] packet = [0xFF, 0x03, .. opcode, .. body];
        return (packet, 4);
    }

    private static (byte[] Packet, int BodyStart) Snapshot(params byte[][] records) =>
        Frame(Opcode610B, [.. VarInt((uint)records.Length), .. records.SelectMany(r => r)]);

    private static (byte[] Packet, int BodyStart) Delta(byte[] record, byte optMask = 0, byte reason = 3) =>
        Frame(Opcode610C, optMask == 0
            ? [optMask, .. record, reason]
            : [optMask, .. record, reason, 0x28, 0x00, 0x00, 0x00]);

    private static int Parse((byte[] Packet, int BodyStart) frame, bool snapshot, out EntryTicketReading[] readings)
    {
        var buffer = new EntryTicketReading[EntryTicketParser.MaxReadings];
        int n = EntryTicketParser.TryParse(frame.Packet, frame.BodyStart, snapshot, buffer);
        readings = n > 0 ? buffer[..n] : [];
        return n;
    }

    // Neighbours that sit in every real snapshot: 오드 (u64-free, two varints), 슈고 열쇠, a corridor u64, and an
    // id-3 time record with two u64 fields. They pin the field widths the walk has to get right.
    private static readonly byte[] Aether = Record(0x0C, 60_000_001, 15, 820);
    private static readonly byte[] Shugo = Record(0x0C, 1, 10, 16);
    private static readonly byte[] AbyssTime = Record(0x03, 3, 14_403_528, 81_475_488);
    private static readonly byte[] Corridor = Record(0x01, 10_000_001, 130_000);

    [Fact]
    public void Snapshot_reads_all_three_counters_among_their_neighbours()
    {
        var frame = Snapshot(
            AbyssTime,
            Record(0x04, 4, 14),
            Shugo,
            Corridor,
            Aether,
            Record(0x0C, 60_000_012, 3, 2),
            Record(0x08, 80_000_001, 30));

        Assert.Equal(3, Parse(frame, snapshot: true, out EntryTicketReading[] r));
        Assert.Contains(new EntryTicketReading(EntryTicketKind.Nightmare, 14, 0), r);
        Assert.Contains(new EntryTicketReading(EntryTicketKind.Eracus, 3, 2), r);
        Assert.Contains(new EntryTicketReading(EntryTicketKind.Awakening, 0, 30), r);
    }

    /// <summary>The spent state: the game omits empty pools, so the last entry used arrives as a bare record.
    /// Inside a clean walk that is a reading of zero, not an absence.</summary>
    [Fact]
    public void A_mask_zero_record_reads_as_zero()
    {
        var frame = Snapshot(Aether, Record(0x00, 80_000_001), Shugo);

        Assert.Equal(1, Parse(frame, snapshot: true, out EntryTicketReading[] r));
        Assert.Equal(new EntryTicketReading(EntryTicketKind.Awakening, 0, 0), r[0]);
    }

    [Theory]
    [InlineData((byte)0x00)]
    [InlineData((byte)0x01)]
    public void Delta_reads_its_one_record(byte optMask)
    {
        var frame = Delta(Record(0x04, 60_000_012, 4), optMask);

        Assert.Equal(1, Parse(frame, snapshot: false, out EntryTicketReading[] r));
        Assert.Equal(new EntryTicketReading(EntryTicketKind.Eracus, 4, 0), r[0]);
    }

    /// <summary>A real 0x610C 오드 delta (2026-08-08) walks cleanly and yields nothing — "understood, not ours".</summary>
    [Fact]
    public void A_real_aether_delta_walks_but_yields_nothing()
    {
        byte[] packet = Convert.FromHexString("110C61000C018793039503DA0A03");
        var buffer = new EntryTicketReading[EntryTicketParser.MaxReadings];

        Assert.Equal(0, EntryTicketParser.TryParse(packet, 3, fromSnapshot: false, buffer));
    }

    /// <summary>The reason there is no byte-scan fallback: <c>04 00 00 00</c> (the 악몽 id) is everywhere. Here it
    /// sits inside the u64 of a time record, right after a 0x04 byte that a scan would take for a mask, and the
    /// frame carries no 악몽 record at all.</summary>
    [Fact]
    public void The_nightmare_id_inside_a_u64_is_not_a_record()
    {
        var frame = Snapshot(Record(0x01, 3, 0x0000_0004_0000_0004), Aether);

        Assert.Equal(0, Parse(frame, snapshot: true, out _));
    }

    [Fact]
    public void A_frame_that_does_not_end_on_the_last_record_is_rejected_whole()
    {
        var good = Snapshot(Record(0x04, 4, 14), Aether);
        byte[] trailing = [.. good.Packet, 0x00];

        var buffer = new EntryTicketReading[EntryTicketParser.MaxReadings];
        Assert.Equal(-1, EntryTicketParser.TryParse(trailing, good.BodyStart, fromSnapshot: true, buffer));

        byte[] truncated = good.Packet[..^1];
        Assert.Equal(-1, EntryTicketParser.TryParse(truncated, good.BodyStart, fromSnapshot: true, buffer));
    }

    [Fact]
    public void A_declared_count_larger_than_the_records_is_rejected()
    {
        byte[] records = [.. Record(0x04, 4, 14), .. Aether];
        var frame = Frame(Opcode610B, [0x03, .. records]);

        Assert.Equal(-1, Parse(frame, snapshot: true, out _));
    }

    [Fact]
    public void A_high_nibble_mask_is_rejected()
    {
        var frame = Snapshot(Record(0x04, 4, 14), [0x14, 0x01, 0x00, 0x00, 0x00, 0x05]);

        Assert.Equal(-1, Parse(frame, snapshot: true, out _));
    }

    [Theory]
    [InlineData((byte)0x02)]
    [InlineData((byte)0xD9)]
    public void A_delta_with_an_unknown_option_mask_is_rejected(byte optMask)
    {
        byte[] body = [optMask, .. Record(0x04, 4, 14), 0x03];
        var frame = Frame(Opcode610C, body);

        Assert.Equal(-1, Parse(frame, snapshot: false, out _));
    }

    [Fact]
    public void The_same_ticket_twice_rejects_the_frame()
    {
        var frame = Snapshot(Record(0x04, 4, 14), Record(0x04, 4, 2));

        Assert.Equal(-1, Parse(frame, snapshot: true, out _));
    }

    /// <summary>A value no counter can hold drops that one reading; the walk already proved the frame, so the
    /// other counters in it still count.</summary>
    [Fact]
    public void An_implausible_value_drops_only_that_reading()
    {
        var frame = Snapshot(Record(0x04, 4, 5000), Record(0x04, 60_000_012, 5));

        Assert.Equal(1, Parse(frame, snapshot: true, out EntryTicketReading[] r));
        Assert.Equal(EntryTicketKind.Eracus, r[0].Kind);
    }

    [Fact]
    public void Garbage_input_never_throws()
    {
        var buffer = new EntryTicketReading[EntryTicketParser.MaxReadings];
        Assert.Equal(-1, EntryTicketParser.TryParse([], 0, true, buffer));
        Assert.Equal(-1, EntryTicketParser.TryParse([0xFF, 0x03, 0x0B, 0x61], 4, true, buffer));
        Assert.Equal(-1, EntryTicketParser.TryParse([0xFF, 0x03, 0x0B, 0x61, 0x05, 0x04, 0x04], 4, true, buffer));
        Assert.Equal(-1, EntryTicketParser.TryParse([0xFF, 0x03, 0x0B, 0x61, 0x01, 0x01, 0x04, 0x00, 0x00, 0x00, 0x01], 4, true, buffer));
        Assert.Equal(-1, EntryTicketParser.TryParse([0x01, 0x02], 0, true, new EntryTicketReading[1]));
    }

    [Theory]
    [InlineData(EntryTicketKind.Nightmare, 4u)]
    [InlineData(EntryTicketKind.Awakening, 80_000_001u)]
    [InlineData(EntryTicketKind.Eracus, 60_000_012u)]
    [InlineData(EntryTicketKind.AbyssLowerKey, 208u)]
    [InlineData(EntryTicketKind.AbyssMiddleKey, 209u)]
    public void Maps_each_kind_to_its_client_ticket_id(EntryTicketKind kind, uint id) =>
        Assert.Equal(id, EntryTicketParser.CurrencyId(kind));

    [Fact]
    public void Every_kind_has_a_distinct_id()
    {
        EntryTicketKind[] kinds = Enum.GetValues<EntryTicketKind>();
        Assert.Equal(EntryTicketParser.MaxReadings, kinds.Length);
        Assert.Equal(kinds.Length, kinds.Select(EntryTicketParser.CurrencyId).Where(i => i != 0).Distinct().Count());
    }

    /// <summary>The 심연의 열쇠 frames exactly as captured 2026-12-17 (packet-debug 12:49:25 session): the login
    /// grant of 6 (reason 2), one key spent per 심연의 상자 (reason 3), and the last one leaving a record with no
    /// fields — which is 0, not "no reading".</summary>
    [Theory]
    [InlineData("0E0C610004D00000000602", EntryTicketKind.AbyssLowerKey, 6)]
    [InlineData("0E0C610004D10000000602", EntryTicketKind.AbyssMiddleKey, 6)]
    [InlineData("0E0C610004D00000000503", EntryTicketKind.AbyssLowerKey, 5)]
    [InlineData("0E0C610004D10000000103", EntryTicketKind.AbyssMiddleKey, 1)]
    [InlineData("0D0C610000D000000003", EntryTicketKind.AbyssLowerKey, 0)]
    [InlineData("0D0C610000D100000003", EntryTicketKind.AbyssMiddleKey, 0)]
    public void Reads_the_abyss_keys_from_live_deltas(string hex, EntryTicketKind kind, int count)
    {
        byte[] packet = Convert.FromHexString(hex);
        var buffer = new EntryTicketReading[EntryTicketParser.MaxReadings];

        Assert.Equal(1, EntryTicketParser.TryParse(packet, 3, fromSnapshot: false, buffer));
        Assert.Equal(new EntryTicketReading(kind, count, 0), buffer[0]);
    }

    /// <summary>The login dump lists both keys with no fields (they are dealt in a delta right after it), and the
    /// other counters beside them still read.</summary>
    [Fact]
    public void Reads_the_abyss_keys_beside_the_other_counters_in_a_snapshot()
    {
        var frame = Snapshot(
            Record(0x04, 4, 14),
            Record(0x00, 208),
            Record(0x00, 209),
            Record(0x0C, 80_000_001, 9, 19));

        Assert.Equal(4, Parse(frame, snapshot: true, out EntryTicketReading[] r));
        Assert.Contains(new EntryTicketReading(EntryTicketKind.AbyssLowerKey, 0, 0), r);
        Assert.Contains(new EntryTicketReading(EntryTicketKind.AbyssMiddleKey, 0, 0), r);
        Assert.Contains(new EntryTicketReading(EntryTicketKind.Awakening, 9, 19), r);
    }
}
