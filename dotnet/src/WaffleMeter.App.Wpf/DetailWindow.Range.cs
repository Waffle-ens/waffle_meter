using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

/// <summary>「구간 분석」 탭의 그래프. 곡선·보스 HP·그로기 띠는 <c>RangeCanvas</c> 에, 고른 구간은 그 위의
/// <c>RangeSelection</c> 에 따로 그린다 — 끄는 동안 곡선까지 다시 그리지 않기 위해서다.</summary>
public partial class DetailWindow
{
    private const double RangePadT = 18.0;    // 「N차 그로기」 글자 자리
    private const double RangePadR = 40.0;    // 오른쪽 보스 HP 눈금 자리
    private const double GripReach = 7.0;     // 손잡이로 치는 거리
    private const double DragStart = 4.0;     // 이만큼 움직여야 끄는 것이다

    private static readonly Color GroggyDark = Color.FromRgb(0xE0, 0xA8, 0x2E), GroggyLight = Color.FromRgb(0x9A, 0x6A, 0x00);
    private static readonly Color BossHpDark = Color.FromRgb(0xF0, 0x7A, 0x96), BossHpLight = Color.FromRgb(0xC2, 0x3B, 0x62);

    private GraphLayout? _rangeLayout;
    private double? _dragAnchorSec;    // 끄는 동안 움직이지 않는 쪽 끝
    private double _dragFromX;
    private bool _rangeMoved;

