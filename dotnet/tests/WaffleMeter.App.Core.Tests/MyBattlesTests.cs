using WaffleMeter.App.Core;
using WaffleMeter.Stats;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class MyBattlesTests
{
    private const string Me = "aa", Alt = "bb";
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly List<MyBattlesRequest> _asked = [];
    private readonly Queue<Func<MyBattlesResponse>> _answers = new();
    private long _now = 1_000_000;

    private MyBattlesService Service() => new(r => { _asked.Add(r); return _answers.Dequeue()(); }, () => _now);

    private static MyBattle Battle(string id, string boss = "나트하라", string? dungeon = "성역", int daysAgo = 0, string? variant = null) =>
        new(id, "p" + id, Now.AddDays(-daysAgo).AddMinutes(-1), boss, dungeon, variant, 5, false, 60_000, 1_000, 20);

    private void Page(string? cursor, params string[] ids) =>
        _answers.Enqueue(() => new MyBattlesResponse(true, null, ids.Select(i => Battle(i)).ToList(), cursor));

    private void Error(int status, string body = "", int? retry = null) =>
        _answers.Enqueue(() => throw new StatsApiException("x", status, body, retry));

    private static string[] Ids(MyBattlesResult r) => r.Battles.Select(b => b.ReportId).ToArray();

    [Fact]
    public void Reopening_within_five_minutes_does_not_ask_again()
    {
        MyBattlesService s = Service();
        Page(null, "1");
        s.Load(Me);
        _now += 299_000;
        Assert.Equal(["1"], Ids(s.Load(Me)));
        Assert.Single(_asked);

        Page(null, "2", "1");
        Assert.Equal(["2", "1"], Ids(s.Load(Me, refresh: true)));
        Page(null, "3");
        _now += 300_000;
        Assert.Equal(["3"], Ids(s.Load(Me)));
        Page(null, "9");
        Assert.Equal(["9"], Ids(s.Load(Alt)));
        Assert.All(_asked, r => Assert.Equal((30, 200), (r.Days, r.Limit)));
    }

    [Fact]
    public void More_continues_from_the_cursor_and_keeps_the_earlier_rows()
    {
        MyBattlesService s = Service();
        Page("c1", "1", "2");
        Assert.True(s.Load(Me).HasMore);
        Page(null, "2", "3");
        MyBattlesResult r = s.More(Me);

        Assert.Equal(["1", "2", "3"], Ids(r));
        Assert.False(r.HasMore);
        Assert.Equal([null, "c1"], _asked.Select(a => a.Cursor));
    }

    [Fact]
    public void A_cursor_the_server_rejects_starts_over()
    {
        MyBattlesService s = Service();
        Page("c1", "1");
        s.Load(Me);
        Error(400);
        Page("c2", "5", "1");

        Assert.Equal(["5", "1"], Ids(s.More(Me)));
        Assert.Equal([null, "c1", null], _asked.Select(a => a.Cursor));
    }

    [Theory]
    [InlineData("{\"ok\":false,\"error\":{\"code\":\"consent_revoked\"}}", MyBattlesFault.Revoked)]
    [InlineData("{\"ok\":false,\"error\":{\"code\":\"not_your_character\"}}", MyBattlesFault.NotYours)]
    [InlineData("", MyBattlesFault.NotYours)]
    public void A_refusal_drops_what_was_kept(string body, MyBattlesFault fault)
    {
        MyBattlesService s = Service();
        Page(null, "1");
        s.Load(Me);
        Error(403, body);
        MyBattlesResult r = s.Load(Me, refresh: true);

        Assert.Equal(fault, r.Fault);
        Assert.Empty(r.Battles);
        Page(null, "1"); // 다시 동의하면 기다리지 않고 바로 받는다
        Assert.Equal(MyBattlesFault.None, s.Load(Me).Fault);
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(null, 60)]
    public void A_rate_limit_holds_every_request_until_it_expires(int? header, int seconds)
    {
        MyBattlesService s = Service();
        Page(null, "1");
        s.Load(Me);
        Error(429, "", header);
        MyBattlesResult r = s.Load(Me, refresh: true);
        Assert.Equal((MyBattlesFault.RateLimited, seconds), (r.Fault, r.RetryAfterSeconds));
        Assert.Equal(["1"], Ids(r)); // 받아 둔 목록은 그대로 보인다

        _now += seconds * 1000 - 1;
        Assert.Equal(MyBattlesFault.RateLimited, s.Load(Alt).Fault);
        Assert.Equal(2, _asked.Count);
        _now += 1;
        Page(null, "2");
        Assert.Equal(["2"], Ids(s.Load(Alt)));
    }

    [Fact]
    public void Other_failures_keep_the_list_and_are_not_retried()
    {
        MyBattlesService s = Service();
        Page(null, "1");
        s.Load(Me);
        Error(401);
        Assert.Equal(MyBattlesFault.Unauthenticated, s.Load(Me, refresh: true).Fault);
        Error(503);
        Assert.Equal(MyBattlesFault.Failed, s.Load(Me, refresh: true).Fault);
        _answers.Enqueue(() => throw new HttpRequestException());
        MyBattlesResult r = s.Load(Me, refresh: true);
        Assert.Equal(MyBattlesFault.Offline, r.Fault);
        Assert.Equal(["1"], Ids(r));
        Assert.Equal(4, _asked.Count);
    }

    [Fact]
    public void Withdrawing_consent_while_a_request_is_in_flight_keeps_nothing()
    {
        MyBattlesService? s = null;
        s = new MyBattlesService(_ => { s!.Forget(Me); return new MyBattlesResponse(true, null, [Battle("1")]); }, () => _now);

        Assert.Empty(s.Load(Me).Battles);
        Assert.Empty(s.Load(Me).Battles);
    }

    [Fact]
    public void Today_starts_at_local_midnight()
    {
        var now = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.FromHours(9));
        MyBattle At(string id, double hoursAgo) => Battle(id) with { StartedAt = now.AddHours(-hoursAgo).ToUniversalTime() };
        MyBattle[] all = [At("1", 0.4), At("2", 0.6), At("3", 24.4), At("4", 24.6)];

        Assert.Equal(["1"], new MyBattlesFilter(Days: 1).Apply(all, now).Select(b => b.ReportId));
        Assert.Equal(["1", "2", "3"], new MyBattlesFilter(Days: 2).Apply(all, now).Select(b => b.ReportId));
        Assert.Equal(["오늘 00:06", "어제 23:54", "어제 00:06", "12. 30. 23:54"], all.Select(b => MyBattleRow.From(b, now).When));
    }

    [Fact]
    public void A_row_reads_like_the_web()
    {
        MyBattleRow row = MyBattleRow.From(Battle("1", variant: "어려움") with
        {
            PartySize = 1, SoloMode = true, DurationMs = 183_250, Dps = 2_566_173, ContributionPercent = 104.26, BattleTier = new MyBattleTier(1, "챌린저", 0.7),
        }, Now);
        Assert.Equal(("성역 · 어려움 · 1인 모드", "1인", "3:03", "2,566,173", "104.3%", "챌린저 · 상위 0.7%"),
            (row.Place, row.Men, row.Duration, row.Dps, row.Contribution, row.Tier));
        MyBattleRow bare = MyBattleRow.From(Battle("2", dungeon: null), Now);
        Assert.Equal((string.Empty, "–"), (bare.Place, bare.Tier));
    }

    [Theory]
    [InlineData(45, "45초")]
    [InlineData(121, "3분")]
    public void A_rate_limit_says_how_long(int seconds, string text) =>
        Assert.Contains(text, MyBattlesText.Notice(new MyBattlesResult([], false, MyBattlesFault.RateLimited, seconds)));

    [Fact]
    public void Filters_combine()
    {
        MyBattle[] all =
        [
            Battle("1"), Battle("2", daysAgo: 3, variant: "어려움"), Battle("3", daysAgo: 10), Battle("4", "카이라", null),
        ];

        Assert.Equal(4, new MyBattlesFilter().Apply(all, Now).Count);
        Assert.Equal(["1", "2", "4"], new MyBattlesFilter(Days: 7).Apply(all, Now).Select(b => b.ReportId));
        Assert.Equal(["2"], new MyBattlesFilter("성역 어려움").Apply(all, Now).Select(b => b.ReportId));
        Assert.Equal(["1", "2"], new MyBattlesFilter(Dungeon: "성역", Days: 7).Apply(all, Now).Select(b => b.ReportId));
        Assert.Equal(["성역", "카이라"], MyBattlesFilter.Dungeons(all));
    }
}
