using System.Text.Json;
using System.Text.Json.Serialization;

namespace WaffleMeter.Stats;

/// <summary>One battle waiting to be (re)sent: the exact request body the server will see, plus what the sender
/// needs to send it again later without rebuilding anything.</summary>
/// <param name="BattleHash">The server's dedupe key (<c>battle_reports.battle_hash</c> is unique) — also this
/// entry's identity in the outbox.</param>
/// <param name="IdentityHash">The uploader character, for the consent check before a resend.</param>
/// <param name="ClientVersion">The <c>clientVersion</c> INSIDE <see cref="Body"/>. The server rejects a report whose
/// <c>X-Client-Version</c> header differs from it (400 <c>client_version_mismatch</c>), so a battle stored by an
/// older build must be resent under its own version, not the running one.</param>
/// <param name="ConsentVersion">Likewise for <c>X-Consent-Version</c>.</param>
/// <param name="CreatedAtMs">When the battle was first queued; drives the age cap.</param>
/// <param name="Body">The serialized <see cref="StatsUploadPayload"/>, sent byte-for-byte. Unsigned: the signature
/// covers a timestamp the server holds to ±5 min, so it is made at send time, never stored.</param>
public sealed record PendingUpload(
    string BattleHash,
    string? IdentityHash,
    string ClientVersion,
    string ConsentVersion,
    long CreatedAtMs,
    string Body);

/// <summary>
/// The disk spool behind <see cref="StatsUploadQueue"/>: one JSON file per battle under
/// <c>%APPDATA%\waffle_meter.v1.4\stats-upload\pending</c>, so a battle that could not be sent — the network was
/// down, the server was failing, or the app closed while it was still queued — is sent on a later try instead of
/// being lost with the process.
///
/// <para><b>Why resending later is safe (stats web, read 2026-12-08).</b> Ingest has no age limit on the battle's
/// own timestamps; the signature's ±300 s window is checked against <c>X-WM-Timestamp</c>, which is generated at
/// send time with a fresh nonce; and <c>battle_hash</c> is a unique key with a lookup before insert, so a resend
/// after an ambiguous failure comes back <c>200 {duplicate:true}</c> rather than counting twice.</para>
///
/// <para>Bounded: at most <see cref="MaxEntries"/> files and <see cref="MaxAgeMs"/> old — an outage longer than that
/// is not one the spool should try to paper over, and the user's disk is not ours to fill. Writes are temp + move,
/// so a crash mid-write leaves either the old file or none, never half a body. A file that does not parse is moved
/// to <c>pending\quarantine</c> rather than deleted (it is the only copy of a battle) and is never retried; the
/// quarantine is itself capped.</para>
///
/// Thread-safe: the upload worker writes and deletes, the UI thread purges on consent withdrawal.
/// </summary>
public sealed class StatsUploadOutbox
{
    public const int MaxEntries = 50;
    public const long MaxAgeMs = 7L * 24 * 60 * 60 * 1000;
    private const int MaxQuarantined = 20;
    private const string Extension = ".json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly string _dir;
    private readonly Func<long> _clock;
    private readonly object _gate = new();

