using System.Globalization;
using WaffleMeter.Capture;
using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>보스를 잡았는가. 보스가 아니거나 최대 체력을 모르면 <see cref="Unknown"/> 이다.</summary>
public enum BattleOutcome
{
    Unknown,
    Killed,
    Survived,
}

/// <summary>전투 기록 한 건을 목록과 미리보기에 그릴 값. 이름과 난이도는 합치지 않는다 — 목록은 난이도를 옅게 그리고,
/// 보스 고르기는 난이도가 달라도 한 보스로 묶는다.</summary>
/// <param name="Index">저장소 안의 자리(오래된 것이 0).</param>
/// <param name="Dungeon">카탈로그에 없는 몹은 null.</param>
/// <param name="Variant">난이도나 단계. 나뉘지 않는 던전은 null.</param>
/// <param name="Men">피해를 넣은 사람 수.</param>
/// <param name="SelfUid">본인을 못 알아본 기록은 0.</param>
/// <param name="MyRank">파티 표에서의 내 순위.</param>
/// <param name="RemainPercent"><see cref="BattleOutcome.Survived"/> 일 때 남은 체력(1~100).</param>
/// <param name="Tier">이번 전투의 등급. 매기지 못한 전투는 null.</param>
public sealed record BattleHistoryItem(
    int Index,
    DpsReport Report,
    string MobName,
    bool IsBoss,
    bool IsDummy,
    string? Dungeon,
    string? Variant,
    int Men,
    long BattleTimeMs,
    long BattleStartMs,
    int SelfUid,
    double? MyDps,
    double? MyContribution,
    int? MyRank,
    BattleOutcome Outcome,
    int RemainPercent,
    RowTier? Tier)
{
    public const string SoloLabel = "1인 모드";

    /// <summary>난이도. 1인 모드는 파티 판과 이름·난이도가 같아서, 안 붙이면 두 기록이 똑같은 줄로 보인다.</summary>
    public string Difficulty => Join(Variant, Report.SoloMode ? SoloLabel : null);

    /// <summary>"던전 · 난이도".</summary>
    public string Place => Join(Dungeon, Difficulty);

    /// <summary>목록에서 이름 옆에 붙는 말. 난이도가 없으면 던전이다.</summary>
    public string Tag => IsDummy ? $"{Math.Max(1, (long)Math.Round(BattleTimeMs / 1000.0))}초 측정"
        : Difficulty.Length > 0 ? Difficulty
        : Dungeon ?? string.Empty;

    internal static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}

/// <summary>미리보기의 파티 표 한 줄.</summary>
/// <param name="Name">가리기 전의 이름.</param>
public sealed record BattlePartyRow(int Uid, int Rank, string? Name, JobClass? Job, double Dps, double Contribution, bool IsSelf);

/// <summary>날짜 하나로 묶은 기록.</summary>
public sealed record BattleDay(string Label, IReadOnlyList<BattleHistoryItem> Items);

/// <summary>보스 고르기의 한 칸.</summary>
public sealed record BattleBossChoice(string Name, int Count);

/// <summary>전투 탭에서 고르는 조건. 빈 값은 「전부」다.</summary>
public sealed record BattleHistoryFilter(string? Boss = null, string Search = "")
{
    public bool IsActive => Boss != null || Search.Trim().Length > 0;

