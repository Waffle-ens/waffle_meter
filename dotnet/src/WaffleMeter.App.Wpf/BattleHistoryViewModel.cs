using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

public enum HistoryTab
{
    Battle,
    Dummy,
    Web,
}

/// <summary>목록의 날짜 줄. 고를 수 없다.</summary>
public sealed record BattleDayRow(string Label, string CountText);

/// <summary>목록의 기록 한 줄.</summary>
public sealed class BattleRow(BattleHistoryItem item, DateTimeOffset now, bool isBest, Brush? tierInk) : INotifyPropertyChanged
{
    private bool _isShown;

    public event PropertyChangedEventHandler? PropertyChanged;

    public BattleHistoryItem Item { get; } = item;
    public string Name => Item.MobName;
    public string Tag => Item.Tag;

    /// <summary>난이도가 없어 던전 이름을 대신 적었다. 길 수 있으니 보스 이름에 자리를 내준다.</summary>
    public bool IsTagPlace => !Item.IsDummy && Item.Difficulty.Length == 0;
    public string DpsText { get; } = BattleHistory.ShortDps(item.MyDps);
    public string Meta { get; } = string.Join(" · ", new[]
    {
        BattleHistory.TimeText(item, now), BattleHistory.DurationText(item.BattleTimeMs), !item.IsDummy && item.Men > 1 ? $"{item.Men}인" : null,
    }.Where(t => t != null));

    public bool IsKilled => Item.Outcome == BattleOutcome.Killed;
    public string WipeText { get; } = item.Outcome == BattleOutcome.Survived ? $"미처치 {item.RemainPercent}%" : string.Empty;
    public bool IsBest { get; } = isBest;
    public string TierText { get; } = item.Tier is { } t
        ? $"{BattlePreview.TierName(t)} {BattlePreview.Percent(t.BattleTopPercent!.Value)}" : string.Empty;

    public Brush? TierInk { get; } = tierInk;

    /// <summary>미터에 떠 있는가.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (_isShown != value)
            {
                _isShown = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            }
        }
    }

    /// <summary>화면 낭독기가 읽을 말.</summary>
    public override string ToString() => string.Join(", ", new[]
    {
        Name, Tag, IsKilled ? "처치" : WipeText, IsShown ? "미터에 표시 중" : string.Empty, Meta, $"내 DPS {DpsText}", TierText, IsBest ? "최고" : string.Empty,
    }.Where(t => t.Length > 0));
}

/// <summary>미리보기의 파티 표 한 줄.</summary>
public sealed record BattlePartyLine(BattlePartyRow Row, string Name, double Share, Brush JobBrush)
{
    public string JobText { get; } = string.Join(" · ", new[] { Row.Job?.ClassName(), Row.IsSelf ? "나" : null }.Where(t => t != null));
    public string DpsText { get; } = BattleHistory.FullDps(Row.Dps);
    public string ContributionText { get; } = BattlePreview.Percent(Row.Contribution);

    /// <summary>막대의 채운 칸과 남은 칸. 맨 윗줄이 가득 찬다.</summary>
    public GridLength Filled { get; } = new(Share, GridUnitType.Star);

    public GridLength Rest { get; } = new(1 - Share, GridUnitType.Star);

    public string Spoken => $"{Row.Rank}위 {Name} {JobText} DPS {DpsText}, 기여도 {ContributionText}, 상세 열기";
}

/// <summary>고른 기록의 미리보기.</summary>
public sealed class BattlePreview
{
    public BattlePreview(BattleHistoryItem item, DateTimeOffset now, NameDisplay names, bool isLight, bool isShown, bool hasReplay)
    {
        Item = item;
        IsShown = isShown;
        HasReplay = hasReplay;
        Where = string.Join(" · ", new[] { item.IsDummy ? item.Tag : item.Place, BattleHistory.WhenText(item, now) }.Where(t => t.Length > 0));
        TierInk = TierPalette.TextInk(item.Tier?.TierRank ?? 0, isLight);
        IReadOnlyList<BattlePartyRow> party = BattleHistory.Party(item.Report);
        double top = Math.Max(1, party.Count > 0 ? party[0].Dps : 1);
        Party = party.Select(r => new BattlePartyLine(
            r,
            r.Name is { Length: > 0 } ? MeterFormat.DisplayName(r.Name, names, r.IsSelf) : $"플레이어 {r.Uid}",
            Math.Clamp(r.Dps / top, 0, 1),
            JoinPanelPalette.For(r.Job?.ClassName()).Accent)).ToList();
    }

