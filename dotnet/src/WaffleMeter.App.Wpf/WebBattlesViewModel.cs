using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Stats;

namespace WaffleMeter.App.Wpf;

/// <summary>고를 수 있는 내 캐릭터 하나. <see cref="Label"/> 은 「아이디 표기」가 적용된 표시용이다.</summary>
public sealed record WebBattlesCharacter(string Hash, string Label);

/// <summary>기간 알약 하나.</summary>
public sealed class WebBattlesPeriod(string label, int days, Action<int> pick)
{
    public string Label { get; } = label;
    public int Days { get; } = days;

    /// <summary>처음에 눌려 있는 알약.</summary>
    public bool IsChecked { get; set; } = days == MyBattlesService.Days;

    public void Pick() => pick(Days);
}

public sealed record WebBattlesRow(MyBattleRow Text, Brush? TierInk)
{
    public Visibility PlaceVisibility => Text.Place.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>화면 낭독기가 한 줄로 읽을 말.</summary>
    public string Spoken => $"{Text.When} {Text.Boss} {Text.Place} DPS {Text.Dps}, 웹 상세 열기";
}

/// <summary>
/// 전투 기록 패널의 「웹 기록」 탭. 목록은 <see cref="MyBattlesService"/> 가 받아 오고, 여기는 고른 조건으로 거르기만 한다 — 조건을
/// 바꿔도 웹을 다시 부르지 않는다. UI 스레드에서만 쓴다.
/// </summary>
public sealed class WebBattlesViewModel : INotifyPropertyChanged
{
    private const string AllDungeons = "모든 던전";

    private readonly MyBattlesService _service;
    private readonly Func<IReadOnlyList<WebBattlesCharacter>> _characters;
    private readonly Func<bool> _isLight;
    private readonly Func<DateTimeOffset> _now;
    private readonly DispatcherTimer _hold = new();
    private MyBattlesResult _result = new([], false);
    private MyBattlesFilter _filter = new();
    private WebBattlesCharacter? _character;
    private bool _loading;
    private bool _opened;
    private int _request;

