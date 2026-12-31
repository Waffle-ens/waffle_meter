using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

/// <summary>「구간 분석」 탭: 그래프에서 고른 구간만의 참여자 비교와 스킬별 기록. 계산은 <see cref="RangeAnalysis"/>.</summary>
public sealed partial class DetailsViewModel
{
    private bool _rangeActive;
    private BattleTrace _trace = BattleTrace.Empty;
    private IReadOnlyDictionary<int, string>? _grantedBy;
    private IReadOnlyList<TimeRange>? _dragged;     // 직접 끌어 고른 구간. null 이면 아래 단추를 따른다
    private int _presetIndex;
    private long _rangeSignature = long.MinValue;

    /// <summary>탭이 보이는가. 안 보일 때는 진행 중인 전투의 타격을 틱마다 옮겨 담지 않는다.</summary>
    public bool RangeActive
    {
        get => _rangeActive;
        set
        {
            if (_rangeActive != value)
            {
                _rangeActive = value;
                if (value && _shownReport is { } report && HasData)
                {
                    RefreshRange(report);
                }
            }
        }
    }

    private bool _hasRange;

    /// <summary>구간을 나눌 자료가 있는가. 이 기능이 생기기 전에 저장된 전투에는 없다.</summary>
    public bool HasRange { get => _hasRange; private set => Set(ref _hasRange, value); }

    public ObservableCollection<RangePresetVM> RangePresets { get; } = new();
    public ObservableCollection<RangePlayerVM> RangePlayers { get; } = new();
    public ObservableCollection<RangeSkillVM> RangeSkills { get; } = new();

    private string _rangeText = string.Empty;
    public string RangeText { get => _rangeText; private set => Set(ref _rangeText, value); }

    private string _rangeSkillTitle = string.Empty;
    public string RangeSkillTitle { get => _rangeSkillTitle; private set => Set(ref _rangeSkillTitle, value); }

    private bool _rangeIsEmpty;
    public bool RangeIsEmpty { get => _rangeIsEmpty; private set => Set(ref _rangeIsEmpty, value); }

    private RangeGraphModel? _rangeGraph;

    /// <summary>바뀌면 창이 그래프를 다시 그린다.</summary>
    public RangeGraphModel? RangeGraph { get => _rangeGraph; private set => Set(ref _rangeGraph, value); }

    /// <summary>지금 고른 구간. 바뀌면 창이 선택 표시만 다시 그린다.</summary>
    public IReadOnlyList<TimeRange> SelectedRanges =>
        _dragged ?? (RangePresets.Count > 0 ? RangePresets[_presetIndex].Preset.Ranges : []);

    /// <summary>전투 전체를 보고 있는가. 그때는 고른 구간을 따로 표시하지 않는다.</summary>
    public bool IsWholeFight => _dragged is null && _presetIndex == 0;

    public void PickRangePreset(RangePresetVM preset) => PickRangePreset(RangePresets.IndexOf(preset));

    public void PickRangePreset(int index)
    {
        if (index >= 0 && index < RangePresets.Count)
        {
            _presetIndex = index;
            _dragged = null;
            ApplyRange();
        }
    }

    /// <summary>끌어서 고른 두 시각(초).</summary>
    public void DragRange(double aSec, double bSec)
    {
        if (RangeGraph is not { } g)
        {
            return;
        }

        TimeRange range = RangeAnalysis.Snap(aSec, bSec, g.DurationMs);
        if (_dragged is not [var now] || now != range)
        {
            _dragged = [range];
            ApplyRange();
        }
    }

    private void ResetRange()
    {
        _dragged = null;
        _presetIndex = 0;
        _rangeSignature = long.MinValue;
        RangePresets.Clear();
    }

    private void ClearRange()
    {
        ResetRange();
        HasRange = false;
        RangeGraph = null;
        RangePlayers.Clear();
        RangeSkills.Clear();
    }

