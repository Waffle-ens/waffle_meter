using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 상세창에서 여러 사람을 다루는 부분: 파티원 탭, 겹쳐 그리는 DPS 곡선과 범례, 가동률 비교와 공백 목록.
/// 사람을 바꿔도 창과 뷰모델은 그대로라 보던 탭·스크롤·고정한 시점·확대한 구간이 남는다.
/// </summary>
public sealed partial class DetailsViewModel
{
    // 어두운 스킨과 밝은 스킨에 맞춘 여덟 색. 이웃한 색끼리 색각 이상에서도 갈리는 순서라 자리를 바꾸면 안 된다.
    private static readonly Brush[] CurvePaletteDark = Palette(
        "#FF338CED", "#FFE76624", "#FF00A888", "#FFD28E05", "#FFE24D8B", "#FF0AAC23", "#FF9887EF", "#FFEB6263");
    private static readonly Brush[] CurvePaletteLight = Palette(
        "#FF257DE0", "#FFF47230", "#FF00B894", "#FFF2A600", "#FFEE7FAC", "#FF008A17", "#FF6A4CE2", "#FFEC4647");

    private readonly Func<IReadOnlyList<ShownPlayer>>? _shownPlayers;
    private readonly Brush[] _curvePalette;
    private readonly Dictionary<int, int> _colorSlots = new();
    private readonly HashSet<int> _hiddenCurves = [];
    private DpsReport? _shownReport;
    private long _comparedBattleStart = long.MinValue;
    private IReadOnlyList<DetailMember> _roster = [];
    private List<DpsGraphBuff> _graphBuffs = [];
    private long _curveSignature = long.MinValue;

    private static Brush[] Palette(params string[] hex) =>
        hex.Select(h => Frozen(new SolidColorBrush(C(h)))).ToArray();

    // ── 파티원 탭 ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>지금 보고 있는 사람.</summary>
    public int Uid => _uid;

    public ObservableCollection<DetailMemberVM> Members { get; } = new();

    private bool _hasMembers;

    /// <summary>고를 사람이 둘 이상인가. 혼자 한 전투에서는 탭 줄을 접는다.</summary>
    public bool HasMembers { get => _hasMembers; private set => Set(ref _hasMembers, value); }

    /// <summary>같은 창에서 다른 사람으로 바꾼다. <paramref name="report"/> 를 주면 그 전투로도 바꾼다(미터 행을 눌렀을 때).</summary>
    public void SelectMember(int uid, DpsReport? report = null)
    {
        DpsReport? target = report ?? _shownReport;
        if (target is null || (uid == _uid && ReferenceEquals(target, _shownReport)))
        {
            return;
        }

        if (uid != _uid)
        {
            _uid = uid;
            _fallbackName = string.Empty;
            // 앞사람 것과 같은지 보고 건너뛰는 기억들을 비운다. 타임라인은 첫 줄만 견주어 꼬리를 붙이므로 목록까지 비운다.
            _tierReport = null;
            _graphSignature = _curveSignature = _timelineSignature = long.MinValue;
            TimelineCasts.Clear();
        }

        Refresh(target);
    }

    private void RefreshMembers(DpsReport report)
    {
        if (report.BattleStart != _comparedBattleStart)
        {
            // 다른 전투다. 앞 전투의 시각·사람에 매인 선택은 뜻을 잃는다.
            _comparedBattleStart = report.BattleStart;
            _roster = [];
            _colorSlots.Clear();
            _hiddenCurves.Clear();
            _hoverSlot = null;
            _curveSignature = long.MinValue;
            PinnedSlot = null;
            ShowWholeFight();
            ResetRange();
        }

        _roster = DetailRoster.Build(
            report, _shownPlayers?.Invoke() ?? [], _uid, _settings?.NameDisplayMode ?? NameDisplay.All,
            _roster.Select(m => m.Uid).ToList());

        if (!Members.Select(m => m.Uid).SequenceEqual(_roster.Select(m => m.Uid)))
        {
            Members.Clear();
            foreach (DetailMember m in _roster)
            {
                Members.Add(new DetailMemberVM(m.Uid));
            }
        }

        for (int i = 0; i < _roster.Count; i++)
        {
            Members[i].Update(_roster[i], _roster[i].Uid == _uid);
        }

        HasMembers = Members.Count > 1;

        // 색은 처음 본 순서로 한 번만 정한다. 순위를 따라가면 전투 중에 선의 색이 뒤바뀐다.
        foreach (int gone in _colorSlots.Keys.Except(_roster.Select(m => m.Uid)).ToList())
        {
            _colorSlots.Remove(gone);
        }

        foreach (DetailMember m in _roster)
        {
            if (!_colorSlots.ContainsKey(m.Uid))
            {
                int slot = 0;
                while (_colorSlots.ContainsValue(slot)) slot++;
                _colorSlots[m.Uid] = slot;
            }
        }
    }

