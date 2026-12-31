using System.Globalization;
using WaffleMeter.Stats;

namespace WaffleMeter.App.Core;

public enum MyBattlesFault
{
    None,

    /// <summary>이 PC 에서 그 캐릭터로 올린 전투가 없다.</summary>
    NotYours,

    /// <summary>통계 동의를 철회한 캐릭터다.</summary>
    Revoked,

    /// <summary>서명을 못 받아들였다. 대개 PC 시계가 어긋났거나 서버의 일시 오류다.</summary>
    Unauthenticated,
    RateLimited,
    Offline,
    Failed,
}

/// <param name="Battles">최신순. 오류가 나도 그전에 받아 둔 목록이 있으면 함께 준다.</param>
/// <param name="RetryAfterSeconds">이만큼 지나야 다시 물을 수 있다(<see cref="MyBattlesFault.RateLimited"/>).</param>
public sealed record MyBattlesResult(
    IReadOnlyList<MyBattle> Battles, bool HasMore, MyBattlesFault Fault = MyBattlesFault.None, int RetryAfterSeconds = 0);

/// <summary>
/// 통계 웹에 있는 내 대표 전투. 웹을 부르는 것은 창을 열 때, 새로고침, 「더 보기」뿐이고 스스로 다시 시도하지 않는다.
/// <para>네트워크를 기다리므로 UI 스레드에서 부르지 않는다.</para>
/// </summary>
public sealed class MyBattlesService(Func<MyBattlesRequest, MyBattlesResponse> post, Func<long>? clock = null)
{
    /// <summary>웹이 내주는 가장 긴 기간. 더 짧은 기간은 받은 목록에서 거른다 — 기간을 바꿀 때마다 부르지 않으려고.</summary>
    public const int Days = 30;

    private const int PageSize = 200;
    private const long FreshMs = 5 * 60_000L;

    /// <summary>서버 앞단이 막을 때는 언제 풀리는지 알려 주지 않는다.</summary>
    private const int DefaultRetrySeconds = 60;

    private readonly Func<long> _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private readonly Dictionary<string, (List<MyBattle> Battles, string? Cursor, long At)> _cache = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private long _retryAt;
    private int _epoch;

    /// <summary>첫 페이지. 5분 안에 받은 것이 있으면 그것을 준다(<paramref name="refresh"/> 면 새로 받는다).</summary>
    public MyBattlesResult Load(string identityHash, bool refresh = false)
    {
        lock (_gate)
        {
            if (!refresh && _cache.TryGetValue(identityHash, out var hit) && _clock() - hit.At < FreshMs)
            {
                return new MyBattlesResult(hit.Battles, hit.Cursor != null);
            }
        }

        return Fetch(identityHash, more: false);
    }

    /// <summary>이어지는 전투. 돌려주는 목록은 앞에 받은 것까지 합친 것이다.</summary>
    public MyBattlesResult More(string identityHash) => Fetch(identityHash, more: true);

    /// <summary>받아 둔 목록을 버린다. 동의를 철회한 순간 부른다 — 받는 중이던 응답도 남기지 않는다.</summary>
    public void Forget(string? identityHash)
    {
        lock (_gate)
        {
            _epoch++;
            if (identityHash is null)
            {
                _cache.Clear();
            }
            else
            {
                _cache.Remove(identityHash);
            }
        }
    }

    private MyBattlesResult Fetch(string identityHash, bool more)
    {
        string? cursor;
        int epoch;
        lock (_gate)
        {
            long wait = _retryAt - _clock();
            if (wait > 0)
            {
                return Kept(identityHash, MyBattlesFault.RateLimited, (int)((wait + 999) / 1000));
            }

            cursor = more && _cache.TryGetValue(identityHash, out var had) ? had.Cursor : null;
            epoch = _epoch;
        }

        MyBattlesResponse response;
        try
        {
            try
            {
                response = post(new MyBattlesRequest(identityHash, Days, PageSize, cursor));
            }
            catch (StatsApiException e) when (e.StatusCode == 400 && cursor != null)
            {
                cursor = null; // 이어 받을 자리를 서버가 못 알아본다. 처음부터 다시 받는다.
                response = post(new MyBattlesRequest(identityHash, Days, PageSize));
            }
        }
        catch (Exception e)
        {
            return Failed(identityHash, e);
        }

        lock (_gate)
        {
            List<MyBattle> battles = cursor != null && _cache.TryGetValue(identityHash, out var had) ? [.. had.Battles] : [];
            var known = battles.Select(b => b.ReportId).ToHashSet(StringComparer.Ordinal);
            battles.AddRange((response.Battles ?? []).Where(b => known.Add(b.ReportId)));
            if (epoch != _epoch)
            {
                return new MyBattlesResult([], false, MyBattlesFault.Revoked);
            }

            _cache[identityHash] = (battles, response.NextCursor, _clock());
            return new MyBattlesResult(battles, response.NextCursor != null);
        }
    }