    /// <summary>「구간 분석」에서는 위쪽 요약을 접어 그래프와 표에 자리를 준다.</summary>
    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs)
        {
            return; // 탭 안의 다른 선택
        }

        SyncRangeTab();
        if (!RangeTab.IsSelected)
        {
            DrawUptime();
        }
    }

    private void SyncRangeTab()
    {
        SummaryArea.Visibility = RangeTab.IsSelected ? Visibility.Collapsed : Visibility.Visible;
        if (DataContext is DetailsViewModel vm)
        {
            vm.RangeActive = RangeTab.IsSelected;
        }
    }

    private bool IsLightSkin => Skin("Skin.Fg", Colors.White) is SolidColorBrush { Color: { R: < 128 } };

    private void DrawRangeGraph()
    {
        RangeCanvas.Children.Clear();
        _rangeLayout = null;
        double w = RangeCanvas.ActualWidth, h = RangeCanvas.ActualHeight;
        if (DataContext is not DetailsViewModel { RangeGraph: { } model } vm || w < 160 || h < 70)
        {
            RangeSelection.Children.Clear();
            return;
        }

        DpsGraphModel g = model.Graph;
        double peak = DpsCurve.ScaleTop(g.Curves.Select(c => c.Curve), g.Mode);
        var lay = new GraphLayout(LeftGutter, w - RangePadR, RangePadT, h - PadB, RangePadT, peak, g);
        double plotW = lay.PlotRight - lay.PlotLeft, plotH = lay.PlotBottom - lay.PlotTop;
        Brush fg = Skin("Skin.Fg", Colors.White), axis = Skin("Skin.MutedFg", Colors.Gray);
        Brush groggy = new SolidColorBrush(IsLightSkin ? GroggyLight : GroggyDark);
        Brush bossHp = new SolidColorBrush(IsLightSkin ? BossHpLight : BossHpDark);

        void Label(string text, Brush brush, double x, double y, bool centered = false)
        {
            TextBlock t = AxisLabel(text, brush);
            Canvas.SetLeft(t, centered ? Math.Clamp(x - t.DesiredSize.Width / 2, 0, w - t.DesiredSize.Width) : x);
            Canvas.SetTop(t, y);
            RangeCanvas.Children.Add(t);
        }

        double labelEnd = double.MinValue;
        for (int i = 0; i < model.Groggy.Count; i++)
        {
            double x0 = lay.X(model.Groggy[i].StartMs / 1000.0), x1 = lay.X(model.Groggy[i].EndMs / 1000.0);
            AddRect(RangeCanvas, x0, lay.PlotTop, Math.Max(2.0, x1 - x0), plotH, WithOpacity(groggy, 0.2), 0);
            // 긴 전투의 좁은 창에서 글자끼리 겹치면 뒤엣것은 띠만 남긴다. 이름은 위의 단추에도 있다.
            double half = AxisLabel($"{i + 1}차 그로기", groggy).DesiredSize.Width / 2, mid = (x0 + x1) / 2;
            if (mid - half > labelEnd + 4)
            {
                Label($"{i + 1}차 그로기", groggy, mid, 2, centered: true);
                labelEnd = mid + half;
            }
        }

        int step = NiceSeconds(g.DurationSec / Math.Max(plotW / 64.0, 1.0));
        for (int s = 0; s <= g.DurationSec; s += step)
        {
            RangeCanvas.Children.Add(MakeLine(lay.X(s), lay.PlotTop, lay.X(s), lay.PlotBottom, WithOpacity(fg, 0.07)));
            Label(DetailsViewModel.ClockText(s), axis, lay.X(s), lay.PlotBottom + 3, centered: true);
        }

        bool hasHp = model.BossHp.Any(v => v >= 0);
        foreach (double frac in new[] { 0.0, 0.5, 1.0 })
        {
            double y = lay.PlotBottom - frac * plotH;
            RangeCanvas.Children.Add(MakeLine(lay.PlotLeft, y, lay.PlotRight, y, WithOpacity(fg, frac == 0 ? 0.17 : 0.07)));
            TextBlock t = AxisLabel(Compact((long)Math.Round(peak * frac)), axis);
            Label(t.Text, axis, lay.PlotLeft - 5 - t.DesiredSize.Width, y - t.DesiredSize.Height / 2);
            if (hasHp)
            {
                Label($"{frac * 100:0}%", bossHp, lay.PlotRight + 5, y - t.DesiredSize.Height / 2);
            }
        }

        var clip = new RectangleGeometry(new Rect(lay.PlotLeft, lay.PlotTop, plotW, plotH));
        clip.Freeze();
        foreach (DpsGraphCurve c in g.Curves.OrderBy(c => c.Uid == vm.Uid))
        {
            bool mine = c.Uid == vm.Uid;
            DrawCurve(RangeCanvas, lay, c, clip, mine ? 2.6 : 1.5, mine ? 1.0 : 0.6, fill: false);
        }

        if (hasHp)
        {
            var line = new Polyline { Stroke = bossHp, StrokeThickness = 1.6, StrokeDashArray = [2, 2.5], IsHitTestVisible = false };
            for (int i = 0; i < model.BossHp.Length; i++)
            {
                if (model.BossHp[i] >= 0)
                {
                    line.Points.Add(new Point(lay.X(i + 1), lay.PlotBottom - model.BossHp[i] / 1000.0 * plotH));
                }
            }

            RangeCanvas.Children.Add(line);
        }

        _rangeLayout = lay;
        DrawRangeSelection();
    }

    private void DrawRangeSelection()
    {
        RangeSelection.Children.Clear();
        if (_rangeLayout is not { } lay || DataContext is not DetailsViewModel { IsWholeFight: false } vm)
        {
            return;
        }

        Brush accent = Skin("Skin.Accent", Colors.Teal);
        // 바깥은 바탕색으로 덮어 흐린다. 밝은 스킨에서는 같은 농도가 곡선을 지워 버려 옅게 덮는다.
        Brush dim = WithOpacity(OpaqueBackground(), IsLightSkin ? 0.45 : 0.6);
        double height = lay.PlotBottom - lay.PlotTop, at = lay.PlotLeft;
        foreach (TimeRange r in vm.SelectedRanges)
        {
            double x0 = lay.X(r.FromMs / 1000.0), x1 = Math.Max(lay.X(r.ToMs / 1000.0), x0 + 2);
            AddRect(RangeSelection, at, lay.PlotTop, Math.Max(x0 - at, 0), height, dim, 0);
            at = x1;
            var frame = new Rectangle { Width = x1 - x0, Height = height, Stroke = accent, StrokeThickness = 1.5 };
            Canvas.SetLeft(frame, x0);
            Canvas.SetTop(frame, lay.PlotTop);
            RangeSelection.Children.Add(frame);
        }

        AddRect(RangeSelection, at, lay.PlotTop, Math.Max(lay.PlotRight - at, 0), height, dim, 0);
        if (vm.SelectedRanges is [var only])
        {
            foreach (int ms in new[] { only.FromMs, only.ToMs })
            {
                AddRect(RangeSelection, lay.X(ms / 1000.0) - 3, lay.PlotTop + height / 2 - 14, 6, 28, accent, 3);
            }
        }
    }

    // ── 끌기 ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>손잡이 위라면 그 반대쪽 끝(초). 구간이 하나일 때만 손잡이가 있다.</summary>
    private double? AnchorForGrip(double x)
    {
        if (_rangeLayout is not { } lay || DataContext is not DetailsViewModel { IsWholeFight: false, SelectedRanges: [var r] })
        {
            return null;
        }

        double left = Math.Abs(lay.X(r.FromMs / 1000.0) - x), right = Math.Abs(lay.X(r.ToMs / 1000.0) - x);
        return Math.Min(left, right) > GripReach ? null : (left < right ? r.ToMs : r.FromMs) / 1000.0;
    }

    private void OnRangeDown(object sender, MouseButtonEventArgs e)
    {
        double x = e.GetPosition(RangeCanvas).X;
        if (_rangeLayout is { } lay && x >= lay.PlotLeft - GripReach && x <= lay.PlotRight + GripReach)
        {
            BeginRangeDrag(x);
            ((UIElement)sender).CaptureMouse();
        }
    }

    private void OnRangeMove(object sender, MouseEventArgs e)
    {
        double x = e.GetPosition(RangeCanvas).X;
        RangeSurface.Cursor = _rangeMoved || AnchorForGrip(x) is not null ? Cursors.SizeWE : Cursors.Cross;
        MoveRangeDrag(x);
        ShowRangeTip(x);
    }

    private void OnRangeUp(object sender, MouseButtonEventArgs e)
    {
        EndRangeDrag(e.GetPosition(RangeCanvas).X);
        ((UIElement)sender).ReleaseMouseCapture();
    }

    private void OnRangeLost(object sender, MouseEventArgs e)
    {
        _dragAnchorSec = null;
        _rangeMoved = false;
    }

    private void OnRangeLeave(object sender, MouseEventArgs e) => RangeTip.Visibility = Visibility.Collapsed;

    internal void BeginRangeDrag(double x)
    {
        if (_rangeLayout is { } lay)
        {
            double? grip = AnchorForGrip(x);
            _dragAnchorSec = grip ?? lay.Sec(x);
            _rangeMoved = grip is not null;
            _dragFromX = x;
        }
    }

    internal void MoveRangeDrag(double x)
    {
        if (_dragAnchorSec is not { } anchor || _rangeLayout is not { } lay)
        {
            return;
        }

        _rangeMoved |= Math.Abs(x - _dragFromX) >= DragStart;
        if (_rangeMoved && Math.Abs(x - _dragFromX) >= 1)
        {
            (DataContext as DetailsViewModel)?.DragRange(anchor, lay.Sec(Math.Clamp(x, lay.PlotLeft, lay.PlotRight)));
        }
    }

    /// <summary>끌지 않고 누르기만 했고 그 자리가 그로기 띠면 그 그로기를 고른다.</summary>
    internal void EndRangeDrag(double x)
    {
        if (_dragAnchorSec is not null && !_rangeMoved && _rangeLayout is { } lay
            && DataContext is DetailsViewModel { RangeGraph: { } g } vm)
        {
            double ms = lay.Sec(x) * 1000;
            vm.PickRangePreset(g.Groggy.ToList().FindIndex(w => ms >= w.StartMs && ms <= w.EndMs) is >= 0 and var i ? i + 1 : -1);
        }

        _dragAnchorSec = null;
        _rangeMoved = false;
    }

    private void ShowRangeTip(double x)
    {
        if (_rangeLayout is not { } lay || x < lay.PlotLeft || x > lay.PlotRight
            || DataContext is not DetailsViewModel { RangeGraph: { } g })
        {
            RangeTip.Visibility = Visibility.Collapsed;
            return;
        }

        double sec = lay.Sec(x);
        int hp = g.BossHp.ElementAtOrDefault(Math.Min((int)sec, g.BossHp.Length - 1));
        RangeTipText.Text = DetailsViewModel.ClockText(sec)
            + (g.BossHp.Length > 0 && hp >= 0 ? $"   보스 HP {(hp / 10.0).ToString("0.0", Inv)}%" : string.Empty);
        RangeTip.Visibility = Visibility.Visible;
        RangeTip.Measure(Inf);
        double tw = RangeTip.DesiredSize.Width;
        RangeTip.Margin = new Thickness(x + 12 + tw <= lay.PlotRight ? x + 12 : x - 12 - tw, lay.PlotTop + 4, 0, 0);
    }

    private void OnRangePresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RangePresetVM preset })
        {
            (DataContext as DetailsViewModel)?.PickRangePreset(preset);
        }
    }

    private void OnRangePlayerClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RangePlayerVM player })
        {
            (DataContext as DetailsViewModel)?.SelectMember(player.Uid);
        }
    }
}