    public WebBattlesViewModel(
        MyBattlesService service, Func<IReadOnlyList<WebBattlesCharacter>> characters, Func<bool> isLight,
        Func<DateTimeOffset>? now = null)
    {
        _service = service;
        _characters = characters;
        _isLight = isLight;
        _now = now ?? (() => DateTimeOffset.Now);
        Periods = [new("오늘", 1, SetDays), new("7일", 7, SetDays), new("30일", MyBattlesService.Days, SetDays)];
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            Raise(nameof(CanRefresh));
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>줄을 눌렀다(App 이 웹 상세를 연다).</summary>
    public event Action<MyBattle>? DetailRequested;

    public IReadOnlyList<WebBattlesPeriod> Periods { get; }
    public IReadOnlyList<WebBattlesCharacter> Characters { get; private set; } = [];
    public IReadOnlyList<string> Dungeons { get; private set; } = [AllDungeons];
    public IReadOnlyList<WebBattlesRow> Rows { get; private set; } = [];

    /// <summary>목록이 비었을 때 그 자리에 보일 말.</summary>
    public string EmptyText { get; private set; } = string.Empty;

    public string EmptyTitle => EmptyText.Split('\n')[0];

    public string EmptyBody => EmptyText.Length > EmptyTitle.Length ? EmptyText[(EmptyTitle.Length + 1)..] : string.Empty;

    public bool HasNoCharacter => Characters.Count == 0;

    /// <summary>받아 둔 목록 위에 보일 말(새로 받지 못한 이유).</summary>
    public string Notice { get; private set; } = string.Empty;

    public string CountText { get; private set; } = string.Empty;
    public Visibility EmptyVisibility => Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TableVisibility => Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>개수 뒤에 이어지는 말.</summary>
    public string FooterText => CountText.Length > 0
        ? " · 통계에 반영된 전투만 최근 30일까지 보입니다. 줄을 누르면 웹에서 자세히 봅니다"
        : "통계에 반영된 전투만 최근 30일까지 보입니다";

    public Visibility NoticeVisibility => Notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MoreVisibility => _result.HasMore ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>「조건 지우기」는 조건 때문에 비었을 때만 보인다.</summary>
    public Visibility ClearVisibility =>
        Rows.Count == 0 && _filter.IsActive && _result.Battles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool CanRefresh => !_loading && !_hold.IsEnabled && _character != null;

    public WebBattlesCharacter? Character
    {
        get => _character;
        set
        {
            if (value is null || value == _character)
            {
                return; // 목록을 갈아 끼울 때 콤보가 null 을 밀어 넣는다
            }

            _character = value;
            _filter = _filter with { Dungeon = null };
            _result = new([], false);
            Raise(nameof(Character));
            _ = Run(() => _service.Load(value.Hash));
        }
    }

    public string Dungeon
    {
        get => _filter.Dungeon ?? AllDungeons;
        set
        {
            if (value is not null && value != Dungeon)
            {
                _filter = _filter with { Dungeon = value == AllDungeons ? null : value };
                Show();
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
                Show();
            }
        }
    }

    /// <summary>탭을 눌렀다. 처음이거나 그사이 동의한 캐릭터가 달라졌을 때만 부른다.</summary>
    public void Open()
    {
        if (!_opened || !_characters().Select(c => c.Hash).SequenceEqual(Characters.Select(c => c.Hash)))
        {
            _ = Reload();
        }
        else
        {
            Show(); // 「오늘」이 날짜를 넘겼을 수 있다
        }
    }

    /// <summary>동의를 철회했다. 아직 연 적이 없으면 부를 것이 없다.</summary>
    public void OnConsentWithdrawn()
    {
        if (_opened)
        {
            _ = Reload();
        }
    }

    /// <summary>패널을 닫았다. 고른 조건을 처음으로 되돌린다.</summary>
    public void ResetFilter()
    {
        _filter = new MyBattlesFilter();
        Show();
        ResetPeriods();
    }

    /// <summary>스킨이 바뀌었다. 등급 글자색을 다시 고른다.</summary>
    public void Restyle() => Show();

    /// <summary>캐릭터 목록을 다시 읽고 고른 캐릭터의 전투를 부른다.</summary>
    public Task Reload()
    {
        _opened = true;
        Characters = _characters();
        _character = Characters.FirstOrDefault(c => c.Hash == _character?.Hash) ?? Characters.FirstOrDefault();
        _result = new([], false);
        Raise(nameof(Characters));
        Raise(nameof(Character));
        if (_character is { } c)
        {
            return Run(() => _service.Load(c.Hash));
        }

        _request++;
        _loading = false;
        Show();
        return Task.CompletedTask;
    }

    public Task Refresh() => CanRefresh && _character is { } c ? Run(() => _service.Load(c.Hash, refresh: true)) : Task.CompletedTask;

    public Task More() => CanRefresh && _character is { } c ? Run(() => _service.More(c.Hash)) : Task.CompletedTask;

    public void ClearFilter()
    {
        _filter = new MyBattlesFilter(Days: _filter.Days);
        Raise(nameof(Search));
        if (_filter.Apply(_result.Battles, _now()).Count == 0)
        {
            _filter = new MyBattlesFilter();
        }

        Show();
        ResetPeriods();
    }

    private void ResetPeriods()
    {
        // 탭이 가려진 동안에는 알약이 없어 화면이 서로를 풀어 주지 못한다. 둘 다 눌린 채 나타나지 않게 여기서 맞춘다.
        foreach (WebBattlesPeriod period in Periods)
        {
            period.IsChecked = period.Days == _filter.Days;
        }

        PeriodsReset?.Invoke();
    }

    /// <summary>코드가 기간을 되돌렸다. 알약은 화면이 다시 그린다.</summary>
    public event Action? PeriodsReset;

    public void OpenDetail(WebBattlesRow row) => DetailRequested?.Invoke(row.Text.Battle);

    private void SetDays(int days)
    {
        if (days != _filter.Days)
        {
            _filter = _filter with { Days = days };
            Show();
        }
    }

    private async Task Run(Func<MyBattlesResult> work)
    {
        int mine = ++_request;
        _loading = true;
        Show();
        MyBattlesResult result = await Task.Run(work);
        if (mine != _request)
        {
            return; // 그사이 다른 캐릭터를 골랐다
        }

        _loading = false;
        _result = result;
        if (result is { Fault: MyBattlesFault.RateLimited, RetryAfterSeconds: > 0 })
        {
            _hold.Interval = TimeSpan.FromSeconds(result.RetryAfterSeconds);
            _hold.Start();
        }

        Dungeons = [AllDungeons, .. MyBattlesFilter.Dungeons(result.Battles)];
        if (!Dungeons.Contains(Dungeon))
        {
            _filter = _filter with { Dungeon = null };
        }

        Raise(nameof(Dungeons));
        Show();
    }

    private void Show()
    {
        DateTimeOffset now = _now();
        IReadOnlyList<MyBattle> found = _filter.Apply(_result.Battles, now);
        bool light = _isLight();
        Rows = found.Select(b => new WebBattlesRow(MyBattleRow.From(b, now), TierPalette.TextInk(b.BattleTier?.TierRank ?? 0, light))).ToList();
        string? fault = MyBattlesText.Notice(_result);
        bool any = _result.Battles.Count > 0;
        Notice = any ? fault ?? string.Empty : string.Empty;
        EmptyText = _character is null ? MyBattlesText.NoCharacter
            : any ? MyBattlesText.NoMatch
            : _loading ? MyBattlesText.Loading
            : fault ?? MyBattlesText.Empty;
        CountText = !any ? string.Empty
            : found.Count == _result.Battles.Count ? $"전투 {found.Count:N0}번"
            : $"전투 {_result.Battles.Count:N0}번 가운데 {found.Count:N0}번";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); // 한 번에 다 바뀐다
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