    private MyBattlesResult Failed(string identityHash, Exception error)
    {
        lock (_gate)
        {
            switch (error)
            {
                case StatsApiException { StatusCode: 403 } denied:
                    _cache.Remove(identityHash);
                    return new MyBattlesResult([], false,
                        denied.ResponseBody?.Contains("consent_revoked", StringComparison.Ordinal) == true
                            ? MyBattlesFault.Revoked
                            : MyBattlesFault.NotYours);
                case StatsApiException { StatusCode: 429 } limited:
                    int seconds = limited.RetryAfterSeconds is > 0 and var s ? s : DefaultRetrySeconds;
                    _retryAt = _clock() + seconds * 1000L;
                    return Kept(identityHash, MyBattlesFault.RateLimited, seconds);
                case StatsApiException { StatusCode: 401 }:
                    return Kept(identityHash, MyBattlesFault.Unauthenticated);
                case HttpRequestException or OperationCanceledException:
                    return Kept(identityHash, MyBattlesFault.Offline);
                default: // 5xx, 읽을 수 없는 응답
                    return Kept(identityHash, MyBattlesFault.Failed);
            }
        }
    }

    private MyBattlesResult Kept(string identityHash, MyBattlesFault fault, int retrySeconds = 0) =>
        _cache.TryGetValue(identityHash, out var had)
            ? new MyBattlesResult(had.Battles, had.Cursor != null, fault, retrySeconds)
            : new MyBattlesResult([], false, fault, retrySeconds);
}

/// <summary>받은 목록에서 고르는 조건. 빈 값은 「전부」다.</summary>
/// <param name="Days">오늘까지 세는 날 수. 1 이면 오늘 0시부터다.</param>
public sealed record MyBattlesFilter(string Search = "", string? Dungeon = null, int Days = MyBattlesService.Days)
{
    public bool IsActive => Search.Trim().Length > 0 || Dungeon != null || Days < MyBattlesService.Days;

    public IReadOnlyList<MyBattle> Apply(IReadOnlyList<MyBattle> battles, DateTimeOffset now)
    {
        DateTimeOffset from = new DateTimeOffset(now.Date, now.Offset).AddDays(1 - Days);
        string[] words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return battles.Where(b =>
            (Dungeon == null || DungeonOf(b) == Dungeon)
            && (Days >= MyBattlesService.Days || b.StartedAt >= from)
            && words.All(w => $"{b.BossName} {b.DungeonName} {b.VariantLabel} {(b.SoloMode ? "1인 모드" : string.Empty)}"
                .Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>고를 수 있는 던전, 전투가 많은 순.</summary>
    public static IReadOnlyList<string> Dungeons(IReadOnlyList<MyBattle> battles) =>
        battles.GroupBy(DungeonOf).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToList();

    /// <summary>던전 이름이 없는 전투는 보스 이름으로 묶는다.</summary>
    public static string DungeonOf(MyBattle b) => string.IsNullOrWhiteSpace(b.DungeonName) ? b.BossName : b.DungeonName;
}

/// <summary>목록 한 줄에 그릴 글자.</summary>
public sealed record MyBattleRow(
    MyBattle Battle, string When, string Boss, string Place, string Men, string Duration, string Dps, string Contribution, string Tier)
{
    public static MyBattleRow From(MyBattle b, DateTimeOffset now)
    {
        DateTimeOffset at = b.StartedAt.ToOffset(now.Offset);
        string day = (now.Date - at.Date).Days switch
        {
            <= 0 => "오늘",
            1 => "어제",
            _ => $"{at.Month}. {at.Day}.",
        };
        string place = string.Join(" · ", new[] { b.DungeonName, b.VariantLabel, b.SoloMode ? "1인 모드" : null }
            .Where(t => !string.IsNullOrWhiteSpace(t)));
        return new MyBattleRow(b, $"{day} {at:HH:mm}", b.BossName, place, $"{b.PartySize}인", $"{b.DurationMs / 60_000}:{b.DurationMs / 1000 % 60:00}",
            b.Dps.ToString("N0", CultureInfo.InvariantCulture), MeterFormat.FormatPercent(b.ContributionPercent),
            b.BattleTier is { } t ? $"{t.TierName} · {TierLadder.FormatTopPercent(t.TopPercent)}" : "–");
    }
}

/// <summary>목록 대신, 또는 목록 위에 보일 안내.</summary>
public static class MyBattlesText
{
    public const string NoCharacter = "통계 업로드에 동의한 캐릭터가 없습니다.\n설정의 「내 캐릭터 · 통계」에서 동의하고 전투를 올리면 여기서 볼 수 있습니다.";
    public const string Loading = "불러오는 중입니다.";
    public const string Empty = "최근 30일 동안 통계에 반영된 전투가 없습니다.";
    public const string NoMatch = "조건에 맞는 전투가 없습니다.";

    public static string? Notice(MyBattlesResult r) => r.Fault switch
    {
        MyBattlesFault.None => null,
        MyBattlesFault.NotYours => "이 PC에서 이 캐릭터로 올린 전투가 없습니다. 전투를 한 번 올리면 볼 수 있습니다.",
        MyBattlesFault.Revoked => "통계 동의를 철회한 캐릭터라 웹 기록을 볼 수 없습니다.",
        MyBattlesFault.Unauthenticated => "요청을 확인받지 못했습니다. PC 시계가 맞는지 확인한 뒤 새로고침하세요.",
        MyBattlesFault.RateLimited => $"요청이 많아 잠시 쉬고 있습니다. {Wait(r.RetryAfterSeconds)} 뒤에 새로고침할 수 있습니다.",
        MyBattlesFault.Offline => "통계 웹에 연결하지 못했습니다. 인터넷 연결을 확인한 뒤 새로고침하세요.",
        _ => "웹 기록을 불러오지 못했습니다. 잠시 뒤에 새로고침하세요.",
    };

    private static string Wait(int seconds) => seconds < 120 ? $"{seconds}초" : $"{(seconds + 59) / 60}분";
}
