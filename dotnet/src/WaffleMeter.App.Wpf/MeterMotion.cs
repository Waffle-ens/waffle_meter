using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 한 사람의 행에서 <b>지금 보이는</b> 값. 행 레코드(<see cref="RowViewModel"/>)는 갱신마다 새로 만들어지고 화면의 행
/// 컨테이너는 순위 자리에 붙어 재사용되므로, 이어지는 값은 사람(uid)에 붙은 이 객체가 들고 있어야 한다.
/// 컨테이너가 다른 사람에게 넘어가면 바인딩이 그 사람의 값을 그대로 읽는다.
/// </summary>
public sealed class RowMotion : INotifyPropertyChanged
{
    internal MotionTrack Ratio, Value, Percent, Slide;
    internal int Index;
    internal bool Seen;
    internal string FinalValueText = string.Empty, FinalPercentText = string.Empty;

    public double BarRatio { get; private set; }

    public double BarRest => 1.0 - BarRatio;

    public string DamageText { get; private set; } = string.Empty;

    public string PercentText { get; private set; } = string.Empty;

    /// <summary>제자리에서 벗어난 거리(행 수). 아래쪽이 +.</summary>
    public double Offset { get; private set; }

    internal bool IsRunning(double now) =>
        Ratio.IsRunning(now) || Value.IsRunning(now) || Percent.IsRunning(now) || Slide.IsRunning(now);

    internal void Apply(double now, Func<double, string> formatValue)
    {
        double ratio = Ratio.At(now);
        if (ratio != BarRatio)
        {
            BarRatio = ratio;
            Raise(nameof(BarRatio));
            Raise(nameof(BarRest));
        }

        string damage = Value.IsRunning(now) ? formatValue(Value.At(now)) : FinalValueText;
        if (damage != DamageText)
        {
            DamageText = damage;
            Raise(nameof(DamageText));
        }

        string percent = Percent.IsRunning(now) ? MeterFormat.FormatPercent(Percent.At(now)) : FinalPercentText;
        if (percent != PercentText)
        {
            PercentText = percent;
            Raise(nameof(PercentText));
        }

        double offset = Slide.At(now);
        if (offset != Offset)
        {
            Offset = offset;
            Raise(nameof(Offset));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// 미터의 움직임: 게이지 폭·숫자·순위 이동·보스 HP. 움직일 것이 있는 동안만 렌더 콜백을 구독하므로 전투가 없으면 비용이
/// 0 이다(<see cref="OverlayRingAnimator"/> 와 같은 규칙).
/// </summary>
internal sealed class MeterMotion(Action<double> applyBossRatio)
{
    private readonly Dictionary<int, RowMotion> _rows = new();
    private readonly FrameThrottle _throttle = new(MeterMotionTiming.MaxFps);
    private Func<double, string> _formatValue = MeterFormat.FormatAmount;
    private MotionTrack _boss;
    private object? _scene;
    private int _bossTarget;
    private int _interval;
    private double _now;
    private bool _flow;
    private bool _subscribed;

    /// <summary>지금 렌더 콜백을 구독 중인가(진단·측정용).</summary>
    public bool Running => _subscribed;

    /// <summary>갱신 한 번의 시작. <paramref name="scene"/>(어느 전투를 어떤 기준으로 보고 있는가)이 바뀌면 이전 값과
    /// 이을 근거가 없으므로 그 갱신은 바로 놓는다.</summary>
    public void Begin(bool enabled, object scene, int refreshIntervalMs)
    {
        _now = Now();
        _interval = refreshIntervalMs;
        _flow = enabled && scene.Equals(_scene);
        _scene = scene;
        foreach (RowMotion row in _rows.Values)
        {
            row.Seen = false;
        }
    }

    public void Boss(int target, double ratio)
    {
        if (_flow && MeterMotionTiming.BossFlows(_bossTarget, target, _boss.Target, ratio))
        {
            _boss.Retarget(ratio, _now, MeterMotionTiming.BossMs(_boss.At(_now) - ratio, _interval));
        }
        else if (!_flow || _bossTarget != target || ratio != _boss.Target)
        {
            _boss.Snap(ratio);
        }

        _bossTarget = target;
        applyBossRatio(_boss.At(_now));
    }

    public RowMotion Row(int uid, int index, double ratio, double value, double percent,
        string valueText, string percentText, Func<double, string> formatValue)
    {
        _formatValue = formatValue;
        bool known = _rows.TryGetValue(uid, out RowMotion? row);
        row ??= _rows[uid] = new RowMotion();
        row.Seen = true;
        row.FinalValueText = valueText;
        row.FinalPercentText = percentText;
        if (_flow && known)
        {
            double ms = MeterMotionTiming.ValueMs(_interval);
            row.Ratio.Retarget(ratio, _now, ms);
            row.Value.Retarget(value, _now, ms);
            row.Percent.Retarget(percent, _now, ms);
            if (row.Index != index)
            {
                double from = row.Slide.At(_now) + row.Index - index;
                row.Slide.Start(from, 0, _now, MeterMotionTiming.RankMs(from, _interval));
            }
        }
        else
        {
            row.Ratio.Snap(ratio);
            row.Value.Snap(value);
            row.Percent.Snap(percent);
            row.Slide.Snap(0);
        }

        row.Index = index;
        row.Apply(_now, formatValue);
        return row;
    }

    /// <summary>갱신 한 번의 끝. 화면에서 빠진 사람을 잊고(돌아오면 처음 보는 사람이다) 콜백을 맞춘다.</summary>
    public void End()
    {
        foreach (int uid in _rows.Where(r => !r.Value.Seen).Select(r => r.Key).ToArray())
        {
            _rows.Remove(uid);
        }

        Subscribe(_boss.IsRunning(_now) || _rows.Values.Any(r => r.IsRunning(_now)));
    }

    public void Detach() => Subscribe(false);

    private void Subscribe(bool on)
    {
        if (on == _subscribed)
        {
            return;
        }

        _subscribed = on;
        if (on)
        {
            _throttle.Reset();
            CompositionTarget.Rendering += OnFrame;
        }
        else
        {
            CompositionTarget.Rendering -= OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double now = Now();
        if (!_throttle.ShouldRun(now / 1000.0))
        {
            return;
        }

        bool running = _boss.IsRunning(now);
        applyBossRatio(_boss.At(now));
        foreach (RowMotion row in _rows.Values)
        {
            row.Apply(now, _formatValue);
            running |= row.IsRunning(now);
        }

        if (!running)
        {
            Subscribe(false); // 이번 프레임이 목표값을 그대로 놓았다
        }
    }

    private static double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
}

/// <summary>행을 제자리에서 몇 행만큼 벗어나게 그린다. 배치는 그대로라 창 높이와 스크롤은 움직이지 않는다.</summary>
public static class RowSlide
{
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
        "Offset", typeof(double), typeof(RowSlide), new PropertyMetadata(0.0, OnOffsetChanged));

    public static double GetOffset(DependencyObject d) => (double)d.GetValue(OffsetProperty);

    public static void SetOffset(DependencyObject d, double value) => d.SetValue(OffsetProperty, value);

    private static void OnOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement row)
        {
            return;
        }

        double y = (double)e.NewValue * (row.ActualHeight + row.Margin.Top + row.Margin.Bottom);
        if (y == 0)
        {
            row.RenderTransform = Transform.Identity;
        }
        else if (row.RenderTransform is TranslateTransform { IsFrozen: false } shift)
        {
            shift.Y = y;
        }
        else
        {
            row.RenderTransform = new TranslateTransform(0, y);
        }
    }
}
