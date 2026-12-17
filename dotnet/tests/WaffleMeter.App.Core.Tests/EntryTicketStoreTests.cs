using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// Spec for the 악몽 / 각성전 / 에라쿠스 유적 counters on the 컨텐츠 관리 panel: the store
/// (<c>content.entryTickets</c>), the recharge projection from the client table, and the roster cells.
/// </summary>
public sealed class EntryTicketStoreTests
{
    private static long Kst(int month, int day, int hour, int minute = 0) =>
        new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUnixTimeMilliseconds();

    private static readonly EntryTicketInfo Nightmare = EntryTicketCatalog.ByKind(EntryTicketKind.Nightmare);
    private static readonly EntryTicketInfo Awakening = EntryTicketCatalog.ByKind(EntryTicketKind.Awakening);
    private static readonly EntryTicketInfo Eracus = EntryTicketCatalog.ByKind(EntryTicketKind.Eracus);

    [Fact]
    public void Round_trips_and_keeps_unknown_slugs()
    {
        var store = EntryTicketStore.Parse("h1,zz,1,2,1000");
        Assert.True(store.Upsert("h1", "nm", 12, 3, Kst(12, 8, 10)));

        EntryTicketStore back = EntryTicketStore.Parse(store.Serialize());

        Assert.Equal(new EntryTicketRecord(12, 3, Kst(12, 8, 10)), back.Get("h1", "nm"));
        Assert.Equal(new EntryTicketRecord(1, 2, 1000), back.Get("h1", "zz"));
    }

    [Theory]
    [InlineData("h1,nm,1,2")]          // old/other field count
    [InlineData("h1,nm,1,2,3,4")]
    [InlineData("h1,nm,x,2,1000")]
    [InlineData(",nm,1,2,1000")]
    [InlineData("h1,nm,1,2,0")]
    public void Malformed_records_are_skipped(string blob) =>
        Assert.Null(EntryTicketStore.Parse(blob).Get("h1", "nm"));

    [Fact]
    public void A_repeat_reading_is_not_rewritten_within_one_recharge_period()
    {
        var store = EntryTicketStore.Parse(null);
        Assert.True(store.Upsert("h1", "er", 3, 0, Kst(12, 8, 10)));
        Assert.False(store.Upsert("h1", "er", 3, 0, Kst(12, 8, 22)));
        Assert.True(store.Upsert("h1", "er", 2, 0, Kst(12, 8, 23)));
    }

    /// <summary>The trap the timestamp exists for: spent to 0 on Tuesday, recharged Wednesday 05:00, spent to 0
    /// again on Thursday. The Thursday reading has the same numbers, but it must restamp — left on Tuesday's
    /// timestamp the projection would claim the Wednesday recharge is still unspent.</summary>
    [Fact]
    public void The_same_reading_across_a_recharge_restamps_the_record()
    {
        var store = EntryTicketStore.Parse(null);
        store.Upsert("h1", "er", 0, 0, Kst(12, 8, 10));

        Assert.True(store.Upsert("h1", "er", 0, 0, Kst(12, 10, 10)));
        Assert.Equal(0, EntryTicketRecharge.ProjectBase(Eracus, 0, store.Get("h1", "er")!.Value.SavedAtMs, Kst(12, 10, 11)));
    }

    [Fact]
    public void RemoveAll_drops_a_character()
    {
        var store = EntryTicketStore.Parse(null);
        store.Upsert("h1", "nm", 1, 0, Kst(12, 8, 10));
        store.Upsert("h2", "nm", 2, 0, Kst(12, 8, 10));

        Assert.True(store.RemoveAll(["h1"]));
        Assert.Null(store.Get("h1", "nm"));
        Assert.NotNull(store.Get("h2", "nm"));
        Assert.False(store.RemoveAll(["h1"]));
    }

    [Fact]
    public void Keeps_at_most_the_newest_characters()
    {
        var store = EntryTicketStore.Parse(null);
        for (int i = 0; i <= EntryTicketStore.MaxCharacters; i++)
        {
            store.Upsert("h" + i, "nm", 1, 0, Kst(12, 1, 10) + i);
        }

        Assert.Null(store.Get("h0", "nm"));
        Assert.NotNull(store.Get("h" + EntryTicketStore.MaxCharacters, "nm"));
    }

    // ── recharge (client ContentsTicket table) ──────────────────────────────────

