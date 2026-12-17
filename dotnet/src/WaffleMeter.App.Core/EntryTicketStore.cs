using System.Globalization;
using WaffleMeter.Capture;

namespace WaffleMeter.App.Core;

/// <summary>One entry/clear counter the 컨텐츠 관리 panel shows, with the client table's recharge rule.</summary>
/// <param name="Slug">Stable key in the settings blob.</param>
/// <param name="BaseCap">The auto-recharge ceiling (<c>RechargeMaxCount</c>). Bonus 수량 never recharges.</param>
/// <param name="RechargeAmount">How much each recharge adds to the base pool, up to <paramref name="BaseCap"/>.</param>
/// <param name="Weekly">True = recharged every Wednesday 05:00 KST; false = every day at 05:00 KST.</param>
/// <param name="SharedPerAccount">The table's <c>OwnerType::Server</c>: one balance for an account's characters on a
/// server (like the 슈고 열쇠), so a reading taken on one character is the answer for its account siblings too.</param>
/// <param name="ArtifactWarCycle">True for the 심연의 열쇠: never recharged on a clock — 점령전 deletes the old ones
/// and hands out new ones by its result — so a reading is good only until the next 점령전 and is then unknown, not
/// projected (<see cref="AetherRoster"/> judges it against the server's 회랑 cycle boundary).</param>
public readonly record struct EntryTicketInfo(
    string Slug,
    EntryTicketKind Kind,
    string Name,
    string ShortName,
    string IconFile,
    int BaseCap,
    int RechargeAmount,
    bool Weekly,
    bool SharedPerAccount,
    bool ArtifactWarCycle = false);

/// <summary>
/// The counters, from the client's <c>ContentsTicket</c> table (2026-12-02 client, Version 135):
/// <list type="bullet">
/// <item>ID 4 <c>Contents_Ticket_BossChallenge</c> "[악몽] 악몽 도전 횟수": max 14, <c>DailyRechargeTime</c> 05:00 ×
/// <c>DailyRechargeCount</c> 2, bonus cap 30, OwnerType Character.</item>
/// <item>ID 80000001 <c>Contents_Ticket_Awaken</c> "각성전 입장 횟수": max 9, Wednesday 05:00 × 9, bonus cap 30,
/// OwnerType <b>Server</b>.</item>
/// <item>ID 60000012 <c>Contents_Ticket_Party_Dungeon_Grade</c> "[초월] 최종 보스 처치 횟수" (에라쿠스 유적): max 5,
/// Wednesday 05:00 × 5, bonus cap 5, OwnerType Character.</item>
/// <item>Currency 208 / 209 하층 / 중층 심연의 열쇠 (2026-12-16 patch, measured on the wire 2026-12-17 — the client
/// tables mined 12-02 predate them): granted when 점령전 ends, 2 per artifact of the layer our side holds and 1 per
/// artifact the other side holds, so at most 6; deleted when the next 점령전 starts. Per character.</item>
/// </list>
/// The 05:00 is the table's <c>Ticks 180000000000</c> (= 5 h) in server time, i.e. KST, the same anchor
/// <see cref="WeeklyContentReset"/> uses.
/// </summary>
public static class EntryTicketCatalog
{
    public static IReadOnlyList<EntryTicketInfo> All { get; } =
    [
        new("nm", EntryTicketKind.Nightmare, "악몽 도전 횟수", "악몽", "ticket_nightmare.png",
            BaseCap: 14, RechargeAmount: 2, Weekly: false, SharedPerAccount: false),
        new("aw", EntryTicketKind.Awakening, "각성전 입장 횟수", "각성전", "ticket_awakening.png",
            BaseCap: 9, RechargeAmount: 9, Weekly: true, SharedPerAccount: true),
        new("er", EntryTicketKind.Eracus, "에라쿠스 유적 최종 보스 처치 횟수", "에라쿠스", "ticket_eracus.png",
            BaseCap: 5, RechargeAmount: 5, Weekly: true, SharedPerAccount: false),
        new("lk", EntryTicketKind.AbyssLowerKey, "하층 심연의 열쇠", "하층 열쇠", string.Empty,
            BaseCap: 6, RechargeAmount: 0, Weekly: false, SharedPerAccount: false, ArtifactWarCycle: true),
        new("mk", EntryTicketKind.AbyssMiddleKey, "중층 심연의 열쇠", "중층 열쇠", string.Empty,
            BaseCap: 6, RechargeAmount: 0, Weekly: false, SharedPerAccount: false, ArtifactWarCycle: true),
    ];