    private string NameOf(int uid) => _roster.FirstOrDefault(m => m.Uid == uid)?.Name ?? $"플레이어 {uid}";

    private void ClearCompare()
    {
        Graph = null;
        HasGraph = false;
        _graphSignature = _curveSignature = long.MinValue;
        Legend.Clear();
        _uptimeRows = [];
        HasUptimes = false;
        Gaps.Clear();
        GapSummaryText = string.Empty;
        ClearRange();
    }

    // ── DPS 곡선 ──────────────────────────────────────────────────────────────────────────────────────────

    private DpsCurveMode _curveMode;

    private static DpsCurveMode ParseMode(string? stored) => stored switch
    {
        "cumulative" => DpsCurveMode.Cumulative,
        "bucket" => DpsCurveMode.ThreeSeconds,
        _ => DpsCurveMode.RecentTen,
    };

    public bool CurveRecent { get => _curveMode == DpsCurveMode.RecentTen; set => PickMode(value, DpsCurveMode.RecentTen, "recent"); }
    public bool CurveCumulative { get => _curveMode == DpsCurveMode.Cumulative; set => PickMode(value, DpsCurveMode.Cumulative, "cumulative"); }
    public bool CurveBucket { get => _curveMode == DpsCurveMode.ThreeSeconds; set => PickMode(value, DpsCurveMode.ThreeSeconds, "bucket"); }

