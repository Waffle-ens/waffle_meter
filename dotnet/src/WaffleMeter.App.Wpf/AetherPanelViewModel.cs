using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// View model for the 컨텐츠 관리 panel — every character this install has seen, with the 오드 it was last
/// holding and its weekly 성역 clears (컨텐츠 tab), and its currencies (재화 관리 tab). Rows come from
/// <see cref="AetherRoster"/> (pure); this type only turns
/// them into bindable strings. UI-thread only; rebuilt each time the panel is opened and whenever the active
/// character's balance or a weekly counter changes while it is on screen.
/// </summary>
public sealed class AetherPanelViewModel : INotifyPropertyChanged
{
    public AetherPanelViewModel(MeterSettings settings) => Settings = settings;

    /// <summary>Exposed so the panel can bind the user's overlay font, like the other panels.</summary>
    public MeterSettings Settings { get; }

    public ObservableCollection<AetherRowViewModel> Rows { get; } = new();

    // ── 탭 ─────────────────────────────────────────────────────────────────────
    private AetherPanelTab _selectedTab = AetherPanelTab.Content;

    /// <summary>보고 있는 탭. 진입점이 정해서 연다(<see cref="AetherPanelEntry"/>) — 오드 배지·트레이·'컨텐츠
    /// 관리' 단축키는 컨텐츠, '재화 관리' 단축키는 재화 관리. 열린 뒤에는 탭 알약으로 자유롭게 오간다.</summary>
    public AetherPanelTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (_selectedTab == value)
            {
                return;
            }