    public StatsUploadOutbox(string directory, Func<long>? clock = null)
    {
        _dir = directory;
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public string Directory => _dir;

    private string QuarantineDir => Path.Combine(_dir, "quarantine");

    /// <summary>Write (or overwrite) the entry for its battle. Never throws: the spool is a safety net, and a full
    /// disk must not stop the upload it is backing.</summary>
    public bool Save(PendingUpload entry)
    {
        if (string.IsNullOrWhiteSpace(entry.BattleHash) || string.IsNullOrEmpty(entry.Body))
        {
            return false;
        }

        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(_dir);
                string path = PathFor(entry.BattleHash);
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(entry, Json));
                File.Move(temp, path, overwrite: true);
                EnforceCapLocked(LoadLocked());
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Every entry still worth sending, oldest first. Expired entries and the overflow past
    /// <see cref="MaxEntries"/> are deleted on the way, unparseable files quarantined.</summary>
    public IReadOnlyList<PendingUpload> Load()
    {
        lock (_gate)
        {
            try
            {
                List<PendingUpload> entries = LoadLocked();
                return EnforceCapLocked(entries);
            }
            catch
            {
                return [];
            }
        }
    }

    /// <summary>Drop the entry for one battle (sent, or permanently refused).</summary>
    public void Delete(string battleHash)
    {
        if (string.IsNullOrWhiteSpace(battleHash))
        {
            return;
        }

        lock (_gate)
        {
            TryDelete(PathFor(battleHash));
        }
    }

    /// <summary>Delete every entry <paramref name="remove"/> selects — the consent purge. Returns how
    /// many were removed. Quarantined files go too when <paramref name="includeQuarantine"/>: they cannot be
    /// attributed to a character, so a withdrawal has to take them as well.</summary>
    public int RemoveWhere(Func<PendingUpload, bool> remove, bool includeQuarantine = false)
    {
        lock (_gate)
        {
            int removed = 0;
            try
            {
                foreach (PendingUpload entry in LoadLocked())
                {
                    if (remove(entry))
                    {
                        TryDelete(PathFor(entry.BattleHash));
                        removed++;
                    }
                }

                if (includeQuarantine && System.IO.Directory.Exists(QuarantineDir))
                {
                    foreach (string file in System.IO.Directory.GetFiles(QuarantineDir))
                    {
                        TryDelete(file);
                    }
                }
            }
            catch
            {
                // best effort; the next drain re-checks consent before sending anyway
            }

            return removed;
        }
    }

    /// <summary>Delete everything, quarantine included.</summary>
    public int PurgeAll() => RemoveWhere(_ => true, includeQuarantine: true);

    private List<PendingUpload> LoadLocked()
    {
        var entries = new List<PendingUpload>();
        if (!System.IO.Directory.Exists(_dir))
        {
            return entries;
        }

        foreach (string file in System.IO.Directory.GetFiles(_dir, "*" + Extension))
        {
            PendingUpload? entry = null;
            try
            {
                entry = JsonSerializer.Deserialize<PendingUpload>(File.ReadAllText(file), Json);
            }
            catch (IOException)
            {
                continue; // locked or vanished under us — try again next time, do not quarantine a good file
            }
            catch
            {
                entry = null;
            }

            if (entry is null
                || string.IsNullOrWhiteSpace(entry.BattleHash)
                || string.IsNullOrEmpty(entry.Body)
                || string.IsNullOrWhiteSpace(entry.ClientVersion)
                || string.IsNullOrWhiteSpace(entry.ConsentVersion)
                || !string.Equals(Path.GetFileName(file), FileNameFor(entry.BattleHash), StringComparison.Ordinal))
            {
                Quarantine(file);
                continue;
            }

            entries.Add(entry);
        }

        // Stray temp files from a crash mid-write: the move never happened, so the old file (if any) is intact.
        foreach (string temp in System.IO.Directory.GetFiles(_dir, "*" + Extension + ".tmp"))
        {
            TryDelete(temp);
        }

        return entries.OrderBy(e => e.CreatedAtMs).ThenBy(e => e.BattleHash, StringComparer.Ordinal).ToList();
    }

    private List<PendingUpload> EnforceCapLocked(List<PendingUpload> entries)
    {
        long now = _clock();
        var kept = new List<PendingUpload>(entries.Count);
        foreach (PendingUpload e in entries)
        {
            // A creation time in the future (clock moved back, or a hand-edited file) counts as now: it must not
            // become immortal.
            long age = now - Math.Min(e.CreatedAtMs, now);
            if (age > MaxAgeMs)
            {
                TryDelete(PathFor(e.BattleHash));
            }
            else
            {
                kept.Add(e);
            }
        }

        // Over the cap: the oldest go first — the newest battles are the ones the player is most likely to look for.
        while (kept.Count > MaxEntries)
        {
            TryDelete(PathFor(kept[0].BattleHash));
            kept.RemoveAt(0);
        }

        return kept;
    }

    private void Quarantine(string file)
    {
        try
        {
            System.IO.Directory.CreateDirectory(QuarantineDir);
            File.Move(file, Path.Combine(QuarantineDir, Path.GetFileName(file)), overwrite: true);

            string[] old = System.IO.Directory.GetFiles(QuarantineDir)
                .OrderBy(File.GetLastWriteTimeUtc)
                .ToArray();
            for (int i = 0; i < old.Length - MaxQuarantined; i++)
            {
                TryDelete(old[i]);
            }
        }
        catch
        {
            TryDelete(file); // cannot move it aside: better gone than retried forever
        }
    }

    private string PathFor(string battleHash) => Path.Combine(_dir, FileNameFor(battleHash));

    /// <summary>The battle hash is a SHA-256 hex digest, but it comes off disk too, so anything that is not
    /// [0-9a-zA-Z] is replaced before it touches a path.</summary>
    public static string FileNameFor(string battleHash)
    {
        Span<char> name = stackalloc char[Math.Min(battleHash.Length, 128)];
        for (int i = 0; i < name.Length; i++)
        {
            char c = battleHash[i];
            name[i] = char.IsAsciiLetterOrDigit(c) ? c : '_';
        }

        return new string(name) + Extension;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // best effort
        }
    }
}