    public static EntryTicketInfo? BySlug(string? slug) =>
        All.FirstOrDefault(t => string.Equals(t.Slug, slug, StringComparison.Ordinal)) is { Slug: not null } t ? t : null;

    public static EntryTicketInfo ByKind(EntryTicketKind kind) => All.First(t => t.Kind == kind);
}

/// <summary>Carries a remembered counter forward over the recharges since it was read.</summary>
public static class EntryTicketRecharge
{
    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);
    private const long DayMs = 86_400_000;
    private const long WeekMs = 7 * DayMs;

    /// <summary>The most recent daily 05:00 KST at or before <paramref name="atMs"/> (0 for an out-of-range value).</summary>
    public static long LastDailyResetAtOrBefore(long atMs)
    {
        if (atMs <= 0 || atMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return 0;
        }

        DateTimeOffset now = DateTimeOffset.FromUnixTimeMilliseconds(atMs).ToOffset(Kst);
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, WeeklyContentReset.Hour, 0, 0, Kst);
        return (today <= now ? today : today.AddDays(-1)).ToUnixTimeMilliseconds();
    }

    /// <summary>How many of this counter's recharges fall in (<paramref name="fromMs"/>, <paramref name="toMs"/>].</summary>
    public static int RechargesBetween(EntryTicketInfo info, long fromMs, long toMs)
    {
        if (info.ArtifactWarCycle || fromMs <= 0 || toMs <= fromMs)
        {
            return 0;
        }

        long a = info.Weekly ? WeeklyContentReset.LastResetAtOrBefore(fromMs) : LastDailyResetAtOrBefore(fromMs);
        long b = info.Weekly ? WeeklyContentReset.LastResetAtOrBefore(toMs) : LastDailyResetAtOrBefore(toMs);
        if (a <= 0 || b <= a)
        {
            return 0;
        }

        long n = (b - a) / (info.Weekly ? WeekMs : DayMs);
        return (int)Math.Min(n, 1000);
    }

    /// <summary>The base pool as it stands at <paramref name="nowMs"/>: the reading plus every recharge since,
    /// never past the cap, and never lowered (a reading already above the cap — bought or event-granted — stays).
    /// Bonus is never recharged, so it is returned untouched by the caller.</summary>
    public static int ProjectBase(EntryTicketInfo info, int baseCount, long savedAtMs, long nowMs)
    {
        if (baseCount >= info.BaseCap)
        {
            return baseCount;
        }

        int n = RechargesBetween(info, savedAtMs, nowMs);
        return n <= 0 ? baseCount : (int)Math.Min(info.BaseCap, baseCount + (long)n * info.RechargeAmount);
    }
}

/// <summary>One character's last reading of one counter.</summary>
public readonly record struct EntryTicketRecord(int Base, int Bonus, long SavedAtMs);

/// <summary>
/// Remembers each character's 악몽 / 각성전 / 에라쿠스 유적 counters, keyed by stats identity hash + slug, so the
/// 컨텐츠 관리 panel can show characters that are not logged in. Same shape and the same reasons as
/// <see cref="WeeklyContentStore"/>: its OWN settings key (<c>content.entryTickets</c>) so an older build that
/// ignores the key cannot drop records from another blob, records <c>hash,slug,base,bonus,savedAtMs</c> where the
/// FIELD COUNT is the format discriminator, unknown slugs kept untouched.
/// </summary>
public sealed class EntryTicketStore
{
    public const int MaxCharacters = 48;

    private readonly Dictionary<string, Dictionary<string, EntryTicketRecord>> _byHash;

    private EntryTicketStore(Dictionary<string, Dictionary<string, EntryTicketRecord>> byHash) => _byHash = byHash;

    /// <summary>Parse the serialized blob. Never throws — malformed records are skipped.</summary>
    public static EntryTicketStore Parse(string? serialized)
    {
        var map = new Dictionary<string, Dictionary<string, EntryTicketRecord>>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(serialized))
        {
            return new EntryTicketStore(map);
        }