    private void PickMode(bool picked, DpsCurveMode mode, string stored)
    {
        if (!picked || _curveMode == mode)
        {
            return; // 라디오 묶음에서 꺼지는 쪽의 알림이다
        }

        _curveMode = mode;
        if (_settings != null)
        {
            _settings.DetailGraphMode = stored;
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurveRecent)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurveCumulative)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurveBucket)));
        RedoGraph();
    }

    private bool _graphOverlay;

    /// <summary>파티원 곡선을 함께 그릴지. 끄면 보고 있는 사람만 남는다.</summary>
    public bool GraphOverlay
    {
        get => _graphOverlay;
        set
        {
            if (_graphOverlay == value)
            {
                return;
            }

            Set(ref _graphOverlay, value);
            if (_settings != null)
            {
                _settings.DetailGraphOverlay = value;
            }

            RedoGraph();
        }
    }

    private void RedoGraph()
    {
        if (_shownReport is { } report && HasData)
        {
            _curveSignature = long.MinValue;
            RefreshGraph(report, SeriesOf(report, _uid), buffsChanged: false);
        }
    }

    private long[] SeriesOf(DpsReport report, int uid) => report.DpsSeries.Count > 0
        ? report.DpsSeries.GetValueOrDefault(uid) ?? []
        : _calc.GetDpsSeries(uid, report.BattleStart, report.BattleEnd);

    private void RefreshGraph(DpsReport report, long[] own, bool buffsChanged)
    {
        var series = new List<(int Uid, long[] PerSecond)>();
        IEnumerable<int> uids = _graphOverlay ? _roster.Select(m => m.Uid) : [_uid];
        foreach (int uid in uids)
        {
            long[] s = uid == _uid ? own : SeriesOf(report, uid);
            if (s.Length >= 2)
            {
                series.Add((uid, s));
            }
        }

        // 틱마다 불리지만 초당 배열은 1초에 한 번 자란다. 바뀐 것이 없으면 다시 그리지 않는다.
        long sig = report.BattleEnd / 1000L;
        foreach ((int uid, long[] s) in series)
        {
            sig = sig * 1_000_003L + uid;
            sig = sig * 1_000_003L + s.Sum();
        }

        if (!buffsChanged && sig == _curveSignature)
        {
            return;
        }

        _curveSignature = sig;
        int slots = series.Count == 0 ? 0 : series.Max(s => s.PerSecond.Length);
        HasGraph = slots >= 2;
        Graph = !HasGraph ? null : new DpsGraphModel(
            Math.Max(report.BattleEnd - report.BattleStart, 1) / 1000.0,
            DpsCurve.SlotTimes(slots, report.BattleStart, report.BattleEnd),
            _curveMode,
            series.Select(s =>
            {
                int slot = _colorSlots.GetValueOrDefault(s.Uid);
                return new DpsGraphCurve(
                    s.Uid, NameOf(s.Uid), _curvePalette[slot % _curvePalette.Length], slot >= _curvePalette.Length,
                    DpsCurve.Build(s.PerSecond, report.BattleStart, report.BattleEnd, _curveMode));
            }).ToList(),
            _graphBuffs);
        if (PinnedSlot >= slots)
        {
            PinnedSlot = slots > 0 ? slots - 1 : null;
        }

        RefreshLegend();
    }

    /// <summary>지금 켜져 있는 곡선.</summary>
    public IReadOnlyList<DpsGraphCurve> VisibleCurves =>
        Graph?.Curves.Where(c => !_hiddenCurves.Contains(c.Uid)).ToList() ?? [];

    // ── 범례와 시점 ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>곡선마다 한 줄. 고정한 시점이 있으면 그 시점의 DPS 순, 없으면 파티원 탭과 같은 순서다.</summary>
    public ObservableCollection<GraphLegendRowVM> Legend { get; } = new();

    private string _legendTitle = string.Empty;

    /// <summary>범례 숫자가 언제의 값인지.</summary>
    public string LegendTitle { get => _legendTitle; private set => Set(ref _legendTitle, value); }

    private int? _pinnedSlot;

    /// <summary>고정한 시점(1초 칸 번호).</summary>
    public int? PinnedSlot
    {
        get => _pinnedSlot;
        private set
        {
            if (_pinnedSlot == value)
            {
                return;
            }

            Set(ref _pinnedSlot, value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPin)));
            RefreshLegend();
        }
    }

    public bool HasPin => _pinnedSlot is not null;

    private int? _hoverSlot;

    public void PinAt(double sec)
    {
        if (Graph is { } g && DpsCurve.SlotAt(g.Times, sec) is >= 0 and var slot)
        {
            PinnedSlot = slot;
        }
    }

    /// <summary>고정한 시점을 1초 단위로 옮긴다.</summary>
    public void MovePin(int seconds)
    {
        if (Graph is { } g && PinnedSlot is { } at)
        {
            PinnedSlot = Math.Clamp(at + seconds, 0, g.Times.Count - 1);
        }
    }

    public void ClearPin() => PinnedSlot = null;

    /// <summary>커서가 가리키는 칸. 고정한 시점이 없을 때 범례 숫자가 따라간다.</summary>
    public void HoverAt(int? slot)
    {
        if (_hoverSlot != slot)
        {
            _hoverSlot = slot;
            RefreshLegend();
        }
    }

    public void ToggleCurve(int uid)
    {
        if (!_hiddenCurves.Remove(uid))
        {
            _hiddenCurves.Add(uid);
        }

        RefreshLegend();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Graph)));
    }

    public static string ClockText(double sec) => $"{(int)sec / 60}:{(int)sec % 60:D2}";

    private void RefreshLegend()
    {
        if (Graph is not { } g)
        {
            Legend.Clear();
            return;
        }

        int? slot = PinnedSlot ?? _hoverSlot;
        if (slot >= g.Times.Count)
        {
            slot = null;
        }

        LegendTitle = slot is not { } at ? "전투 전체 DPS" : $"{ClockText(g.Times[at])} 시점 DPS";

        IReadOnlyList<int> order = PinnedSlot is { } pin
            ? DpsCurve.RankAt(g.Curves.Select(c => c.Curve).ToList(), pin)
            : Enumerable.Range(0, g.Curves.Count).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            DpsGraphCurve c = g.Curves[order[i]];
            int found = -1;
            for (int k = i; k < Legend.Count; k++)
            {
                if (Legend[k].Uid == c.Uid)
                {
                    found = k;
                    break;
                }
            }

            if (found < 0)
            {
                Legend.Insert(i, new GraphLegendRowVM(c.Uid));
            }
            else if (found != i)
            {
                Legend.Move(found, i);
            }

            double value = slot is { } s ? c.Curve.ValueAt(s) : c.Curve.Average;
            Legend[i].Update(c, value.ToString("N0", Inv), !_hiddenCurves.Contains(c.Uid), c.Uid == _uid);
        }

        while (Legend.Count > order.Count)
        {
            Legend.RemoveAt(Legend.Count - 1);
        }
    }

    // ── 가동률 비교와 공백 ────────────────────────────────────────────────────────────────────────────────

    private IReadOnlyList<UptimeRow> _uptimeRows = [];

    /// <summary>파티원마다 한 줄. 같은 시간축에 그린다.</summary>
    public IReadOnlyList<UptimeRow> UptimeRows => _uptimeRows;

    private bool _hasUptimes;
    public bool HasUptimes { get => _hasUptimes; private set => Set(ref _hasUptimes, value); }

    /// <summary>보고 있는 사람의 공백, 긴 순.</summary>
    public ObservableCollection<UptimeGapVM> Gaps { get; } = new();

    private string _gapSummaryText = string.Empty;
    public string GapSummaryText { get => _gapSummaryText; private set => Set(ref _gapSummaryText, value); }

    private (int FromMs, int ToMs)? _uptimeZoom;

    /// <summary>확대한 구간(전투 시작 기준 ms). null 이면 전투 전체.</summary>
    public (int FromMs, int ToMs)? UptimeZoom
    {
        get => _uptimeZoom;
        private set
        {
            if (_uptimeZoom == value)
            {
                return;
            }

            Set(ref _uptimeZoom, value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsUptimeZoomed)));
        }
    }

    public bool IsUptimeZoomed => _uptimeZoom is not null;

    private UptimeGap? _zoomedGap;

    private void RefreshUptimes(DpsReport report)
    {
        IReadOnlyDictionary<int, AttackUptime> all = _calc.GetAttackUptimes(report, _roster.Select(m => m.Uid).ToList());
        AttackUptime? before = AttackUptime;
        ApplyAttackUptime(all.GetValueOrDefault(_uid));
        if (!ReferenceEquals(before, AttackUptime) || Gaps.Count == 0)
        {
            RefreshGaps();
        }

        var rows = new List<UptimeRow>(_roster.Count);
        foreach (DetailMember m in _roster)
        {
            AttackUptimeSummary s = AttackUptimeSummary.From(all.GetValueOrDefault(m.Uid));
            rows.Add(new UptimeRow(
                m.Uid, m.Name, s.HasValue ? all.GetValueOrDefault(m.Uid) : null, s.RateText,
                s.Rate is { } r ? BuffBrush(r) : Brushes.Gray, m.Uid == _uid));
        }

        HasUptimes = rows.Any(r => r.Uptime != null);
        bool same = rows.Count == _uptimeRows.Count && rows.Zip(_uptimeRows).All(p =>
            p.First.Uid == p.Second.Uid && p.First.Name == p.Second.Name && p.First.IsSelected == p.Second.IsSelected
            && SameUptime(p.First.Uptime, p.Second.Uptime));
        if (!same)
        {
            _uptimeRows = rows;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UptimeRows)));
        }
    }

    private void RefreshGaps()
    {
        IReadOnlyList<UptimeGap> gaps = UptimeGaps.Longest(AttackUptime);
        Gaps.Clear();
        foreach (UptimeGap g in gaps)
        {
            Gaps.Add(new UptimeGapVM(g) { IsSelected = g == _zoomedGap });
        }

        GapSummaryText = gaps.Count == 0
            ? "공백이 없어요"
            : $"공백 {gaps.Count.ToString("N0", CultureInfo.InvariantCulture)}곳 · 긴 순";
    }

    public void ZoomToGap(UptimeGap gap)
    {
        int duration = _uptimeRows.Select(r => r.Uptime?.DurationMs ?? 0).DefaultIfEmpty(0).Max();
        _zoomedGap = gap;
        UptimeZoom = UptimeGaps.Zoom(gap, Math.Max(duration, gap.EndMs));
        foreach (UptimeGapVM g in Gaps)
        {
            g.IsSelected = g.Gap == gap;
        }
    }

    public void ZoomToLongestGap()
    {
        if (Gaps.Count > 0)
        {
            ZoomToGap(Gaps[0].Gap);
        }
    }

    public void ShowWholeFight()
    {
        _zoomedGap = null;
        UptimeZoom = null;
        foreach (UptimeGapVM g in Gaps)
        {
            g.IsSelected = false;
        }
    }
}