            _selectedTab = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedTab)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsContentTab)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrencyTab)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ContentTabVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrencyTabVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SummaryText)));
        }
    }

    /// <summary>탭 알약의 IsChecked 바인딩. RadioButton 은 해제될 때도 false 를 밀어 넣으므로 참일 때만 반응한다
    /// (전투 기록 패널의 IsBattleTab 과 같은 규칙).</summary>
    public bool IsContentTab
    {
        get => _selectedTab == AetherPanelTab.Content;
        set
        {
            if (value)
            {
                SelectedTab = AetherPanelTab.Content;
            }
        }
    }

    public bool IsCurrencyTab
    {
        get => _selectedTab == AetherPanelTab.Currency;
        set
        {
            if (value)
            {
                SelectedTab = AetherPanelTab.Currency;
            }
        }
    }

    public Visibility ContentTabVisibility =>
        _selectedTab == AetherPanelTab.Content ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CurrencyTabVisibility =>
        _selectedTab == AetherPanelTab.Currency ? Visibility.Visible : Visibility.Collapsed;

    // ── 재화 관리 탭 ───────────────────────────────────────────────────────────
    /// <summary>재화 관리 탭의 캐릭터 줄. <see cref="Rows"/> 와 같은 행에서 같은 순서로 만든다 — 두 탭이 다른
    /// 캐릭터 목록을 보여 주면 한쪽에서 지운(✕) 캐릭터가 다른 쪽에 남는다.</summary>
    public ObservableCollection<CurrencyRowViewModel> CurrencyRows { get; } = new();

    private IReadOnlyList<AetherRosterRow> _lastRows = [];
    private IReadOnlyList<ServerKinaLine> _lastServerKina = [];

    private Visibility _currencyEmptyVisibility = Visibility.Visible;

    /// <summary>재화가 하나도 기록돼 있지 않을 때의 안내. 그때는 대시만 찍힌 줄을 늘어놓지 않는다.</summary>
    public Visibility CurrencyEmptyVisibility { get => _currencyEmptyVisibility; private set => Set(ref _currencyEmptyVisibility, value); }

    private Visibility _currencyListVisibility = Visibility.Collapsed;
    public Visibility CurrencyListVisibility { get => _currencyListVisibility; private set => Set(ref _currencyListVisibility, value); }

    private void UpdateCurrencyEmpty()
    {
        bool any = CurrencyRoster.AnyOnFile(_lastRows, _lastServerKina);
        CurrencyEmptyVisibility = any ? Visibility.Collapsed : Visibility.Visible;
        CurrencyListVisibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>One 총 키나 line per server (see <see cref="CurrencyRoster.ServerKina"/>), shown under the list.</summary>
    public ObservableCollection<ServerKinaViewModel> ServerKina { get; } = new();

    private Visibility _serverKinaVisibility = Visibility.Collapsed;
    public Visibility ServerKinaVisibility { get => _serverKinaVisibility; private set => Set(ref _serverKinaVisibility, value); }

    /// <summary>Replace the 총 키나 lines. Kept apart from <see cref="SetRows"/> because the corridor clock rebuilds
    /// the rows once a second while a visit runs, and that has nothing to do with kinah.</summary>
    public void SetServerKina(IReadOnlyList<ServerKinaLine> lines)
    {
        ServerKina.Clear();
        foreach (ServerKinaLine line in lines)
        {
            ServerKina.Add(new ServerKinaViewModel(line, lines, _expandedKina.Contains(ServerKinaViewModel.KeyOf(line))));
        }

        ServerKinaVisibility = ServerKina.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _lastServerKina = lines;
        UpdateCurrencyEmpty();
    }

    /// <summary>Which account lines are unfolded, by <see cref="ServerKinaViewModel.KeyOf"/> — kept here because the
    /// lines are rebuilt on every refresh, and a correction refreshes them.</summary>
    private readonly HashSet<string> _expandedKina = new(StringComparer.Ordinal);

    /// <summary>An account line was clicked: unfold it into its characters (or fold it back). Only account lines —
    /// a server split between two accounts — unfold; a one-account line has nothing to correct.</summary>
    public void ToggleServerKina(ServerKinaViewModel line)
    {
        if (!line.Expandable)
        {
            return;
        }

        if (!_expandedKina.Remove(line.Key))
        {
            _expandedKina.Add(line.Key);
        }

        SetServerKina(_lastServerKina);
    }

    /// <summary>Raised when the user moves a character between accounts from an unfolded 총 키나 line:
    /// <c>(identityHash, move)</c>. App records it as a manual placement (or hands it back) and refreshes.</summary>
    public event Action<string, AccountMove>? AccountMoveRequested;

    public void RequestAccountMove(AccountMoveViewModel move)
    {
        if (!string.IsNullOrWhiteSpace(move.IdentityHash))
        {
            AccountMoveRequested?.Invoke(move.IdentityHash, move.Move);
        }
    }

    /// <summary>Raised when a row's ✕ is clicked, with that character's identity hash (App forgets it and
    /// refreshes). The list is the only place a remembered character can be dropped — a renamed character
    /// keeps its old hash forever otherwise, since the key is a hash of (server, nickname).</summary>
    public event Action<string>? RemoveRequested;

    public void RequestRemove(string identityHash)
    {
        if (!string.IsNullOrWhiteSpace(identityHash))
        {
            RemoveRequested?.Invoke(identityHash);
        }
    }

    /// <summary>Raised when a weekly counter chip is clicked, with <c>(identityHash, slug)</c>. The counter is
    /// normally the server's own value, but the meter only hears it while it is running — a raid cleared with
    /// the meter closed, or before it was installed, would read as un-cleared until that character next logs
    /// in. Flipping it by hand is the escape hatch; the next broadcast still wins.</summary>
    public event Action<string, string>? WeeklyToggleRequested;

    public void RequestWeeklyToggle(string identityHash, string slug)
    {
        if (!string.IsNullOrWhiteSpace(identityHash) && !string.IsNullOrWhiteSpace(slug))
        {
            WeeklyToggleRequested?.Invoke(identityHash, slug);
        }
    }

    private Visibility _emptyVisibility = Visibility.Visible;
    public Visibility EmptyVisibility { get => _emptyVisibility; private set => Set(ref _emptyVisibility, value); }

    private int _characterCount;
    private long _aetherTotal;

    /// <summary>머리줄 요약. 탭 줄 위라 두 탭이 같이 보므로 탭마다 다르다(<see cref="AetherPanelSummary"/>) — 재화 관리
    /// 탭에서 오드 합계를 '합계'로 띄우면 키나 목록의 합계로 읽힌다.</summary>
    public string SummaryText => AetherPanelSummary.Format(_selectedTab, _characterCount, _aetherTotal);

    /// <summary>Advance only the corridor clocks, leaving the row objects (and therefore the scroll position,
    /// hover state and any open tooltip) alone. Falls back to a full rebuild the moment the shape of the list
    /// stops matching — a corridor that ran out, or a character that appeared.</summary>
    public void UpdateCorridorTimes(IReadOnlyList<AetherRosterRow> rows)
    {
        if (rows.Count != Rows.Count)
        {
            SetRows(rows);
            return;
        }

        for (int i = 0; i < rows.Count; i++)
        {
            AetherRowViewModel row = Rows[i];
            IReadOnlyList<AbyssCorridorCell> cells = rows[i].CorridorCells;
            if (!string.Equals(row.IdentityHash, rows[i].IdentityHash, StringComparison.Ordinal)
                || cells.Count != row.Corridors.Count)
            {
                SetRows(rows);
                return;
            }

            for (int c = 0; c < cells.Count; c++)
            {
                if (!row.Corridors[c].TryAdvance(cells[c]))
                {
                    SetRows(rows);
                    return;
                }
            }
        }
    }

    public void SetRows(IReadOnlyList<AetherRosterRow> rows)
    {
        Rows.Clear();
        CurrencyRows.Clear();
        foreach (AetherRosterRow row in rows)
        {
            Rows.Add(new AetherRowViewModel(row));
            CurrencyRows.Add(new CurrencyRowViewModel(row));
        }

        _lastRows = rows;
        UpdateCurrencyEmpty();

        EmptyVisibility = Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        long aetherTotal = rows.Sum(r => (long)r.Total);
        if (_characterCount != Rows.Count || _aetherTotal != aetherTotal)
        {
            _characterCount = Rows.Count;
            _aetherTotal = aetherTotal;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SummaryText)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>One weekly 성역 chip on a character row: the raid's icon and "남은/주간 지급" (1/1 → 0/1).</summary>
public sealed class WeeklyContentCellViewModel
{
    public WeeklyContentCellViewModel(string identityHash, WeeklyContentCell cell)
    {
        IdentityHash = identityHash;
        Slug = cell.Content.Slug;
        IconSource = "pack://application:,,,/WaffleMeter.App.Wpf;component/Icons/" + cell.Content.IconFile;
        CountText = string.Concat(
            cell.Remaining.ToString(CultureInfo.InvariantCulture), "/",
            cell.Grant.ToString(CultureInfo.InvariantCulture));

        Cleared = cell.Remaining <= 0;

        // Only the ICON recedes when a raid is done — the count stays fully legible. Dimming the whole chip
        // (as this did at first) makes a character who has cleared all three render as an empty row, which
        // reads as a bug rather than as the best possible state.
        IconOpacity = Cleared ? 0.5 : 1.0;

        string state = Cleared ? "이번 주 클리어함" : "이번 주 아직 안 잡음";
        string source = cell.Known ? string.Empty : "\n(기록 없음 — 이 캐릭터로 접속하면 실제 값으로 채워집니다)";
        ToolTip = $"{cell.Content.Name} · {state}{source}\n클릭: 클리어 여부 직접 변경";
    }

    public string IdentityHash { get; }
    public string Slug { get; }
    public string IconSource { get; }
    public string CountText { get; }
    public bool Cleared { get; }
    public double IconOpacity { get; }
    public string ToolTip { get; }
}

/// <summary>One entry/clear chip on a character row (악몽 · 각성전 · 에라쿠스 유적): the ticket icon and the count the
/// game shows, "기본(+추가)". Read-only — the value is the server's, carried forward over the recharges the client
/// table schedules since it was read.</summary>
public sealed class EntryTicketCellViewModel
{
    public EntryTicketCellViewModel(EntryTicketCell cell)
    {
        EntryTicketInfo t = cell.Ticket;
        IconSource = "pack://application:,,,/WaffleMeter.App.Wpf;component/Icons/" + t.IconFile;
        string count = cell.Bonus > 0
            ? string.Concat(cell.Base.ToString(CultureInfo.InvariantCulture), "(+", cell.Bonus.ToString(CultureInfo.InvariantCulture), ")")
            : cell.Base.ToString(CultureInfo.InvariantCulture);

        // "—" for never seen: a guess of "full" would be wrong for a character that spent them with the meter off.
        // "~" for a projected number, the same mark the corridor chips use for a value the server did not state.
        CountText = !cell.Known ? "—" : (cell.Projected ? "~" : string.Empty) + count;
        Empty = cell.Known && cell.Base + cell.Bonus <= 0;
        IconOpacity = !cell.Known || Empty ? 0.5 : 1.0;

        string rule = t.Weekly
            ? $"매주 수요일 05:00 기본 {t.BaseCap}회로 충전"
            : $"매일 05:00 기본 +{t.RechargeAmount} (최대 {t.BaseCap})";
        var tip = new System.Text.StringBuilder();
        tip.Append(t.Name);
        if (!cell.Known)
        {
            tip.Append(" · 기록 없음\n(이 캐릭터로 접속하면 실제 값으로 채워집니다)");
        }
        else
        {
            tip.Append("\n기본 ").Append(cell.Base.ToString(CultureInfo.InvariantCulture))
               .Append(" · 추가 ").Append(cell.Bonus.ToString(CultureInfo.InvariantCulture));
            tip.Append("\n마지막 확인").Append(CurrencyChipViewModel.Observed(cell.ObservedAtMs));
            if (cell.Projected)
            {
                tip.Append("\n그 뒤 자동 충전을 더한 추정치입니다 — 접속하면 실제 값으로 바뀝니다.");
            }
        }

        tip.Append('\n').Append(rule).Append(" · 추가 수량은 충전되지 않음");
        if (t.SharedPerAccount)
        {
            tip.Append(cell.FromSibling
                ? "\n같은 계정·서버의 캐릭터가 함께 씁니다 (같은 계정의 다른 캐릭터에서 확인한 값)"
                : "\n같은 계정·서버의 캐릭터가 함께 씁니다");
        }

        ToolTip = tip.ToString();
    }

    public string IconSource { get; }
    public string CountText { get; }
    public bool Empty { get; }
    public double IconOpacity { get; }
    public string ToolTip { get; }
}

/// <summary>One 어비스 회랑 chip on a character row: the corridor's name and its remaining 이용 시간 as "m:ss".
/// <para>Read-only, unlike the weekly chips. There is no hand-toggle because there is nothing sensible to toggle
/// to — the value is a clock the server stocks at 점령전, not a yes/no the user can restate.</para></summary>
public sealed class AbyssCorridorCellViewModel : INotifyPropertyChanged
{
    public AbyssCorridorCellViewModel(AbyssCorridorCell cell)
    {
        TicketId = cell.Corridor.TicketId;
        Name = cell.Corridor.ShortName;
        TierText = cell.Corridor.Tier == AbyssCorridorTier.Lower ? "하층"
            : cell.Corridor.Tier == AbyssCorridorTier.Middle ? "중층"
            : "거점";
        Spent = cell.Spent;
        Ticking = cell.Ticking;
        Inferred = cell.Inferred;

        // "~2:10". The tilde is the ONLY thing separating a corridor whose time was measured on this character
        // from one assumed full because a character beside it on the same server holds the artifact. It has to
        // live in the text: the three colour states are taken (measured / 진행 중 / 소진), and dimming a guess
        // would read as "spent", which is the opposite of what it says. Without any mark the panel can show a
        // 0:00 on the character that walked the corridor and 2:10 on the one beside it — true, but unreadable
        // as anything but a bug.
        TimeText = (cell.Inferred ? "~" : string.Empty) + FormatTime(cell.RemainingMs);

        // Only the label recedes when a corridor is used up — the clock stays legible, the same treatment the
        // weekly chips use so a character who has spent everything doesn't render as an empty row.
        NameOpacity = Spent ? 0.5 : 1.0;

        string state = Spent
            ? "이용 시간 모두 사용"
            : Ticking
                ? "지금 입장 중 — 남은 시간이 흐르는 중입니다"
                : cell.Inferred
                    ? $"남은 이용 시간 {FormatTime(cell.RemainingMs)} (추정)"
                    : $"남은 이용 시간 {TimeText}";

        // The tooltip says which way an inferred number can be wrong — only a corridor this character burned
        // while the meter was closed makes it too high — and what it takes to enter, since the side holding an
        // artifact says nothing about whether THIS character is geared for that layer.
        string source = cell.Inferred
            ? "\n이번 점령 주기에 우리 진영이 점령한 회랑입니다.\n이 캐릭터로는 아직 들어간 적이 없어 이용 시간이 그대로 남아 있는 것으로 보고 있습니다."
                + (cell.Corridor.Tier == AbyssCorridorTier.Middle
                    ? "\n입장 조건: 아이템 레벨 3000"
                    : cell.Corridor.Tier == AbyssCorridorTier.Lower ? "\n입장 조건: 아이템 레벨 1000" : string.Empty)
            : "\n(이 캐릭터가 실제로 받은 남은 이용 시간입니다)";
        ToolTip = $"{cell.Corridor.Tier switch
        {
            AbyssCorridorTier.Lower => "어비스 하층",
            AbyssCorridorTier.Middle => "어비스 중층",
            _ => "거점",
        }} · {cell.Corridor.Name} 아티팩트\n{state}{source}";
    }

    public int TicketId { get; }
    public string Name { get; }
    public string TierText { get; }

    private string _timeText = string.Empty;

    /// <summary>"m:ss". The only value on this panel that moves without a packet behind it, so it is the only
    /// one that is observable — the alternative, rebuilding the row list once a second for the 130 seconds of a
    /// visit, resets the scroll position and cancels whatever tooltip the user is reading.</summary>
    public string TimeText
    {
        get => _timeText;
        private set
        {
            if (!string.Equals(_timeText, value, StringComparison.Ordinal))
            {
                _timeText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TimeText)));
            }
        }
    }

    public bool Spent { get; }
    public bool Ticking { get; }

    /// <summary>Whether the number came from a same-server character rather than from this one. Shown as the
    /// "~" on <see cref="TimeText"/>, and checked by <see cref="TryAdvance"/> so a chip that stops being a
    /// guess rebuilds even when the value does not move (2:10 assumed → 2:10 measured).</summary>
    public bool Inferred { get; }

    public double NameOpacity { get; }
    public string ToolTip { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Advance the readout for a still-running clock. Returns false when the new cell is no longer the
    /// same thing (a different corridor, or one that has since been spent), which the caller reads as "the row
    /// list itself is out of date and has to be rebuilt".</summary>
    internal bool TryAdvance(AbyssCorridorCell cell)
    {
        if (cell.Corridor.TicketId != TicketId
            || cell.Spent != Spent
            || cell.Ticking != Ticking
            || cell.Inferred != Inferred)
        {
            return false;
        }

        TimeText = (Inferred ? "~" : string.Empty) + FormatTime(cell.RemainingMs);
        return true;
    }

    /// <summary>"2:10" / "0:54" / "0:00". Rounded UP so a corridor with 200 ms left still reads "0:01" rather
    /// than announcing "0:00" on a clock that has not actually run out.</summary>
    private static string FormatTime(long remainingMs)
    {
        long seconds = remainingMs <= 0 ? 0 : (remainingMs + 999) / 1000;
        return string.Concat(
            (seconds / 60).ToString(CultureInfo.InvariantCulture), ":",
            (seconds % 60).ToString("00", CultureInfo.InvariantCulture));
    }
}