    private void RefreshRange(DpsReport report)
    {
        if (!_rangeActive)
        {
            return;
        }

        int duration = (int)Math.Min(Math.Max(report.BattleEnd - report.BattleStart, 0), int.MaxValue);
        // 저장된 전투는 한 번이면 되고, 진행 중 전투는 1초에 한 번이면 된다.
        long sig = report.BattleStart ^ (report.Trace is null ? duration / 1000 : -1L);
        foreach (DetailMember m in _roster)
        {
            sig = (sig * 1_000_003L + m.Uid) * 31 + m.Name.GetHashCode();
        }

        sig = sig * 1_000_003L + _uid;
        if (sig == _rangeSignature)
        {
            return;
        }

        _rangeSignature = sig;
        _trace = _calc.GetTrace(report);
        HasRange = _trace.HasHits && duration > 0;
        if (!HasRange)
        {
            RangeGraph = null;
            return;
        }

        IReadOnlyList<RangePreset> presets = RangeAnalysis.Presets(_trace.Groggy, duration);
        if (_dragged is null && _presetIndex > 0)
        {
            // 진행 중에 그로기가 하나 더 잡히면 「그로기 합계」의 자리가 뒤로 밀린다. 보던 이름을 따라간다.
            string label = RangePresets[_presetIndex].Label;
            _presetIndex = Math.Max(presets.ToList().FindIndex(p => p.Label == label), 0);
        }

        for (int i = 0; i < presets.Count; i++)
        {
            if (i >= RangePresets.Count)
            {
                RangePresets.Add(new RangePresetVM());
            }

            RangePresets[i].Update(presets[i]);
        }

        while (RangePresets.Count > presets.Count)
        {
            RangePresets.RemoveAt(RangePresets.Count - 1);
        }

        var curves = new List<DpsGraphCurve>();
        int slots = 0;
        foreach (DetailMember m in _roster)
        {
            long[] s = SeriesOf(report, m.Uid);
            if (s.Length >= 2)
            {
                slots = Math.Max(slots, s.Length);
                (Brush brush, bool dashed) = CurveLook(m.Uid);
                // 3초 평균: 앞 시간을 끌고 오지 않아서 고른 구간의 높낮이가 그 구간의 피해다.
                curves.Add(new DpsGraphCurve(m.Uid, m.Name, brush, dashed,
                    DpsCurve.Build(s, report.BattleStart, report.BattleEnd, DpsCurveMode.ThreeSeconds)));
            }
        }

        RangeGraph = new RangeGraphModel(
            duration,
            new DpsGraphModel(Math.Max(duration, 1) / 1000.0, DpsCurve.SlotTimes(slots, report.BattleStart, report.BattleEnd),
                DpsCurveMode.ThreeSeconds, curves, []),
            _trace.BossHp, _trace.Groggy);
        ApplyRange();
    }

    /// <summary>두 표와 구간 글자를 고른 구간으로 다시 채운다. 끄는 동안 눈금이 바뀔 때마다 불린다.</summary>
    private void ApplyRange()
    {
        if (_shownReport is not { } report || RangeGraph is not { } g || !HasRange)
        {
            return;
        }

        IReadOnlyList<TimeRange> ranges = SelectedRanges;
        for (int i = 0; i < RangePresets.Count; i++)
        {
            RangePresets[i].IsSelected = _dragged is null && i == _presetIndex;
        }

        bool cut = _dragged is null && RangePresets[_presetIndex].Preset.Cut;
        string length = $"{(ranges.Sum(r => r.LengthMs) / 1000.0).ToString(_dragged is null ? "0.0" : "0.#", Inv)}초";
        RangeText = (ranges is [var one]
            ? $"{ClockText(one.FromMs / 1000.0)} – {ClockText(one.ToMs / 1000.0)} · {length}"
            : $"{ranges.Count}번 · 합쳐서 {length}") + (cut ? " (전투가 먼저 끝남)" : string.Empty);

        var shown = _roster.Select(m => m.Uid).ToList();
        IReadOnlyList<RangePlayerRow> players = RangeAnalysis.Players(
            _trace, shown, uid => _calc.BattleDetails(report, uid), uid => CastsOf(report, uid),
            report.BattleStart, g.DurationMs, ranges);
        Fill(RangePlayers, players.Count, () => new RangePlayerVM(), (vm, i) =>
        {
            (Brush brush, bool dashed) = CurveLook(players[i].Uid);
            vm.Update(players[i], NameOf(players[i].Uid), brush, dashed, players[i].Uid == _uid);
        });

        IReadOnlyList<RangeSkillRow> skills = RangeAnalysis.Skills(
            _trace.Hits.GetValueOrDefault(_uid) ?? [], _calc.BattleDetails(report, _uid), CastsOf(report, _uid), _grantedBy,
            report.BattleStart, g.DurationMs, ranges);
        Fill(RangeSkills, skills.Count, () => new RangeSkillVM(), (vm, i) => vm.Update(skills[i]));
        RangeIsEmpty = skills.Count == 0;
        RangeSkillTitle = $"{NameOf(_uid)} · 스킬별 기록";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedRanges)));
    }

    private IReadOnlyList<SkillCastRow> CastsOf(DpsReport report, int uid) => report.SkillCasts.Count > 0
        ? report.SkillCasts.GetValueOrDefault(uid) ?? []
        : _calc.GetSkillCasts(uid, report.BattleStart, report.BattleEnd);

    private (Brush Brush, bool Dashed) CurveLook(int uid)
    {
        int slot = _colorSlots.GetValueOrDefault(uid);
        return (_curvePalette[slot % _curvePalette.Length], slot >= _curvePalette.Length);
    }

    private static void Fill<T>(ObservableCollection<T> rows, int count, Func<T> make, Action<T, int> update)
    {
        for (int i = 0; i < count; i++)
        {
            if (i >= rows.Count)
            {
                rows.Add(make());
            }

            update(rows[i], i);
        }

        while (rows.Count > count)
        {
            rows.RemoveAt(rows.Count - 1);
        }
    }
}