    [Fact]
    public void Nightmare_gains_two_per_daily_0500_up_to_14()
    {
        long read = Kst(12, 8, 4, 59); // Tuesday 04:59 — a minute before the daily recharge

        Assert.Equal(3, EntryTicketRecharge.ProjectBase(Nightmare, 3, read, Kst(12, 8, 4, 59) + 30_000));
        Assert.Equal(5, EntryTicketRecharge.ProjectBase(Nightmare, 3, read, Kst(12, 8, 5)));
        Assert.Equal(7, EntryTicketRecharge.ProjectBase(Nightmare, 3, read, Kst(12, 9, 5)));
        Assert.Equal(14, EntryTicketRecharge.ProjectBase(Nightmare, 3, read, Kst(12, 20, 5)));
        Assert.Equal(3, EntryTicketRecharge.ProjectBase(Nightmare, 3, Kst(12, 8, 5), Kst(12, 9, 4, 59)));
    }

    [Fact]
    public void Weekly_tickets_refill_at_wednesday_0500()
    {
        long tuesday = Kst(12, 8, 22);

        Assert.Equal(1, EntryTicketRecharge.ProjectBase(Awakening, 1, tuesday, Kst(12, 9, 4, 59)));
        Assert.Equal(9, EntryTicketRecharge.ProjectBase(Awakening, 1, tuesday, Kst(12, 9, 5)));
        Assert.Equal(5, EntryTicketRecharge.ProjectBase(Eracus, 0, tuesday, Kst(12, 9, 5)));
        Assert.Equal(0, EntryTicketRecharge.ProjectBase(Eracus, 0, Kst(12, 9, 6), Kst(12, 15, 23)));
    }

    [Fact]
    public void A_base_above_the_cap_is_never_lowered()
    {
        Assert.Equal(20, EntryTicketRecharge.ProjectBase(Nightmare, 20, Kst(12, 1, 10), Kst(12, 8, 10)));
    }

    [Fact]
    public void Garbage_timestamps_project_nothing()
    {
        Assert.Equal(1, EntryTicketRecharge.ProjectBase(Nightmare, 1, 0, Kst(12, 8, 10)));
        Assert.Equal(1, EntryTicketRecharge.ProjectBase(Nightmare, 1, long.MaxValue, Kst(12, 8, 10)));
        Assert.Equal(1, EntryTicketRecharge.ProjectBase(Nightmare, 1, Kst(12, 8, 10), Kst(12, 1, 10)));
    }

    // ── roster ──────────────────────────────────────────────────────────────────

    private static AetherPerCharacterStore Characters(params string[] hashes)
    {
        var store = AetherPerCharacterStore.Parse(null);
        int i = 0;
        foreach (string hash in hashes)
        {
            store.Upsert(hash, new AetherSnapshot(100, 0, Kst(12, 8, 10) + i++, hash, 2003));
        }

        return store;
    }

    [Fact]
    public void Rows_carry_known_and_unknown_cells_in_catalog_order()
    {
        var tickets = EntryTicketStore.Parse(null);
        tickets.Upsert("h1", "nm", 4, 1, Kst(12, 8, 10));

        AetherRosterRow row = Assert.Single(AetherRoster.Build(
            Characters("h1"), nowMs: Kst(12, 8, 11), entryTickets: tickets));

        Assert.Equal(["nm", "aw", "er", "lk", "mk"], row.TicketCells.Select(c => c.Ticket.Slug));
        EntryTicketCell nm = row.TicketCells[0];
        Assert.True(nm.Known);
        Assert.False(nm.Projected);
        Assert.Equal((4, 1), (nm.Base, nm.Bonus));
        Assert.False(row.TicketCells[1].Known);
        Assert.False(row.TicketCells[2].Known);
    }

    [Fact]
    public void A_stale_reading_is_projected_and_says_so()
    {
        var tickets = EntryTicketStore.Parse(null);
        tickets.Upsert("h1", "er", 0, 2, Kst(12, 8, 10));

        EntryTicketCell er = Assert.Single(AetherRoster.Build(
            Characters("h1"), nowMs: Kst(12, 9, 6), entryTickets: tickets)).TicketCells[2];

        Assert.True(er.Projected);
        Assert.Equal((5, 2), (er.Base, er.Bonus));
    }

    [Fact]
    public void Without_a_store_rows_have_no_ticket_cells() =>
        Assert.Empty(Assert.Single(AetherRoster.Build(Characters("h1"))).TicketCells);