/// <summary>One currency cell on a 재화 관리 row: the game's icon and the balance in Korean units ("3억 2,945만"),
/// the exact figure in the tooltip.</summary>
public sealed class CurrencyChipViewModel
{
    public CurrencyChipViewModel(CurrencyCell cell, CurrencyCell? characterStorage = null)
    {
        IconSource = "pack://application:,,,/WaffleMeter.App.Wpf;component/Icons/" + cell.Currency.IconFile;
        ValueText = cell.Count is { } count ? CurrencyFormat.Compact(count) : "—";

        // A balance never stated reads as a dash, not a zero — the character may well hold some; the meter has
        // simply not seen this character's items since it started watching.
        Opacity = cell.Known ? 1.0 : 0.45;

        string body = cell.Count is { } exact
            ? $"{cell.Currency.Name} {CurrencyFormat.Exact(exact)}{Observed(cell.ObservedAtMs)}"
            : $"{cell.Currency.Name} · 기록 없음\n(이 캐릭터로 접속하면 실제 값으로 채워집니다)";

        // 캐릭터 창고 kinah rides the tradeable kinah chip rather than taking a chip of its own — it is empty for
        // nearly everyone, and the row has no room for a permanent zero.
        if (characterStorage is { Count: long stored and > 0 })
        {
            body += $"\n캐릭터 창고 {CurrencyFormat.Exact(stored)}";
        }

        ToolTip = body;
    }