    public BattleHistoryItem Item { get; }
    public string Name => Item.MobName;
    public string Where { get; }
    public bool IsKilled => Item.Outcome == BattleOutcome.Killed;
    public bool IsWiped => Item.Outcome == BattleOutcome.Survived;
    public string RemainText => $"{Item.RemainPercent}%";
    public GridLength RemainFilled => new(Item.RemainPercent, GridUnitType.Star);
    public GridLength RemainRest => new(100 - Item.RemainPercent, GridUnitType.Star);
    public string Duration => BattleHistory.DurationText(Item.BattleTimeMs);
    public string Dps => BattleHistory.FullDps(Item.MyDps);
    public string Contribution => Item.MyContribution is { } c ? Percent(c) : "–";
    public string RankText => Item is { Men: > 1, MyRank: { } rank } ? $" · {rank}위" : string.Empty;
    public string TierText => Item.Tier is { } t ? TierName(t) : "–";
    public string TierPercentText => Item.Tier is { } t ? $" 상위 {Percent(t.BattleTopPercent!.Value)}" : string.Empty;
    public Brush? TierInk { get; }
    public IReadOnlyList<BattlePartyLine> Party { get; }
    public bool IsShown { get; }
    public bool CanShow => !IsShown;
    public bool HasSelf => Item.SelfUid != 0;
    public bool HasReplay { get; }

    internal static string TierName(RowTier tier) => TierLadder.TierNames[tier.TierRank - 1];

    internal static string Percent(double value) => value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

/// <summary>보스 고르기의 한 칸. 「모든 보스」는 <see cref="Boss"/> 가 null 이다.</summary>
public sealed record BattleBossOption(string? Boss, string Label, string CountText)
{
    public override string ToString() => CountText.Length > 0 ? $"{Label} {CountText}" : Label;
}

/// <summary>전투 기록 패널. 기록은 소비 스레드가 넘긴 사본에서 만들고, 줄마다 그 전투의 리포트를 들고 있어 자료
/// 계층을 다시 읽지 않는다. UI 스레드에서만 쓴다.</summary>
public sealed class BattleHistoryViewModel : INotifyPropertyChanged
{
    private static readonly BattleBossOption AllBosses = new(null, "모든 보스", string.Empty);

    private readonly EncounterCatalog _encounters;
    private readonly Func<bool> _isLight;
    private readonly Func<DateTimeOffset> _now;
    private List<(int Index, DpsReport Report)> _battles = [];
    private Dictionary<DpsReport, BattleHistoryItem> _known = new(ReferenceEqualityComparer.Instance);
    private object? _tierSource;
    private IReadOnlyList<BattleHistoryItem> _all = [], _tabItems = [], _shownItems = [];
    private BattleHistoryFilter _filter = new();
    private HistoryTab _tab;
    private BattleRow? _selected;
    private DpsReport? _onMeter;

