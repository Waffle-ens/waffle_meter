using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

/// <summary>상세창의 공격 가동률: 위쪽의 전투 전체 띠와, 파티원 전원을 같은 시간축에 놓는 탭.</summary>
public partial class DetailWindow
{
    private static readonly Brush UptimeActiveBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x2D, 0xD4, 0xBF))); // ValueCyan
    private static readonly Brush UptimeImmuneBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0xA7, 0x8B, 0xFA))); // violet

    private const double UptimeNameW = 118, UptimeRateW = 58, UptimeRowH = 26, UptimeBarH = 14;

    /// <summary>눌러서 공백을 고를 때 빗나가도 받아 주는 폭.</summary>
    private const double GapSlackPx = 4;

    /// <summary>전투 전체를 폭에 맞춰 펼친 띠. 공백은 칠하지 않는다 — 바탕 트랙(XAML)이 그대로 공백이다.</summary>
    private void DrawUptime()
    {
        if (UptimeCanvas is null)
        {
            return;
        }

        UptimeCanvas.Children.Clear();
        if (DataContext is DetailsViewModel { AttackUptime: { DurationMs: > 0 } u }
            && UptimeCanvas.ActualWidth >= 4 && UptimeCanvas.ActualHeight >= 2) // 배치 전이면 SizeChanged 가 다시 부른다
        {
            DrawStrip(UptimeCanvas, u, 0, u.DurationMs, 0, 0, UptimeCanvas.ActualWidth, UptimeCanvas.ActualHeight);
        }
    }

    /// <summary>[from, to] 구간의 띠. 칸이 1px 보다 좁으면 1px 로 그린다: 한 번 친 3초 창이 긴 전투에서 0.4px 가 되면
    /// 안 보여서 "공백"으로 오독된다.</summary>
    private static void DrawStrip(Canvas canvas, AttackUptime u, int from, int to, double left, double top, double w, double h)
    {
        foreach (UptimeSegment seg in u.Segments())
        {
            if (seg.Kind == UptimeSegmentKind.Gap || seg.EndMs <= from || seg.StartMs >= to)
            {
                continue;
            }

            double x0 = left + (Math.Max(seg.StartMs, from) - from) / (double)(to - from) * w;
            double x1 = left + (Math.Min(seg.EndMs, to) - from) / (double)(to - from) * w;
            AddRect(canvas, x0, top, Math.Max(1.0, x1 - x0), h,
                seg.Kind == UptimeSegmentKind.Active ? UptimeActiveBrush : UptimeImmuneBrush, 0);
        }
    }

    /// <summary>비교 탭이 지금 보여 주는 시간 범위.</summary>
    private static (int From, int To) UptimeRange(DetailsViewModel vm)
    {
        int duration = vm.UptimeRows.Select(r => r.Uptime?.DurationMs ?? 0).DefaultIfEmpty(0).Max();
        return vm.UptimeZoom is { } z ? (z.FromMs, z.ToMs) : (0, duration);
    }

    private void DrawUptimeCompare()
    {
        if (UptimeCompareCanvas is null)
        {
            return;
        }

        UptimeCompareCanvas.Children.Clear();
        if (DataContext is not DetailsViewModel vm || vm.UptimeRows.Count == 0)
        {
            return;
        }

        UptimeCompareCanvas.Height = vm.UptimeRows.Count * UptimeRowH + 20;
        (int from, int to) = UptimeRange(vm);
        double barW = UptimeCompareCanvas.ActualWidth - UptimeNameW - UptimeRateW;
        if (barW < 40 || to <= from)
        {
            return;
        }

        Brush fg = Skin("Skin.Fg", Colors.White);
        Brush muted = Skin("Skin.MutedFg", Colors.LightSlateGray);
        Brush trackBrush = WithOpacity(fg, 0.10);
        Brush grid = WithOpacity(fg, 0.17);
        double bottom = vm.UptimeRows.Count * UptimeRowH;

        int step = NiceSeconds((to - from) / 1000.0 / Math.Max(barW / 64.0, 1.0));
        for (int s = (from + 999) / 1000 / step * step; s * 1000L <= to; s += step)
        {
            if (s * 1000L < from)
            {
                continue;
            }

            double x = UptimeNameW + (s * 1000.0 - from) / (to - from) * barW;
            UptimeCompareCanvas.Children.Add(MakeLine(x, 0, x, bottom, grid));
            TextBlock t = AxisLabel(DetailsViewModel.ClockText(s), muted);
            Canvas.SetLeft(t, x - t.DesiredSize.Width / 2);
            Canvas.SetTop(t, bottom + 2);
            UptimeCompareCanvas.Children.Add(t);
        }

        for (int i = 0; i < vm.UptimeRows.Count; i++)
        {
            UptimeRow row = vm.UptimeRows[i];
            double y = i * UptimeRowH;
            double barY = y + (UptimeRowH - UptimeBarH) / 2;
            AddText(row.Name, 4, y, UptimeNameW - 14, row.IsSelected ? fg : muted, row.IsSelected, TextAlignment.Left);
            AddRect(UptimeCompareCanvas, UptimeNameW, barY, barW, UptimeBarH, trackBrush, 2);
            if (row.Uptime is { } u)
            {
                DrawStrip(UptimeCompareCanvas, u, from, to, UptimeNameW, barY, barW, UptimeBarH);
            }

            AddText(row.RateText, UptimeNameW + barW + 6, y, UptimeRateW - 8, row.RateBrush, true, TextAlignment.Right);
        }

        void AddText(string text, double x, double y, double width, Brush brush, bool bold, TextAlignment align)
        {
            var t = new TextBlock
            {
                Text = text, Width = width, FontSize = 12, Foreground = brush, TextAlignment = align,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
            };
            t.Measure(Inf);
            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, y + (UptimeRowH - t.DesiredSize.Height) / 2);
            UptimeCompareCanvas.Children.Add(t);
        }
    }

    /// <summary>위쪽 띠의 공백을 누르면 가동률 탭에서 그 자리를 확대해 보여 준다. 공백이 아닌 곳이면 탭만 연다.</summary>
    private void OnUptimeStripClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not DetailsViewModel { AttackUptime: { DurationMs: > 0 } u } vm || UptimeCanvas.ActualWidth <= 0)
        {
            return;
        }

        double msPerPx = u.DurationMs / UptimeCanvas.ActualWidth;
        if (UptimeGaps.At(u, e.GetPosition(UptimeCanvas).X * msPerPx, GapSlackPx * msPerPx) is { } gap)
        {
            vm.ZoomToGap(gap);
        }

        Tabs.SelectedItem = UptimeTab;
    }

    /// <summary>누구의 띠든 공백을 누르면 그 시간대로 확대한다. 이름을 누르면 그 사람으로 바꾼다.</summary>
    private void OnUptimeCompareClick(object sender, MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(UptimeCompareCanvas);
        double barW = UptimeCompareCanvas.ActualWidth - UptimeNameW - UptimeRateW;
        int index = (int)(p.Y / UptimeRowH);
        if (DataContext is not DetailsViewModel vm || index < 0 || index >= vm.UptimeRows.Count || barW < 40)
        {
            return;
        }

        UptimeRow row = vm.UptimeRows[index];
        if (p.X < UptimeNameW - 8)
        {
            vm.SelectMember(row.Uid);
            return;
        }

        (int from, int to) = UptimeRange(vm);
        double msPerPx = (to - from) / barW;
        if (UptimeGaps.At(row.Uptime, from + (p.X - UptimeNameW) * msPerPx, GapSlackPx * msPerPx) is { } gap)
        {
            vm.ZoomToGap(gap);
        }
    }

    private void OnGapClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DetailsViewModel vm && (sender as FrameworkElement)?.DataContext is UptimeGapVM row)
        {
            vm.ZoomToGap(row.Gap);
        }
    }

    private void OnUptimeLongest(object sender, RoutedEventArgs e) => (DataContext as DetailsViewModel)?.ZoomToLongestGap();

    private void OnUptimeWhole(object sender, RoutedEventArgs e) => (DataContext as DetailsViewModel)?.ShowWholeFight();
}