    public string IconSource { get; }
    public string ValueText { get; }
    public double Opacity { get; }
    public string ToolTip { get; }

    /// <summary>" (10-07 00:01 기준)" — when the server last stated this balance. Every row but the current one is
    /// a memory, so the age is part of the answer.</summary>
    internal static string Observed(long observedAtMs)
    {
        if (observedAtMs <= 0
            || observedAtMs < DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
            || observedAtMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return string.Empty; // a hand-edited settings file must not throw the panel down
        }

        return DateTimeOffset.FromUnixTimeMilliseconds(observedAtMs).ToLocalTime()
            .ToString(" (MM-dd HH:mm '기준')", CultureInfo.InvariantCulture);
    }
}

/// <summary>One 총 키나 line: a server's characters' own kinah plus its 서버 창고, counted once.</summary>
public sealed class ServerKinaViewModel
{
    /// <summary>A line's identity across refreshes: its server and account (or the unplaced share).</summary>
    public static string KeyOf(ServerKinaLine line) =>
        line.Server.ToString(CultureInfo.InvariantCulture) + "|" + (line.AccountGroupId ?? (line.AccountLabel is null ? "" : "-"));

    public ServerKinaViewModel(ServerKinaLine line) : this(line, [line], expanded: false)
    {
    }

    public ServerKinaViewModel(ServerKinaLine line, IReadOnlyList<ServerKinaLine> allLines, bool expanded)
    {
        Key = KeyOf(line);
        // An account line unfolds; so does a one-account line holding a character the user placed, so that placement
        // can always be handed back.
        Expandable = line.AccountLabel is not null || line.AccountMembers.Any(m => m.Manual);
        IsExpanded = Expandable && expanded;
        Glyph = !Expandable ? "" : IsExpanded ? "▾" : "▸";
        GlyphVisibility = Expandable ? Visibility.Visible : Visibility.Collapsed;
        MembersVisibility = IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        Members = IsExpanded
            ? line.AccountMembers
                .Select(m => new AccountMemberViewModel(m, CurrencyRoster.MovesFor(line, m, allLines)))
                .ToList()
            : [];

        string server = line.ServerLabel.Length > 0
            ? line.ServerLabel
            : line.Server.ToString(CultureInfo.InvariantCulture);
        // Two accounts on one server: each gets its own line, named "서버 · 계정 N".
        ServerText = line.AccountLabel is { } account ? server + " · " + account : server;
        // Split for the line itself: the server name may truncate at the minimum width, the account never — two
        // lines both reading "시엘 · …" could not be told apart (third review 2026-11-13).
        ServerNameText = server;
        AccountText = line.AccountLabel is { } label ? " · " + label : "";
        TotalText = CurrencyFormat.Compact(line.Total);
        // "창고" rather than "서버 창고" on the line: the line now also carries the account's 슈고 열쇠, and the tooltip
        // spells the warehouse out.
        StorageText = line.ServerStorage is { } storage ? "창고 " + CurrencyFormat.Compact(storage) : "창고 —";
        ShugoText = line.ShugoKey is { } key
            ? key.Bonus > 0
                ? $"{key.Base.ToString(CultureInfo.InvariantCulture)}(+{key.Bonus.ToString(CultureInfo.InvariantCulture)})"
                : key.Base.ToString(CultureInfo.InvariantCulture)
            : "—";

        long characters = line.Characters.Sum(c => c.Kina);
        var tip = new System.Text.StringBuilder();
        tip.Append(ServerText).Append(" 총 키나 ").Append(CurrencyFormat.Exact(line.Total));
        if (line.IsLowerBound)
        {
            tip.Append(" 이상"); // an unknown balance counts as nothing, so the real total can only be higher
        }

        int partial = 0;
        foreach (CharacterKina c in line.Characters)
        {
            tip.Append("\n  ").Append(c.Label).Append(' ').Append(CurrencyFormat.Exact(c.Kina));
            if (c.Partial)
            {
                // Half-known (a meter started mid-session learns balances one change at a time): the number is
                // what is known of this character, not all it holds.
                tip.Append(" (일부만 기록)");
                partial++;
            }

            tip.Append(CurrencyChipViewModel.Observed(c.ObservedAtMs));
        }

        tip.Append("\n  서버 창고 ")
           .Append(line.ServerStorage is { } s
               ? CurrencyFormat.Exact(s) + CurrencyChipViewModel.Observed(line.ServerStorageObservedAtMs)
               : line.IsUnplacedAccount ? "어느 계정 것인지 몰라 빼 두었습니다" : "기록 없음");
        tip.Append("\n  슈고 열쇠 ")
           .Append(line.ShugoKey is { } key2
               ? ShugoText + CurrencyChipViewModel.Observed(key2.ObservedAtMs)
               : line.IsUnplacedAccount ? "어느 계정 것인지 몰라 빼 두었습니다" : "기록 없음 — 이 계정으로 접속하면 채워집니다");
        tip.Append("\n= 캐릭터 키나 ").Append(CurrencyFormat.Exact(characters))
           .Append(" + 서버 창고 ").Append(CurrencyFormat.Exact(line.ServerStorage ?? 0));
        tip.Append(line.AccountLabel is null
            ? "\n\n캐릭터마다 키나(각인)·키나·캐릭터 창고 키나를 더하고, 서버 창고는 서버당 한 번만 더합니다."
            : "\n\n캐릭터마다 키나(각인)·키나·캐릭터 창고 키나를 더하고, 서버 창고는 계정마다 한 번만 더합니다.");
        if (line.IsUnplacedAccount)
        {
            tip.Append("\n이 서버에 계정이 둘 이상 있는데, 이 캐릭터들은 아직 어느 계정인지 모릅니다 — 다른 계정이거나")
               .Append("\n삭제·이름 변경된 캐릭터입니다. 그 계정으로 로그인하면(캐릭터 선택창) 자동으로 묶입니다.")
               .Append("\n줄을 누르면 캐릭터를 직접 계정에 넣을 수 있습니다.");
        }
        else if (line.AccountLabel is not null)
        {
            tip.Append("\n계정은 로그인할 때 받는 캐릭터 선택 목록으로 자동으로 나눕니다. 틀렸으면 줄을 눌러 고치세요.");
        }
        if (line.CharactersWithoutRecord > 0)
        {
            tip.Append("\n키나 기록이 없는 캐릭터 ").Append(line.CharactersWithoutRecord)
               .Append("명은 빠져 있습니다 — 그 캐릭터로 접속하면 채워집니다.");
        }

        if (partial > 0)
        {
            tip.Append("\n키나가 일부만 기록된 캐릭터 ").Append(partial)
               .Append("명은 기록된 만큼만 더했습니다 — 그 캐릭터로 접속하면 채워집니다.");
        }

        ToolTip = tip.ToString();
    }