/// <param name="BossHp">초마다의 보스 HP(천분율, -1 = 모름).</param>
public sealed record RangeGraphModel(int DurationMs, DpsGraphModel Graph, int[] BossHp, IReadOnlyList<GroggyWindow> Groggy);

public sealed class RangePresetVM : DetailRowBase
{
    private string _label = string.Empty;
    private bool _isSelected;

    public RangePreset Preset { get; private set; } = new(string.Empty, []);
    public string Label { get => _label; private set => Set(ref _label, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    internal void Update(RangePreset preset)
    {
        Preset = preset;
        Label = preset.Label;
    }
}

public sealed class RangePlayerVM : DetailRowBase
{
    private string _name = string.Empty, _share = string.Empty, _damage = string.Empty, _dps = string.Empty, _uses = string.Empty, _hits = string.Empty;
    private Brush _brush = Brushes.Transparent;
    private DoubleCollection? _dash;
    private bool _isSelected;

    public int Uid { get; private set; }
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string ShareText { get => _share; private set => Set(ref _share, value); }
    public string DamageText { get => _damage; private set => Set(ref _damage, value); }
    public string DpsText { get => _dps; private set => Set(ref _dps, value); }
    public string UsesText { get => _uses; private set => Set(ref _uses, value); }
    public string HitsText { get => _hits; private set => Set(ref _hits, value); }
    public Brush Brush { get => _brush; private set => Set(ref _brush, value); }
    public DoubleCollection? Dash { get => _dash; private set => Set(ref _dash, value); }
    public bool IsSelected { get => _isSelected; private set => Set(ref _isSelected, value); }

    internal void Update(RangePlayerRow r, string name, Brush brush, bool dashed, bool selected)
    {
        Uid = r.Uid;
        Name = name;
        ShareText = MeterFormat.FormatPercent(r.Share * 100);
        DamageText = MeterFormat.FormatAmount(r.Damage);
        DpsText = MeterFormat.FormatAmount((long)Math.Round(r.Dps));
        UsesText = RangeSkillVM.Rate(r.UsesPerMinute);
        HitsText = RangeSkillVM.Rate(r.HitsPerMinute);
        Brush = brush;
        if (dashed != (_dash != null))
        {
            Dash = dashed ? [2, 1.5] : null;
        }

        IsSelected = selected;
    }
}

public sealed class RangeSkillVM : DetailRowBase
{
    private string _name = string.Empty, _uses = string.Empty, _hits = string.Empty, _usesRate = string.Empty, _hitsRate = string.Empty, _damage = string.Empty, _shareText = string.Empty;
    private double _share;

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string UsesText { get => _uses; private set => Set(ref _uses, value); }
    public string HitsText { get => _hits; private set => Set(ref _hits, value); }
    public string UsesRateText { get => _usesRate; private set => Set(ref _usesRate, value); }
    public string HitsRateText { get => _hitsRate; private set => Set(ref _hitsRate, value); }
    public string DamageText { get => _damage; private set => Set(ref _damage, value); }
    public string ShareText { get => _shareText; private set => Set(ref _shareText, value); }

    /// <summary>행 바탕의 채움(0~1).</summary>
    public double Share { get => _share; private set => Set(ref _share, value); }
    public double Rest => 1 - _share;

    internal static string Rate(double value) => value.ToString("N1", System.Globalization.CultureInfo.InvariantCulture);

    internal void Update(RangeSkillRow r)
    {
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        Name = r.GrantedBy is { Length: > 0 } by ? $"{r.Name} ({by})" : r.Name;
        UsesText = r.Uses?.ToString("N0", inv) ?? "-";
        HitsText = r.Hits.ToString("N0", inv);
        UsesRateText = r.UsesPerMinute is { } u ? Rate(u) : "-";
        HitsRateText = Rate(r.HitsPerMinute);
        DamageText = MeterFormat.FormatAmount(r.Damage);
        ShareText = MeterFormat.FormatPercent(r.Share * 100);
        if (Math.Abs(Share - r.Share) > 1e-9)
        {
            Share = r.Share;
            Notify(nameof(Rest));
        }
    }
}
