using System.Text.Json;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using WaffleMeter.Services;
using WaffleMeter.Stats;
using Xunit;

namespace WaffleMeter.Stats.Tests;

/// <summary>
/// Spec for the disk spool behind the upload queue (<see cref="StatsUploadOutbox"/>): a battle that could not be
/// sent survives the process and is sent later, re-signed at send time, under the version headers stored with it.
/// </summary>
public sealed class StatsUploadOutboxTests : IDisposable
{
    private readonly string _temp;
    private long _now = 1_800_000_000_000;

    public StatsUploadOutboxTests()
    {
        _temp = Path.Combine(Path.GetTempPath(), "wm_outbox_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_temp);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    private string Dir => Path.Combine(_temp, "pending");

    private StatsUploadOutbox NewOutbox() => new(Dir, () => _now);

    private PendingUpload Entry(string hash, long createdAt = 0, string? identity = "id-1") =>
        new(hash, identity, "3.4.8", "2026-06-04", createdAt == 0 ? _now : createdAt, "{\"battleHash\":\"" + hash + "\"}");

    // ── store ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Saved_entries_resume_from_a_new_instance_oldest_first()
    {
        StatsUploadOutbox outbox = NewOutbox();
        Assert.True(outbox.Save(Entry("bbb", _now - 10)));
        Assert.True(outbox.Save(Entry("aaa", _now - 20)));

        IReadOnlyList<PendingUpload> resumed = NewOutbox().Load();

        Assert.Equal(["aaa", "bbb"], resumed.Select(e => e.BattleHash));
        Assert.Equal(Entry("aaa", _now - 20), resumed[0]);
    }

    [Fact]
    public void Saving_the_same_battle_again_overwrites_it()
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("aaa", _now - 20));
        outbox.Save(Entry("aaa", _now - 5));

        Assert.Equal(_now - 5, Assert.Single(outbox.Load()).CreatedAtMs);
    }