    public string ServerText { get; }
    public string ServerNameText { get; }
    public string AccountText { get; }
    public string TotalText { get; }
    public string StorageText { get; }

    /// <summary>The account's 슈고 열쇠 as last seen ("14", "14(+30)"), or "—" when no character of it has been seen
    /// with one. Shown beside the 창고 — both are per account per server.</summary>
    public string ShugoText { get; }

    public string ToolTip { get; }

    public string Key { get; }
    public bool Expandable { get; }
    public bool IsExpanded { get; }
    public string Glyph { get; }
    public Visibility GlyphVisibility { get; }
    public Visibility MembersVisibility { get; }
    public IReadOnlyList<AccountMemberViewModel> Members { get; }
}

/// <summary>One character under an unfolded account line, with the moves it can make.</summary>
public sealed class AccountMemberViewModel
{
    public AccountMemberViewModel(AccountMember member, IReadOnlyList<AccountMove> moves)
    {
        Label = member.Label;
        ManualVisibility = member.Manual ? Visibility.Visible : Visibility.Collapsed;
        Moves = moves.Select(m => new AccountMoveViewModel(member.IdentityHash, m)).ToList();
    }

    public string Label { get; }

    /// <summary>A small "수동" tag: the user placed this character, so the next character-select list leaves it be.</summary>
    public Visibility ManualVisibility { get; }