    /// <summary>띄어 쓴 낱말이 모두 들어 있어야 한다(웹 기록의 검색과 같은 규칙).</summary>
    public IReadOnlyList<BattleHistoryItem> Apply(IReadOnlyList<BattleHistoryItem> items)
    {
        string[] words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return items.Where(i =>
            (Boss == null || (i.IsBoss && i.MobName == Boss))
            && words.All(w => $"{i.MobName} {i.Place}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>기록에 있는 보스, 많이 나온 순. 난이도가 달라도 한 보스로 센다.</summary>
    public static IReadOnlyList<BattleBossChoice> Bosses(IReadOnlyList<BattleHistoryItem> items) =>
        items.Where(i => i.IsBoss).GroupBy(i => i.MobName, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new BattleBossChoice(g.Key, g.Count())).ToList();

    /// <summary>'최고'를 달 기록. 보스를 골랐고 보이는 기록이 둘 이상일 때, 내 DPS 가 가장 높은 것.</summary>
    public BattleHistoryItem? Best(IReadOnlyList<BattleHistoryItem> shown) =>
        Boss == null || shown.Count < 2 ? null : shown.Where(i => i.MyDps is > 0).MaxBy(i => i.MyDps);
}

/// <summary>저장된 전투를 전투 기록 패널의 자료로 바꾼다. 길이가 0 인 전투는 버리고 최신순으로 준다.</summary>
public static class BattleHistory
{
    /// <param name="encounters">던전과 난이도를 준다. 없으면 보스 이름만 남는다.</param>
    /// <param name="tierOf">기록의 사람별 전투 등급. 보스 기록에만 묻는다.</param>
    /// <param name="known">앞서 만든 자료. 같은 리포트면 다시 계산하지 않는다 — 등급과 순위는 사람 수만큼 일한다.</param>
    public static IReadOnlyList<BattleHistoryItem> Build(
        IEnumerable<(int Index, DpsReport Report)> battles,
        EncounterCatalog? encounters = null,
        Func<DpsReport, IReadOnlyDictionary<int, RowTier>>? tierOf = null,
        IReadOnlyDictionary<DpsReport, BattleHistoryItem>? known = null)
    {
        EncounterCatalog catalog = encounters ?? EncounterCatalog.Empty;
        var items = new List<BattleHistoryItem>();
        foreach ((int index, DpsReport report) in battles)
        {
            if (report.BattleEnd - report.BattleStart <= 0)
            {
                continue;
            }

            items.Add(known?.GetValueOrDefault(report) is { } had ? had with { Index = index } : One(index, report, catalog, tierOf));
        }

        items.Reverse(); // 저장소는 오래된 것이 먼저다
        return items;
    }

    private static BattleHistoryItem One(
        int index, DpsReport report, EncounterCatalog catalog, Func<DpsReport, IReadOnlyDictionary<int, RowTier>>? tierOf)
    {
        Mob? mob = report.Target?.Mob;
        string name = "알 수 없음";
        string? dungeon = null, variant = null;
        if (mob != null)
        {
            // 시련은 모든 단계가 같은 몹 코드를 쓴다. 단계는 리포트에 얼려 둔 값에만 있다.
            (name, variant, _) = catalog.DisplayParts(
                mob.Code, mob.Name, report.TrialDifficulty.IsTrial ? report.TrialDifficulty.Label : null);
            dungeon = catalog.Lookup(mob.Code)?.DungeonName; // 난이도가 나뉘지 않는 던전에는 DisplayParts 가 던전을 주지 않는다
        }

        bool boss = mob is { Boss: true, IsDummy: false };
        BattlePartyRow? me = report.ExecutorId == 0 ? null : Party(report).FirstOrDefault(r => r.IsSelf);
        (BattleOutcome outcome, int remain) = boss ? OutcomeOf(report.Target!) : default;
        return new BattleHistoryItem(
            index, report, name, boss, mob?.IsDummy ?? false, dungeon, variant,
            Men: report.Contributors.Count,
            BattleTimeMs: report.BattleEnd - report.BattleStart,
            BattleStartMs: report.BattleStart,
            SelfUid: me?.Uid ?? 0,
            MyDps: me?.Dps,
            MyContribution: me?.Contribution,
            MyRank: me?.Rank,
            outcome, remain,
            Tier: boss && me != null && tierOf?.Invoke(report) is { } tiers && tiers.TryGetValue(me.Uid, out RowTier tier)
                  && tier is { TierRank: > 0, BattleTopPercent: not null } ? tier : null);
    }

    /// <summary>얼려 둔 남은 체력은 그 전투에서 본 가장 낮은 값이다. 전멸 뒤에 보스가 회복한 것은 섞이지 않는다.</summary>
    private static (BattleOutcome Outcome, int RemainPercent) OutcomeOf(MobInfo target) =>
        target.MaxHp <= 0 ? (BattleOutcome.Unknown, 0)
        : target.RemainHp <= 0 ? (BattleOutcome.Killed, 0)
        // 1% 아래로 남은 전투가 "미처치 0%"로 보이지 않게 한다.
        : (BattleOutcome.Survived, (int)Math.Clamp(Math.Round(100.0 * target.RemainHp / target.MaxHp), 1, 100));

    /// <summary>그 전투의 사람들, DPS 높은 순. 미터가 이 기록을 띄울 때와 같은 사람들이다(이름을 못 얻은 사람은 빠진다).
    /// 아무도 이름이 없으면 전부 준다.</summary>
    public static IReadOnlyList<BattlePartyRow> Party(DpsReport report)
    {
        // 본인이 등록된 번호가 아닌 번호로 싸운 기록은, 그때 파티에 적혀 있던 본인으로 되찾는다.
        User? self = report.ExecutorId == 0 ? null : report.PartySnapshot.FirstOrDefault(u => u.Id == report.ExecutorId);
        IReadOnlyList<OverlayRowBuilder.Row> rows = OverlayRowBuilder.Build(
            report, [], liveSelfId: 0, useTotalDamage: false, showPreCombatRoster: false, out _, topN: int.MaxValue,
            selfNickname: self?.Nickname, selfServer: self?.Server ?? 0, selfJob: self?.Job, selfPower: self?.Power ?? 0);
        if (rows.Count > 0)
        {
            return rows.Select(r => new BattlePartyRow(
                r.Uid, r.Rank, r.User?.Nickname, r.User?.Job, r.Info.Dps, r.Info.Contribution, r.IsSelf)).ToList();
        }

        return report.Information.OrderByDescending(kv => kv.Value.Dps)
            .Select((kv, i) => new BattlePartyRow(
                kv.Key, i + 1, null, report.Contributors.FirstOrDefault(c => c.Id == kv.Key)?.Job, kv.Value.Dps, kv.Value.Contribution,
                IsSelf: report.ExecutorId != 0 && kv.Key == report.ExecutorId))
            .ToList();
    }

    /// <summary>패널 탭 하나. 허수아비 런은 진짜 전투와 성격이 달라(같은 대상, 고정 길이, 반복) 한 목록에
    /// 섞이면 둘 다 읽기 어렵다.</summary>
    public enum Tab
    {
        Battle,
        Dummy,
    }

    public static IReadOnlyList<BattleHistoryItem> Filter(IReadOnlyList<BattleHistoryItem> items, Tab tab) =>
        items.Where(i => i.IsDummy == (tab == Tab.Dummy)).ToList();

    public static IReadOnlyList<BattleDay> ByDay(IReadOnlyList<BattleHistoryItem> items, DateTimeOffset now) =>
        items.GroupBy(i => At(i, now).Date)
            .Select(g => new BattleDay(DayLabel(g.Key, now.Date, weekday: true), g.ToList())).ToList();

    /// <summary>"21:30".</summary>
    public static string TimeText(BattleHistoryItem item, DateTimeOffset now) =>
        At(item, now).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"오늘 21:30", "12월 31일 20:05".</summary>
    public static string WhenText(BattleHistoryItem item, DateTimeOffset now) =>
        $"{DayLabel(At(item, now).Date, now.Date, weekday: false)} {TimeText(item, now)}";

    /// <summary>"4:52".</summary>
    public static string DurationText(long ms) => $"{ms / 60_000}:{ms / 1000 % 60:00}";

    /// <summary>목록의 내 DPS. 미터의 줄여 쓰기처럼 올리지 않고 버린다.</summary>
    public static string ShortDps(double? dps) => dps switch
    {
        null => "–",
        >= 1_000_000_000 => (Math.Truncate(dps.Value / 10_000_000) / 100).ToString("0.00", CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (Math.Truncate(dps.Value / 10_000) / 100).ToString("0.00", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (Math.Truncate(dps.Value / 100) / 10).ToString("0.0", CultureInfo.InvariantCulture) + "K",
        _ => FullDps(dps),
    };

    public static string FullDps(double? dps) =>
        dps is { } value ? Math.Truncate(value).ToString("N0", CultureInfo.InvariantCulture) : "–";

    private static DateTimeOffset At(BattleHistoryItem item, DateTimeOffset now) =>
        DateTimeOffset.FromUnixTimeMilliseconds(item.BattleStartMs).ToOffset(now.Offset);

    private static string DayLabel(DateTime day, DateTime today, bool weekday) => (today - day).Days switch
    {
        0 => "오늘",
        1 => "어제",
        // 이 앱은 언어 자료 없이 돌아서(InvariantGlobalization) 요일 이름을 물을 수 없다.
        _ => $"{day.Month}월 {day.Day}일{(weekday ? $" ({"일월화수목금토"[(int)day.DayOfWeek]})" : string.Empty)}",
    };
}