    [Fact]
    public void Delete_removes_one_entry()
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("aaa"));
        outbox.Save(Entry("bbb"));

        outbox.Delete("aaa");

        Assert.Equal("bbb", Assert.Single(outbox.Load()).BattleHash);
    }

    [Fact]
    public void Entries_older_than_seven_days_expire()
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("old", _now - StatsUploadOutbox.MaxAgeMs - 1));
        outbox.Save(Entry("new", _now - StatsUploadOutbox.MaxAgeMs + 60_000));

        Assert.Equal("new", Assert.Single(outbox.Load()).BattleHash);
        Assert.False(File.Exists(Path.Combine(Dir, "old.json")));
    }

    [Fact]
    public void The_count_is_capped_and_the_oldest_go_first()
    {
        StatsUploadOutbox outbox = NewOutbox();
        for (int i = 0; i < StatsUploadOutbox.MaxEntries + 5; i++)
        {
            outbox.Save(Entry("h" + i.ToString("D3"), _now - 1_000 + i));
        }

        IReadOnlyList<PendingUpload> left = outbox.Load();
        Assert.Equal(StatsUploadOutbox.MaxEntries, left.Count);
        Assert.Equal("h005", left[0].BattleHash);
        Assert.Equal(StatsUploadOutbox.MaxEntries, Directory.GetFiles(Dir, "*.json").Length);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"battleHash\":\"zzz\",\"clientVersion\":\"1\",\"consentVersion\":\"1\",\"createdAtMs\":1}")] // no body
    [InlineData("null")]
    public void A_corrupt_file_is_quarantined_not_retried(string content)
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("good"));
        File.WriteAllText(Path.Combine(Dir, "zzz.json"), content);

        Assert.Equal("good", Assert.Single(outbox.Load()).BattleHash);
        Assert.False(File.Exists(Path.Combine(Dir, "zzz.json")));
        Assert.True(File.Exists(Path.Combine(Dir, "quarantine", "zzz.json")));
    }

    /// <summary>A file whose name does not match the battle inside it (hand-copied, or renamed) is not trusted:
    /// deleting "its" battle later would delete the wrong file.</summary>
    [Fact]
    public void A_file_whose_name_does_not_match_its_battle_is_quarantined()
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("aaa"));
        File.Move(Path.Combine(Dir, "aaa.json"), Path.Combine(Dir, "bbb.json"));

        Assert.Empty(outbox.Load());
        Assert.True(File.Exists(Path.Combine(Dir, "quarantine", "bbb.json")));
    }

    [Fact]
    public void A_leftover_temp_file_is_cleaned_and_the_old_copy_kept()
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("aaa"));
        File.WriteAllText(Path.Combine(Dir, "aaa.json.tmp"), "{half");

        Assert.Equal("aaa", Assert.Single(outbox.Load()).BattleHash);
        Assert.False(File.Exists(Path.Combine(Dir, "aaa.json.tmp")));
    }

    [Fact]
    public void RemoveWhere_and_PurgeAll_delete_entries_and_quarantine()
    {
        StatsUploadOutbox outbox = NewOutbox();
        outbox.Save(Entry("aaa", identity: "keep"));
        outbox.Save(Entry("bbb", identity: "drop"));
        Assert.Equal(1, outbox.RemoveWhere(e => e.IdentityHash == "drop"));
        Assert.Equal("aaa", Assert.Single(outbox.Load()).BattleHash);

        File.WriteAllText(Path.Combine(Dir, "zzz.json"), "broken");
        outbox.Load(); // quarantines it

        Assert.Equal(1, outbox.PurgeAll());
        Assert.Empty(outbox.Load());
        Assert.Empty(Directory.GetFiles(Path.Combine(Dir, "quarantine")));
    }

    [Fact]
    public void A_hash_with_path_characters_cannot_escape_the_directory()
    {
        Assert.Equal("______etc_passwd.json", StatsUploadOutbox.FileNameFor("..\\../etc/passwd"));
        StatsUploadOutbox outbox = NewOutbox();
        Assert.True(outbox.Save(Entry("..\\evil")));
        Assert.Single(Directory.GetFiles(Dir, "*.json"));
        Assert.Empty(Directory.GetFiles(_temp, "*.json"));
    }

    [Fact]
    public void Missing_directory_loads_empty()
    {
        Assert.Empty(NewOutbox().Load());
        NewOutbox().Delete("nothing");
    }

    // ── queue integration ───────────────────────────────────────────────────────

    private sealed class Harness
    {
        public readonly List<(string Url, string? Body, IReadOnlyDictionary<string, string> Headers)> Reports = [];
        public readonly Queue<StatsHttpResponse> Script = new();

        public StatsHttpResponse Handle(string method, string url, string? body, IReadOnlyDictionary<string, string> headers)
        {
            if (!url.Contains("/api/v1/reports"))
            {
                return new StatsHttpResponse(200, """{"ok":true,"identityHash":"h","exists":true,"consentState":"accepted","public":false,"consentVersion":"2026-06-04"}""");
            }

            Reports.Add((url, body, headers));
            return Script.Count > 0
                ? Script.Dequeue()
                : new StatsHttpResponse(200, """{"ok":true,"reportId":"r1","duplicate":false}""");
        }
    }

    private (StatsUploadQueue Queue, StatsConsentManager Consent, StatsUploadOutbox Outbox) NewQueue(
        Harness harness, string version = "3.4.9", Func<string>? nonce = null)
    {
        var props = new PropertyHandler(_temp);
        var dm = new DataManager();
        dm.SaveNickname(1, "Me", isExecutor: true, server: 3, jobByte: 5);
        dm.SaveUserPower(1, 500_000);
        dm.SaveNickname(2, "Ally", isExecutor: false, server: 3, jobByte: 25);
        dm.SaveUserPower(2, 400_000);
        _dm = dm;

        int n = 0;
        var api = new StatsApiClient(() => "install-1", harness.Handle, signer: new FakeSigner(), clock: () => _now,
            nonceProvider: nonce ?? (() => "nonce-" + n++));
        var builder = new StatsPayloadBuilder(dm, () => false);
        var consent = new StatsConsentManager(props, dm, api, () => builder.OwnCharacter());
        consent.Set("accepted", uploadEnabled: true, publicCharacter: false);
        var outbox = new StatsUploadOutbox(Path.Combine(props.AppDirectory(), "stats-upload", "pending"), () => _now);
        var queue = new StatsUploadQueue(consent, builder, api, dm, props,
            dispatch: job => job(),
            killRecheckDelay: () => { },
            clock: () => _now,
            retryDelay: _ => { },
            outbox: outbox);
        queue.Configure(version);
        return (queue, consent, outbox);
    }

    private DataManager _dm = null!;

    private sealed class FakeSigner : IStatsSigner
    {
        public string PublicKeyB64() => "key";
        public string Sign(string canonical) => "sig:" + canonical.GetHashCode();
    }

    private DpsLog BossLog(int mobCode = 12345)
    {
        User me = _dm.User(1)!;
        User ally = _dm.User(2)!;
        return new DpsLog
        {
            Report = new DpsReport
            {
                Contributors = [me, ally],
                BattleStart = 1_000_000,
                BattleEnd = 1_030_000,
                Target = new MobInfo(100, new Mob(mobCode, "보스", true), remainHp: 0, maxHp: 1_000_000),
                Information = new Dictionary<int, DpsInformation>
                {
                    [1] = new DpsInformation(1_000_000, 50_000, 60.0, 40.0),
                    [2] = new DpsInformation(600_000, 30_000, 40.0, 24.0),
                },
            },
            SkillDetails = new Dictionary<int, Dictionary<string, AnalyzedSkill>>
            {
                [1] = new() { ["11020001"] = new AnalyzedSkill { SkillCode = 11020001, Name = "강타", DamageAmount = 1_000_000, Times = 100 } },
            },
            BuffRates = new Dictionary<int, List<OperatingData>>(),
            BossBuffRates = [],
        };
    }

    private static readonly StatsHttpResponse Down = new(503, "down");

    [Fact]
    public void A_successful_upload_leaves_nothing_spooled()
    {
        var h = new Harness();
        (StatsUploadQueue queue, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (queue)
        {
            queue.OfferIfEligible(BossLog());
        }

        Assert.Single(h.Reports);
        Assert.Empty(outbox.Load());
    }

    /// <summary>The point of the feature: an outage no longer loses the battle. It stays on disk, and the next
    /// session sends the SAME body — re-signed with a fresh timestamp and nonce, under the client version stored
    /// with it rather than the newer one now running (the server 400s a header/body version mismatch).</summary>
    [Fact]
    public void A_battle_that_failed_transiently_is_resent_by_the_next_session()
    {
        var h = new Harness();
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        (StatsUploadQueue first, _, StatsUploadOutbox outbox) = NewQueue(h, version: "3.4.8");
        using (first)
        {
            first.OfferIfEligible(BossLog());
            Assert.Equal(1, first.Status().Failed);
        }

        PendingUpload spooled = Assert.Single(outbox.Load());
        Assert.Equal("3.4.8", spooled.ClientVersion);
        string sentBefore = h.Reports[0].Body!;
        string timestampBefore = h.Reports[0].Headers["X-WM-Timestamp"];

        _now += 3_600_000; // an hour later, after an update
        h.Reports.Clear();
        (StatsUploadQueue second, _, _) = NewQueue(h, version: "3.5.0");
        using (second)
        {
            // Configure's resume pass has already run (synchronous dispatch in tests)
            Assert.Equal(1, second.Status().Uploaded);
        }

        (string _, string? body, IReadOnlyDictionary<string, string> headers) = Assert.Single(h.Reports);
        Assert.Equal(sentBefore, body);
        Assert.Equal("3.4.8", headers["x-client-version"]);
        Assert.Equal("2026-06-04", headers["x-consent-version"]);
        Assert.NotEqual(timestampBefore, headers["X-WM-Timestamp"]);
        Assert.Equal(_now.ToString(), headers["X-WM-Timestamp"]);
        Assert.Empty(outbox.Load());
    }

    [Theory]
    [InlineData(400)]
    [InlineData(413)]
    [InlineData(401)]
    public void A_permanent_rejection_leaves_the_spool(int status)
    {
        var h = new Harness();
        h.Script.Enqueue(new StatsHttpResponse(status, """{"ok":false,"error":"invalid_schema"}"""));
        (StatsUploadQueue queue, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (queue)
        {
            queue.OfferIfEligible(BossLog());
            Assert.Equal(1, queue.Status().Failed);
        }

        Assert.Empty(outbox.Load());
    }

    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(502)]
    public void A_transient_status_stays_spooled(int status)
    {
        var h = new Harness();
        for (int i = 0; i < 3; i++)
        {
            h.Script.Enqueue(new StatsHttpResponse(status, "x"));
        }

        (StatsUploadQueue queue, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (queue)
        {
            queue.OfferIfEligible(BossLog());
        }

        Assert.Single(outbox.Load());
    }

    /// <summary>A later success in the same session sends what the outage left behind, without waiting for a
    /// restart.</summary>
    [Fact]
    public void A_later_success_drains_the_spool()
    {
        var h = new Harness();
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        (StatsUploadQueue queue, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (queue)
        {
            queue.OfferIfEligible(BossLog(mobCode: 111));
            _now += 61_000; // past the retry pause
            queue.OfferIfEligible(BossLog(mobCode: 222));

            Assert.Equal(2, queue.Status().Uploaded);
        }

        Assert.Empty(outbox.Load());
    }

    /// <summary>A server that already has the battle answers 200 duplicate — that is a success, and it leaves.</summary>
    [Fact]
    public void A_duplicate_answer_clears_the_entry()
    {
        var h = new Harness();
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        (StatsUploadQueue first, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (first)
        {
            first.OfferIfEligible(BossLog());
        }

        h.Script.Enqueue(new StatsHttpResponse(200, """{"ok":true,"reportId":"r9","duplicate":true}"""));
        (StatsUploadQueue second, _, _) = NewQueue(h);
        using (second)
        {
            Assert.StartsWith("uploaded_duplicate:r9", second.Status().LastReason);
        }

        Assert.Empty(outbox.Load());
    }

    /// <summary>Withdrawing consent purges the spool at once — a battle must not go out after the user said no.</summary>
    [Fact]
    public void Revoking_consent_purges_the_spool()
    {
        var h = new Harness();
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        (StatsUploadQueue queue, StatsConsentManager consent, StatsUploadOutbox outbox) = NewQueue(h);
        using (queue)
        {
            queue.OfferIfEligible(BossLog());
            Assert.Single(outbox.Load());

            consent.Set("revoked", uploadEnabled: false, publicCharacter: false);

            Assert.Empty(outbox.Load());
        }
    }

    /// <summary>A withdrawal the purge did not see (adopted from the server, or written by an older build) is
    /// still honoured: the resend pass checks consent per battle and drops it unsent.</summary>
    [Fact]
    public void The_resend_pass_drops_a_battle_whose_character_may_no_longer_upload()
    {
        var h = new Harness();
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        (StatsUploadQueue first, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (first)
        {
            first.OfferIfEligible(BossLog());
        }

        PendingUpload spooled = Assert.Single(outbox.Load());
        outbox.Save(spooled with { IdentityHash = "someone-not-consented" });
        h.Reports.Clear();

        (StatsUploadQueue second, _, _) = NewQueue(h);
        using (second)
        {
            Assert.Equal(0, second.Status().Uploaded);
        }

        Assert.Empty(h.Reports);
        Assert.Empty(outbox.Load());
    }

    [Fact]
    public void The_spooled_body_is_the_serialized_payload()
    {
        var h = new Harness();
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        h.Script.Enqueue(Down);
        (StatsUploadQueue queue, _, StatsUploadOutbox outbox) = NewQueue(h);
        using (queue)
        {
            queue.OfferIfEligible(BossLog());
        }

        PendingUpload spooled = Assert.Single(outbox.Load());
        using JsonDocument doc = JsonDocument.Parse(spooled.Body);
        Assert.Equal(spooled.BattleHash, doc.RootElement.GetProperty("battleHash").GetString());
        Assert.Equal(spooled.ClientVersion, doc.RootElement.GetProperty("clientVersion").GetString());
        Assert.Equal(spooled.ConsentVersion, doc.RootElement.GetProperty("consentVersion").GetString());
        Assert.Equal(h.Reports[0].Body, spooled.Body);
    }
}