    public IReadOnlyList<AccountMoveViewModel> Moves { get; }
}

/// <summary>One move button ("계정 2로", "새 계정으로 분리", "자동으로 되돌리기").</summary>
public sealed class AccountMoveViewModel
{
    public AccountMoveViewModel(string identityHash, AccountMove move)
    {
        IdentityHash = identityHash;
        Move = move;
    }

    public string IdentityHash { get; }
    public AccountMove Move { get; }
    public string Text => Move.Text;
}

/// <summary>One character on the 재화 관리 tab: its name, how old its balances are, and the five currency cells.
/// Read-only — forgetting a character is the 컨텐츠 tab's ✕, which drops its currency rows too.</summary>
public sealed class CurrencyRowViewModel
{
    public CurrencyRowViewModel(AetherRosterRow row)
    {
        IdentityHash = row.IdentityHash;
        Label = row.Label;
        CurrentBadgeVisibility = row.IsCurrent ? Visibility.Visible : Visibility.Collapsed;

        // The 캐릭터 창고 balance is folded into the tradeable kinah cell's tooltip rather than shown as a cell of
        // its own — it is empty for nearly everyone.
        CurrencyCell? characterStorage = CurrencyRoster.CharacterStorageOf(row);
        CurrencyChipViewModel Cell(CurrencyCell c) =>
            new(c, c.Currency.Slug == CurrencyCatalog.Kina ? characterStorage : null);

        // Two lines: the kinah pair, then the three point currencies. Kinah is the only balance that runs into
        // 억 ("13억 2,945만"), so it gets half the row per cell; the points never pass six digits and fit a third.
        IReadOnlyList<CurrencyCell> chips = CurrencyRoster.ChipCells(row);
        KinaCells = chips.Where(CurrencyRoster.IsKina).Select(Cell).ToList();
        PointCells = chips.Where(c => !CurrencyRoster.IsKina(c)).Select(Cell).ToList();

        // Every row but the current one is a memory, so its age sits beside the name — the same "12시간 전" the
        // 컨텐츠 tab gives the 오드, here counted from the newest balance the server stated for this character.
        long newest = CurrencyRoster.NewestObservedAtMs(row);
        SeenText = newest > 0 ? AetherRowViewModel.FormatSeen(newest) : "기록 없음";
        string observed = CurrencyChipViewModel.Observed(newest);
        SeenToolTip = newest > 0
            ? "마지막 재화 기록" + observed
            : "이 캐릭터의 재화가 아직 기록되지 않았습니다\n(이 캐릭터로 접속하면 실제 값으로 채워집니다)";
    }