    /// <summary>각성전 is one balance per account per server: the newest reading on any character of the same
    /// account answers for all of them — and a character of ANOTHER account on the same server never does.</summary>
    [Fact]
    public void Awakening_is_shared_within_an_account_only()
    {
        var groups = AccountGroupStore.Empty();
        var ids = new Queue<string>(["ga", "gb"]);
        groups.ApplyLobby(["a1", "a2"], Kst(12, 8, 9), () => ids.Dequeue());
        groups.ApplyLobby(["b1"], Kst(12, 8, 9) + 1, () => ids.Dequeue());

        var tickets = EntryTicketStore.Parse(null);
        tickets.Upsert("a1", "aw", 9, 0, Kst(12, 8, 10));
        tickets.Upsert("a2", "aw", 4, 0, Kst(12, 8, 12)); // newest on account A
        tickets.Upsert("b1", "aw", 7, 0, Kst(12, 8, 13)); // newer still, but account B
        tickets.Upsert("a1", "nm", 14, 0, Kst(12, 8, 10)); // per character: never shared

        var rows = AetherRoster.Build(
            Characters("a1", "a2", "b1"), nowMs: Kst(12, 8, 14), entryTickets: tickets, accountGroups: groups)
            .ToDictionary(r => r.IdentityHash);

        EntryTicketCell a1 = rows["a1"].TicketCells[1];
        Assert.Equal(4, a1.Base);
        Assert.True(a1.FromSibling);
        Assert.Equal(4, rows["a2"].TicketCells[1].Base);
        Assert.False(rows["a2"].TicketCells[1].FromSibling);
        Assert.Equal(7, rows["b1"].TicketCells[1].Base);
        Assert.False(rows["a2"].TicketCells[0].Known);
    }

    [Fact]
    public void Awakening_without_an_account_uses_only_the_characters_own_reading()
    {
        var tickets = EntryTicketStore.Parse(null);
        tickets.Upsert("a2", "aw", 4, 0, Kst(12, 8, 12));

        var rows = AetherRoster.Build(Characters("a1", "a2"), nowMs: Kst(12, 8, 14), entryTickets: tickets)
            .ToDictionary(r => r.IdentityHash);

        Assert.False(rows["a1"].TicketCells[1].Known);
        Assert.True(rows["a2"].TicketCells[1].Known);
    }

    [Fact]
    public void Every_ticket_icon_ships()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "dotnet", "Assets", "Icons")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string icons = Path.Combine(dir!.FullName, "dotnet", "Assets", "Icons");
        foreach (EntryTicketInfo ticket in EntryTicketCatalog.All.Where(t => !t.ArtifactWarCycle)) // keys: text chips
        {
            Assert.True(File.Exists(Path.Combine(icons, ticket.IconFile)), $"Assets/Icons/{ticket.IconFile} 가 없습니다.");
        }
    }

    // ── 심연의 열쇠 (2026-12-16 patch) ───────────────────────────────────────────────────────────────────────
    // Dealt when 점령전 ends, deleted when the next one starts: no clock recharge, and a reading from before the
    // latest 점령전 is unknown. Server 2003 has no 점령 window on file here, so the Wed/Sat fallback clock decides
    // (2026-12-16 is a Wednesday, 12-19 a Saturday).

    [Fact]
    public void An_abyss_key_reading_holds_until_the_next_artifact_war_and_is_never_projected()
    {
        var tickets = EntryTicketStore.Parse(null);
        tickets.Upsert("h1", "lk", 3, 0, Kst(12, 17, 12, 50));
        tickets.Upsert("h1", "mk", 6, 0, Kst(12, 17, 12, 50));

        AetherRosterRow row = Assert.Single(AetherRoster.Build(
            Characters("h1"), nowMs: Kst(12, 19, 12), entryTickets: tickets));
        EntryTicketCell lower = row.TicketCells.Single(c => c.Ticket.Kind == EntryTicketKind.AbyssLowerKey);
        EntryTicketCell middle = row.TicketCells.Single(c => c.Ticket.Kind == EntryTicketKind.AbyssMiddleKey);

        Assert.True(lower.Known);
        Assert.False(lower.Projected);
        Assert.Equal(3, lower.Base);
        Assert.Equal(6, middle.Base);
    }

    [Fact]
    public void An_abyss_key_reading_from_before_the_latest_artifact_war_is_unknown()
    {
        var tickets = EntryTicketStore.Parse(null);
        tickets.Upsert("h1", "lk", 6, 0, Kst(12, 17, 12, 50));

        EntryTicketCell lower = Assert.Single(AetherRoster.Build(
                Characters("h1"), nowMs: Kst(12, 19, 23, 30), entryTickets: tickets))
            .TicketCells.Single(c => c.Ticket.Kind == EntryTicketKind.AbyssLowerKey);

        Assert.False(lower.Known);
        Assert.True(lower.Expired);
    }

    /// <summary>The same count in the next cycle (6 again after the next 점령전) must restamp, or the record would
    /// keep the previous cycle's time and read as expired.</summary>
    [Fact]
    public void The_same_abyss_key_count_later_restamps_the_record()
    {
        var store = EntryTicketStore.Parse(null);
        Assert.True(store.Upsert("h1", "lk", 6, 0, Kst(12, 17, 12)));
        Assert.True(store.Upsert("h1", "lk", 6, 0, Kst(12, 20, 12)));
        Assert.Equal(Kst(12, 20, 12), store.Get("h1", "lk")!.Value.SavedAtMs);
        Assert.False(store.Upsert("h1", "lk", 6, 0, Kst(12, 20, 12)));
    }
}