    public BattleHistoryViewModel(
        MeterSettings settings, EncounterCatalog? encounters = null, Func<bool>? isLight = null, Func<DateTimeOffset>? now = null)
    {
        Settings = settings;
        _encounters = encounters ?? EncounterCatalog.Empty;
        _isLight = isLight ?? (() => false);
        _now = now ?? (() => DateTimeOffset.Now);
        settings.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MeterSettings.BattleHistoryLimit))
            {
                Raise(nameof(FooterRest));
                Raise(nameof(EmptyBody));
            }

            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName.StartsWith("NameDisplay", StringComparison.Ordinal))
            {
                RefreshPreview();
            }
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>이 기록을 미터에 띄운다.</summary>
    public event Action<DpsReport>? ShowRequested;

    /// <summary>이 기록에서 그 사람의 상세를 연다.</summary>
    public event Action<DpsReport, int>? DetailRequested;

    public event Action<DpsReport>? ReplayRequested;

    /// <summary>목록 바닥의 「변경」.</summary>
    public event Action? LimitRequested;

    /// <summary>리플레이가 남아 있는 전투인가. App 이 꽂는다. 고른 기록에만 묻는다 — 녹화 파일을 통째로 읽는다.</summary>
    public Func<DpsReport, bool>? HasReplay { get; set; }

    /// <summary>기록의 전투 등급과 그것을 매긴 자료. 자료가 바뀌면 등급을 다시 매긴다.</summary>
    public (Func<DpsReport, IReadOnlyDictionary<int, RowTier>> Of, Func<object?> Source)? Tiers { get; set; }

    /// <summary>「웹 기록」 탭.</summary>
    public WebBattlesViewModel? Web { get; init; }

    /// <summary>패널이 쓰는 글꼴 바인딩용.</summary>
    public MeterSettings Settings { get; }

    /// <summary>들고 있는 기록 전부.</summary>
    public IEnumerable<DpsReport> Reports => _battles.Select(b => b.Report);

    public HistoryTab Tab
    {
        get => _tab;
        set
        {
            if (_tab != value)
            {
                _tab = value;
                if (value == HistoryTab.Web)
                {
                    Web?.Open();
                    RaiseAll();
                }
                else
                {
                    Show(keep: _selected?.Item.Report);
                }
            }
        }
    }

    // 라디오 단추는 풀릴 때도 false 를 밀어 넣는다. 켜질 때만 듣는다.
    public bool IsBattleTab { get => _tab == HistoryTab.Battle; set { if (value) { Tab = HistoryTab.Battle; } } }
    public bool IsDummyTab { get => _tab == HistoryTab.Dummy; set { if (value) { Tab = HistoryTab.Dummy; } } }
    public bool IsWebTab { get => _tab == HistoryTab.Web; set { if (value) { Tab = HistoryTab.Web; } } }

    public int BattleCount { get; private set; }
    public int DummyCount { get; private set; }

    /// <summary>날짜 줄(<see cref="BattleDayRow"/>)과 기록 줄(<see cref="BattleRow"/>)이 섞인 목록.</summary>
    public IReadOnlyList<object> Rows { get; private set; } = [];

    public IReadOnlyList<BattleBossOption> Bosses { get; private set; } = [AllBosses];
    public BattlePreview? Preview { get; private set; }

    public bool CanFilter => _tab == HistoryTab.Battle && BattleCount > 0;
    public bool IsFiltered => _tab == HistoryTab.Battle && _filter.IsActive;
    public bool IsBossPicked => _filter.Boss != null;
    public bool HasRows => _tab != HistoryTab.Web && Rows.Count > 0;
    public bool IsEmpty => _tab != HistoryTab.Web && _tabItems.Count == 0;
    public bool IsNoMatch => _tab != HistoryTab.Web && _tabItems.Count > 0 && Rows.Count == 0;
    public string EmptyTitle => _tab == HistoryTab.Dummy ? "아직 허수아비 기록이 없습니다" : "아직 전투 기록이 없습니다";
    public string EmptyBody =>
        (_tab == HistoryTab.Dummy ? "허수아비 측정을 마치면 여기에 쌓입니다." : "보스나 몬스터와 전투를 마치면 여기에 쌓입니다.")
        + $"\n최근 {Settings.BattleHistoryLimit}개까지 남고, 개수는 설정에서 바꿀 수 있습니다.";

    public string FooterCount => _shownItems.Count.ToString(CultureInfo.InvariantCulture);
    public string FooterRest => IsFiltered ? $" / {_tabItems.Count}전" : $" / {Settings.BattleHistoryLimit} · 오래된 기록부터 지워집니다";
    public string FooterAction => IsFiltered ? "조건 지우기" : "변경";

    public BattleBossOption Boss
    {
        get => Bosses.FirstOrDefault(b => b.Boss == _filter.Boss) ?? Bosses[0];
        set
        {
            if (value is not null && value.Boss != _filter.Boss) // 목록을 갈아 끼울 때 콤보가 null 을 밀어 넣는다
            {
                _filter = _filter with { Boss = value.Boss };
                Show(keep: _selected?.Item.Report);
            }
        }
    }

    public string Search
    {
        get => _filter.Search;
        set
        {
            if (value != _filter.Search)
            {
                _filter = _filter with { Search = value };
                Show(keep: _selected?.Item.Report);
            }
        }
    }

    public BattleRow? Selected
    {
        get => _selected;
        set
        {
            if (value is not null && value != _selected)
            {
                _selected = value;
                Raise(nameof(Selected));
                RefreshPreview();
            }
        }
    }

    /// <summary>저장된 기록이 바뀌었다.</summary>
    public void SetBattles(List<(int Index, DpsReport Report)> battles)
    {
        _battles = battles;
        Rebuild();
    }

    /// <summary>미터에 떠 있는 기록. 라이브로 돌아가면 null.</summary>
    public void SetOnMeter(DpsReport? report)
    {
        if (ReferenceEquals(_onMeter, report))
        {
            return;
        }

        _onMeter = report;
        foreach (BattleRow row in Rows.OfType<BattleRow>())
        {
            row.IsShown = ReferenceEquals(row.Item.Report, report);
        }

        RefreshPreview();
    }

    /// <summary>패널을 연다. 미터에 떠 있는 기록을, 없으면 맨 위 기록을 고른다.</summary>
    public void Open()
    {
        if (_tab == HistoryTab.Web)
        {
            _tab = HistoryTab.Battle; // 웹은 탭을 눌렀을 때만 부른다
        }

        if (_onMeter is { } on)
        {
            _tab = on.Target?.Mob.IsDummy == true ? HistoryTab.Dummy : HistoryTab.Battle;
        }

        _selected = null;
        Rebuild(); // 「오늘」이 날짜를 넘겼을 수 있고, 등급 자료가 그사이 왔을 수 있다
    }

    /// <summary>패널을 닫았다. 조건은 남기지 않는다.</summary>
    public void Close()
    {
        ClearFilter();
        Web?.ResetFilter();
    }

    /// <summary>스킨이 바뀌었다. 등급 글자색이 밝은 스킨과 어두운 스킨에서 다르다.</summary>
    public void Restyle()
    {
        Show(keep: _selected?.Item.Report);
        Web?.Restyle();
    }

    public void ClearFilter()
    {
        _filter = new();
        Show(keep: _selected?.Item.Report);
    }

    public void RunFooterAction()
    {
        if (IsFiltered)
        {
            ClearFilter();
        }
        else
        {
            LimitRequested?.Invoke();
        }
    }

    public void ShowOnMeter()
    {
        if (_selected is { IsShown: false } row)
        {
            ShowRequested?.Invoke(row.Item.Report);
        }
    }

    public void OpenDetail(int? uid = null)
    {
        if (_selected is { } row && (uid ?? row.Item.SelfUid) is var who and not 0)
        {
            DetailRequested?.Invoke(row.Item.Report, who);
        }
    }

    public void OpenReplay()
    {
        if (_selected is { } row)
        {
            ReplayRequested?.Invoke(row.Item.Report);
        }
    }

    private void Rebuild()
    {
        object? source = Tiers?.Source();
        if (!ReferenceEquals(source, _tierSource))
        {
            _tierSource = source;
            _known.Clear();
        }

        _all = BattleHistory.Build(_battles, _encounters, Tiers?.Of, _known);
        _known = _all.ToDictionary(i => i.Report, i => i, (IEqualityComparer<DpsReport>)ReferenceEqualityComparer.Instance);
        Show(keep: _selected?.Item.Report);
    }

    private void Show(DpsReport? keep)
    {
        DateTimeOffset now = _now();
        bool light = _isLight();
        IReadOnlyList<BattleHistoryItem> battles = BattleHistory.Filter(_all, BattleHistory.Tab.Battle);
        BattleCount = battles.Count;
        DummyCount = _all.Count - battles.Count;
        Bosses = [AllBosses, .. BattleHistoryFilter.Bosses(battles).Select(b => new BattleBossOption(b.Name, b.Name, $"{b.Count}"))];
        if (Boss.Boss != _filter.Boss)
        {
            _filter = _filter with { Boss = null }; // 고른 보스의 기록이 모두 지워졌다
        }

        _tabItems = _tab == HistoryTab.Dummy ? BattleHistory.Filter(_all, BattleHistory.Tab.Dummy) : battles;
        _shownItems = _tab == HistoryTab.Dummy ? _tabItems : _filter.Apply(_tabItems);
        BattleHistoryItem? best = _tab == HistoryTab.Dummy ? null : _filter.Best(_shownItems);
        var rows = new List<object>();
        foreach (BattleDay day in BattleHistory.ByDay(_shownItems, now))
        {
            rows.Add(new BattleDayRow(day.Label, $"{day.Items.Count}전"));
            rows.AddRange(day.Items.Select(i => new BattleRow(i, now, ReferenceEquals(i, best), TierPalette.TextInk(i.Tier?.TierRank ?? 0, light))
            {
                IsShown = ReferenceEquals(i.Report, _onMeter),
            }));
        }

        Rows = rows;
        IEnumerable<BattleRow> found = rows.OfType<BattleRow>();
        _selected = found.FirstOrDefault(r => ReferenceEquals(r.Item.Report, keep)) ?? found.FirstOrDefault(r => r.IsShown) ?? found.FirstOrDefault();
        Preview = MakePreview();
        RaiseAll();
    }

    private void RefreshPreview()
    {
        Preview = MakePreview();
        Raise(nameof(Preview));
    }

    private BattlePreview? MakePreview() =>
        _selected is not { } row ? null
            : new BattlePreview(row.Item, _now(), Settings.NameDisplayMode, _isLight(), row.IsShown, HasReplay?.Invoke(row.Item.Report) == true);

    private void RaiseAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); // 한 번에 다 바뀐다
        // 고른 것은 목록이 바뀐 뒤에 한 번 더 알린다. 먼저 읽히면 옛 목록에 없는 값이라 선택이 비어 버린다.
        Raise(nameof(Boss));
        Raise(nameof(Selected));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