    public string IdentityHash { get; }
    public string Label { get; }
    public Visibility CurrentBadgeVisibility { get; }

    /// <summary>키나(각인) · 키나 — the first line, two to a row.</summary>
    public IReadOnlyList<CurrencyChipViewModel> KinaCells { get; }

    /// <summary>어비스 포인트 · 몽환의 파편 · 극복의 증표 — the second line, three to a row.</summary>
    public IReadOnlyList<CurrencyChipViewModel> PointCells { get; }

    public string SeenText { get; }
    public string SeenToolTip { get; }
}

/// <summary>One character row in the 컨텐츠 관리 목록.</summary>
public sealed class AetherRowViewModel
{
    public AetherRowViewModel(AetherRosterRow row)
    {
        IdentityHash = row.IdentityHash;
        Weekly = row.WeeklyCells
            .Select(c => new WeeklyContentCellViewModel(row.IdentityHash, c))
            .ToList();
        Corridors = row.CorridorCells.Select(c => new AbyssCorridorCellViewModel(c)).ToList();
        Tickets = row.TicketCells.Select(c => new EntryTicketCellViewModel(c)).ToList();
        TicketsVisibility = Tickets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Three states, and the empty two are NOT the same. With the 점령 현황 broadcast on file the emptiness
        // is a fact about the abyss and may be stated as one; with only this character's login snapshot it is a
        // fact about our records, because a snapshot full of zeros also comes back from a character that has
        // not been to the abyss since the 점령전. Saying the wrong one tells the user their 진영 lost artifacts
        // it still holds.
        CorridorsVisibility = Corridors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CorridorsEmptyVisibility =
            Corridors.Count == 0 && row.CorridorsKnown ? Visibility.Visible : Visibility.Collapsed;
        CorridorsEmptyText = row.CorridorsConfirmed ? "점령한 어비스 회랑 없음" : "어비스 회랑 기록 없음";
        CorridorsEmptyToolTip = row.CorridorsConfirmed
            ? "이번 점령 주기에 이 캐릭터의 진영이 점령한 아티팩트가 없습니다.\n다음 점령전에서 아티팩트를 점령하면 회랑이 열립니다."
            : "아직 이 서버의 점령 현황을 받지 못했습니다.\n미터를 켜 둔 상태로 어비스에 한 번 들어가시면 점령한 회랑과 남은 이용 시간이 표시됩니다.\n같은 서버의 다른 캐릭터가 받아 온 현황도 함께 쓰입니다.";
        Label = row.Label;
        JobText = row.SubLabel;
        JobVisibility = row.SubLabel.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        BaseText = row.Base.ToString("N0", CultureInfo.InvariantCulture);
        BonusText = row.Bonus > 0 ? "+" + row.Bonus.ToString("N0", CultureInfo.InvariantCulture) : string.Empty;
        BonusVisibility = row.Bonus > 0 ? Visibility.Visible : Visibility.Collapsed;
        TotalText = row.Total.ToString("N0", CultureInfo.InvariantCulture);
        CurrentBadgeVisibility = row.IsCurrent ? Visibility.Visible : Visibility.Collapsed;
        SeenText = FormatSeen(row.SavedAtMs);
    }