        foreach (string record in serialized.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = record.Split(',');
            if (f.Length != 5
                || string.IsNullOrWhiteSpace(f[0])
                || string.IsNullOrWhiteSpace(f[1])
                || !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int baseCount)
                || !int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bonus)
                || !long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long savedAtMs)
                || savedAtMs <= 0)
            {
                continue;
            }

            if (!map.TryGetValue(f[0], out Dictionary<string, EntryTicketRecord>? forCharacter))
            {
                forCharacter = new Dictionary<string, EntryTicketRecord>(StringComparer.Ordinal);
                map[f[0]] = forCharacter;
            }

            forCharacter[f[1]] = new EntryTicketRecord(Math.Max(0, baseCount), Math.Max(0, bonus), savedAtMs);
        }

        return new EntryTicketStore(map);
    }

    /// <summary>The raw last reading, or null when this character has none.</summary>
    public EntryTicketRecord? Get(string? identityHash, string slug) =>
        !string.IsNullOrEmpty(identityHash)
        && _byHash.TryGetValue(identityHash!, out Dictionary<string, EntryTicketRecord>? forCharacter)
        && forCharacter.TryGetValue(slug, out EntryTicketRecord record)
            ? record
            : null;

    /// <summary>Record a reading. Returns false when the arguments are unusable or nothing would change.
    /// <para>"Nothing would change" is NOT just "same numbers": the timestamp is what the recharge projection
    /// counts from, so the same reading on the far side of a recharge boundary must restamp the record — otherwise
    /// a counter spent back down to the value it had before the reset would be projected as recharged.</para></summary>
    public bool Upsert(string? identityHash, string slug, int baseCount, int bonus, long atMs)
    {
        if (string.IsNullOrWhiteSpace(identityHash) || string.IsNullOrWhiteSpace(slug) || atMs <= 0)
        {
            return false;
        }

        var next = new EntryTicketRecord(Math.Max(0, baseCount), Math.Max(0, bonus), atMs);
        if (!_byHash.TryGetValue(identityHash!, out Dictionary<string, EntryTicketRecord>? forCharacter))
        {
            forCharacter = new Dictionary<string, EntryTicketRecord>(StringComparer.Ordinal);
            _byHash[identityHash!] = forCharacter;
        }
        else if (forCharacter.TryGetValue(slug, out EntryTicketRecord existing)
                 && existing.Base == next.Base
                 && existing.Bonus == next.Bonus
                 && (EntryTicketCatalog.BySlug(slug) is not { } info
                     || (info.ArtifactWarCycle
                         ? existing.SavedAtMs >= atMs
                         : EntryTicketRecharge.RechargesBetween(info, existing.SavedAtMs, atMs) == 0)))
        {
            return false;
        }

        forCharacter[slug] = next;
        Evict();
        return true;
    }

    /// <summary>Drop every record for the given characters (the panel's ✕, the impossible-identity purge).</summary>
    public bool RemoveAll(IEnumerable<string> identityHashes)
    {
        bool removed = false;
        foreach (string hash in identityHashes)
        {
            removed |= !string.IsNullOrWhiteSpace(hash) && _byHash.Remove(hash);
        }

        return removed;
    }

    /// <summary>Newest-recorded character first, each character's counters in catalog order then unknown slugs.</summary>
    public string Serialize() => string.Join(';', _byHash
        .OrderByDescending(kv => Newest(kv.Value))
        .ThenBy(kv => kv.Key, StringComparer.Ordinal)
        .SelectMany(kv => Ordered(kv.Value).Select(r => string.Join(',',
            kv.Key,
            r.Key,
            r.Value.Base.ToString(CultureInfo.InvariantCulture),
            r.Value.Bonus.ToString(CultureInfo.InvariantCulture),
            r.Value.SavedAtMs.ToString(CultureInfo.InvariantCulture)))));

    private static long Newest(Dictionary<string, EntryTicketRecord> forCharacter) =>
        forCharacter.Count == 0 ? 0 : forCharacter.Max(r => r.Value.SavedAtMs);

    private static IEnumerable<KeyValuePair<string, EntryTicketRecord>> Ordered(
        Dictionary<string, EntryTicketRecord> forCharacter)
    {
        static int Rank(string slug)
        {
            for (int i = 0; i < EntryTicketCatalog.All.Count; i++)
            {
                if (string.Equals(EntryTicketCatalog.All[i].Slug, slug, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return int.MaxValue;
        }

        return forCharacter.OrderBy(r => Rank(r.Key)).ThenBy(r => r.Key, StringComparer.Ordinal);
    }

    private void Evict()
    {
        while (_byHash.Count > MaxCharacters)
        {
            string oldest = _byHash.OrderBy(kv => Newest(kv.Value)).First().Key;
            _byHash.Remove(oldest);
        }
    }
}