/// <summary>가동률 비교의 한 줄.</summary>
public sealed record UptimeRow(int Uid, string Name, AttackUptime? Uptime, string RateText, Brush RateBrush, bool IsSelected);

/// <summary>값이 바뀐 것만 알리는 작은 행들의 공통 바탕. 틱마다 행을 새로 만들면 누르는 도중에 버튼이 사라진다.</summary>
public abstract class DetailRowBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

public sealed class DetailMemberVM(int uid) : DetailRowBase
{
    private string _name = string.Empty;
    private string _shareText = string.Empty;
    private ImageSource? _icon;
    private bool _isSelected;

    public int Uid { get; } = uid;
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string ShareText { get => _shareText; private set => Set(ref _shareText, value); }
    public ImageSource? Icon { get => _icon; private set => Set(ref _icon, value); }
    public bool IsSelected { get => _isSelected; private set => Set(ref _isSelected, value); }

    internal void Update(DetailMember m, bool selected)
    {
        Name = m.Name;
        ShareText = MeterFormat.FormatPercent(m.Contribution);
        Icon = JoinIcons.Job(m.Job?.ClassName());
        IsSelected = selected;
    }
}

public sealed class GraphLegendRowVM(int uid) : DetailRowBase
{
    private string _name = string.Empty;
    private string _valueText = string.Empty;
    private Brush _brush = Brushes.Transparent;
    private DoubleCollection? _dash;
    private bool _isOn = true;
    private bool _isSelected;

    public int Uid { get; } = uid;
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string ValueText { get => _valueText; private set => Set(ref _valueText, value); }
    public Brush Brush { get => _brush; private set => Set(ref _brush, value); }
    public DoubleCollection? Dash { get => _dash; private set => Set(ref _dash, value); }
    public bool IsOn { get => _isOn; private set => Set(ref _isOn, value); }
    public bool IsSelected { get => _isSelected; private set => Set(ref _isSelected, value); }

    internal void Update(DpsGraphCurve c, string valueText, bool on, bool selected)
    {
        Name = c.Name;
        Brush = c.Brush;
        if (c.Dashed != (_dash != null))
        {
            Dash = c.Dashed ? [2, 1.5] : null;
        }

        ValueText = valueText;
        IsOn = on;
        IsSelected = selected;
    }
}

public sealed class UptimeGapVM(UptimeGap gap) : DetailRowBase
{
    private bool _isSelected;

    public UptimeGap Gap { get; } = gap;
    public string RangeText => Gap.RangeText;
    public string LengthText => Gap.LengthText;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}