    public string IdentityHash { get; }
    public IReadOnlyList<WeeklyContentCellViewModel> Weekly { get; }
    public IReadOnlyList<AbyssCorridorCellViewModel> Corridors { get; }
    public IReadOnlyList<EntryTicketCellViewModel> Tickets { get; }
    public Visibility TicketsVisibility { get; }
    public Visibility CorridorsVisibility { get; }
    public Visibility CorridorsEmptyVisibility { get; }
    public string CorridorsEmptyText { get; }
    public string CorridorsEmptyToolTip { get; }
    public string Label { get; }
    public string JobText { get; }
    public string RemoveTooltip => $"{Label} 기록 삭제";
    public Visibility JobVisibility { get; }
    public string BaseText { get; }
    public string BonusText { get; }
    public Visibility BonusVisibility { get; }
    public string TotalText { get; }
    public Visibility CurrentBadgeVisibility { get; }
    public string SeenText { get; }

    /// <summary>How stale this balance is. The packet only ever carries the ACTIVE character's 오드, so every
    /// row but the current one is a memory — saying how old it is, is the whole point.</summary>
    internal static string FormatSeen(long savedAtMs)
    {
        // The store parses any long that TryParse accepts, so a hand-edited settings file can carry a value
        // outside DateTimeOffset's range — which would throw here and take the whole list down.
        if (savedAtMs <= 0
            || savedAtMs < DateTimeOffset.MinValue.ToUnixTimeMilliseconds()
            || savedAtMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return string.Empty;
        }

        TimeSpan age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(savedAtMs);
        if (age < TimeSpan.Zero)
        {
            return "방금";
        }

        return age.TotalMinutes < 1 ? "방금"
            : age.TotalHours < 1 ? $"{(int)age.TotalMinutes}분 전"
            : age.TotalDays < 1 ? $"{(int)age.TotalHours}시간 전"
            : age.TotalDays < 30 ? $"{(int)age.TotalDays}일 전"
            : DateTimeOffset.FromUnixTimeMilliseconds(savedAtMs).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
