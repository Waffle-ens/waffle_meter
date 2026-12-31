using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>상세창의 DPS 그래프. 외부 차트 라이브러리 없이 Canvas 에 그린다(소프트웨어 렌더).</summary>
public partial class DetailWindow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Size Inf = new(double.PositiveInfinity, double.PositiveInfinity);
    private static readonly Brush TipBackBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xF2, 0x0F, 0x17, 0x2A)));

    private const double LaneRowH = 16.0;
    private const double PadT = 6.0, PadB = 18.0, PadR = 12.0;
    private const double LeftGutter = 48.0; // holds the y-axis DPS value labels

    private INotifyPropertyChanged? _boundVm;
    private GraphLayout? _layout;                       // last-drawn mapping, so hover reads without re-laying-out
    private readonly List<UIElement> _hoverElements = [];
    private readonly List<UIElement> _pinElements = [];
    private int? _emphasizedUid;                        // 범례에서 커서를 올린 사람

    /// <summary>시점을 고정할 때 창을 활성화해도 되는가. 이 창은 눌러도 포커스를 가져오지 않는 창이라(NOACTIVATE) 방향키가
    /// 게임으로 간다. 게임이 앞에 있으면 포커스를 뺏지 않고 ‹ › 버튼으로 옮기게 두고, 게임이 앞이 아닐 때만 활성화해서
    /// 방향키를 받는다.</summary>
    public Func<bool>? MayTakeFocus { get; init; }

    private sealed record GraphLayout(
        double PlotLeft, double PlotRight, double PlotTop, double PlotBottom, double TopY, double Peak, DpsGraphModel Graph)
    {
        public double X(double sec) =>
            PlotLeft + Math.Clamp(sec / Graph.DurationSec, 0, 1) * (PlotRight - PlotLeft);

        public double Y(double dps) => PlotBottom - dps / Peak * (PlotBottom - PlotTop);

        public double Sec(double x) => (x - PlotLeft) / (PlotRight - PlotLeft) * Graph.DurationSec;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_boundVm != null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundVm = e.NewValue as INotifyPropertyChanged;
        if (_boundVm != null)
        {
            _boundVm.PropertyChanged += OnViewModelPropertyChanged;
        }

        DrawGraph();
        DrawUptime();
        DrawUptimeCompare();
        SyncRangeTab();
        DrawRangeGraph();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        bool all = string.IsNullOrEmpty(e.PropertyName); // "everything changed"
        if (all || e.PropertyName == nameof(DetailsViewModel.Graph))
        {
            DrawGraph();
        }

        if (e.PropertyName == nameof(DetailsViewModel.PinnedSlot))
        {
            DrawPin();
        }

        if (all || e.PropertyName == nameof(DetailsViewModel.AttackUptime))
        {
            DrawUptime();
        }

        if (all || e.PropertyName is nameof(DetailsViewModel.UptimeRows) or nameof(DetailsViewModel.UptimeZoom))
        {
            DrawUptimeCompare();
        }

        if (all || e.PropertyName == nameof(DetailsViewModel.RangeGraph))
        {
            DrawRangeGraph();
        }

        if (e.PropertyName == nameof(DetailsViewModel.SelectedRanges))
        {
            DrawRangeSelection();
        }
    }

    private void OnMemberClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DetailsViewModel vm && (sender as FrameworkElement)?.DataContext is DetailMemberVM m)
        {
            vm.SelectMember(m.Uid);
        }
    }

    private Brush Skin(string key, Color fallback) =>
        TryFindResource(key) as Brush ?? Frozen(new SolidColorBrush(fallback));

    private static Brush WithOpacity(Brush brush, double opacity)
    {
        Brush copy = brush.Clone();
        copy.Opacity = opacity;
        return Frozen(copy);
    }

    private void DrawGraph()
    {
        if (GraphCanvas is null)
        {
            return;
        }

        GraphCanvas.Children.Clear();
        _hoverElements.Clear();
        _pinElements.Clear();
        _layout = null;

        if (DataContext is not DetailsViewModel vm || vm.Graph is not { } g)
        {
            return; // tab is disabled via HasGraph in this state; nothing to draw
        }

        double w = GraphCanvas.ActualWidth;
        double h = GraphCanvas.ActualHeight;
        if (w < 80 || h < 70)
        {
            return; // not yet arranged (e.g. tab never shown) — SizeChanged will call back when it is
        }

        Brush axisText = Skin("Skin.MutedFg", Colors.LightSlateGray);
        Brush fg = Skin("Skin.Fg", Colors.White);
        Brush gridMajor = WithOpacity(fg, 0.17);
        Brush gridMinor = WithOpacity(fg, 0.07);

        int buffRows = g.Buffs.Count; // already capped + colour-assigned by the view model
        double plotLeft = LeftGutter;
        double plotRight = w - PadR;
        double plotBottom = h - PadB;
        double plotW = plotRight - plotLeft;

        // Fit the buff-lane stack + chart into the height we have: when many buffs meet a short window, shrink the
        // lane rows (down to a floor) so the chart always keeps a usable height instead of collapsing to nothing.
        double laneGap = buffRows > 0 ? 6.0 : 0.0;
        const double minPlotH = 70.0;
        double avail = plotBottom - PadT;
        double laneRowH = LaneRowH;
        double laneH = buffRows * laneRowH;
        if (buffRows > 0 && laneH + laneGap + minPlotH > avail)
        {
            laneRowH = Math.Max(5.0, (avail - laneGap - minPlotH) / buffRows);
            laneH = buffRows * laneRowH;
        }

        double plotTop = PadT + laneH + laneGap;
        double plotH = plotBottom - plotTop;
        if (plotW < 40 || plotH < 24)
        {
            return; // too small to be a chart; leave blank rather than draw garbage
        }

        IReadOnlyList<DpsGraphCurve> curves = vm.VisibleCurves;
        double peak = DpsCurve.ScaleTop(curves.Select(c => c.Curve), g.Mode);
        var lay = new GraphLayout(plotLeft, plotRight, plotTop, plotBottom, PadT, peak, g);

        // Time (x) grid spans the buff lanes AND the plot, so the two share one time ruler.
        int majorStep = NiceSeconds(g.DurationSec / Math.Max(plotW / 64.0, 1.0));
        for (int s = 0; s <= g.DurationSec; s += majorStep)
        {
            double x = lay.X(s);
            GraphCanvas.Children.Add(MakeLine(x, PadT, x, plotBottom, gridMajor));
            TextBlock t = AxisLabel(DetailsViewModel.ClockText(s), axisText);
            Canvas.SetLeft(t, Math.Clamp(x - t.DesiredSize.Width / 2, 0, w - t.DesiredSize.Width));
            Canvas.SetTop(t, plotBottom + 3);
            GraphCanvas.Children.Add(t);
        }

        foreach (double frac in new[] { 0.0, 0.5, 1.0 })
        {
            double y = plotBottom - frac * plotH;
            GraphCanvas.Children.Add(MakeLine(plotLeft, y, plotRight, y, frac == 0.0 ? gridMajor : gridMinor));
            TextBlock t = AxisLabel(Compact((long)Math.Round(peak * frac)), axisText);
            Canvas.SetLeft(t, plotLeft - 5 - t.DesiredSize.Width);
            Canvas.SetTop(t, Math.Clamp(y - t.DesiredSize.Height / 2, PadT, plotBottom));
            GraphCanvas.Children.Add(t);
        }

        // 보고 있는 사람을 맨 위에, 범례에서 짚은 사람을 그보다 위에 그린다.
        DpsGraphCurve? selected = curves.FirstOrDefault(c => c.Uid == vm.Uid);
        var clip = new RectangleGeometry(new Rect(plotLeft, plotTop, plotW, plotH));
        clip.Freeze();
        foreach (DpsGraphCurve c in curves
                     .OrderBy(c => c.Uid == _emphasizedUid ? 2 : c.Uid == vm.Uid ? 1 : 0))
        {
            bool strong = _emphasizedUid is { } e ? c.Uid == e : c.Uid == vm.Uid || curves.Count == 1;
            bool faded = _emphasizedUid is not null && !strong;
            DrawCurve(GraphCanvas, lay, c, clip, strong ? 2.6 : 1.5, faded ? 0.22 : strong ? 1.0 : 0.72,
                fill: strong && (c == selected || curves.Count == 1));
        }

        if (selected is { Curve.Average: > 0 and var avg } && avg <= peak)
        {
            double ay = lay.Y(avg);
            Line avgLine = MakeLine(plotLeft, ay, plotRight, ay, WithOpacity(fg, 0.55));
            avgLine.StrokeDashArray = [4, 3];
            GraphCanvas.Children.Add(avgLine);
            TextBlock t = AxisLabel($"평균 {Compact((long)Math.Round(avg))}/s", fg);
            Canvas.SetLeft(t, plotRight - t.DesiredSize.Width - 2);
            Canvas.SetTop(t, Math.Clamp(ay - t.DesiredSize.Height - 1, plotTop, plotBottom - t.DesiredSize.Height));
            GraphCanvas.Children.Add(t);
        }

        // Buff lanes (one row per class buff): a faint full-width track shows the row's extent, and the solid
        // bands on top are the uptime. The lane colour matches the legend chip above the chart.
        Brush track = WithOpacity(fg, 0.07);
        for (int r = 0; r < buffRows; r++)
        {
            DpsGraphBuff buff = g.Buffs[r];
            double rowY = PadT + r * laneRowH;
            double bandH = Math.Max(3.0, laneRowH - 5.0);
            AddRect(GraphCanvas, plotLeft, rowY, plotW, bandH, track, 2);
            foreach ((double startSec, double endSec) in buff.Spans)
            {
                double x0 = lay.X(startSec);
                AddRect(GraphCanvas, x0, rowY, Math.Max(2.0, lay.X(endSec) - x0), bandH, buff.LaneBrush, 2);
            }
        }

        _layout = lay;
        DrawPin();
    }

    private static void DrawCurve(Canvas canvas, GraphLayout lay, DpsGraphCurve c, Geometry clip, double thickness, double opacity, bool fill)
    {
        // 3초 평균은 피해가 없던 구간에서 선을 끊는다. 나머지 둘은 앞 시간을 끌고 오는 값이라 끊을 자리가 없다.
        bool broken = lay.Graph.Mode == DpsCurveMode.ThreeSeconds;
        IReadOnlyList<(double Sec, double Value)> data = c.Curve.Points;
        int i = 0;
        while (i < data.Count)
        {
            if (broken && data[i].Value <= 0)
            {
                i++;
                continue;
            }

            var pts = new List<Point>();
            for (; i < data.Count && (!broken || data[i].Value > 0); i++)
            {
                pts.Add(new Point(lay.X(data[i].Sec), lay.Y(data[i].Value)));
            }

            if (pts.Count == 1)
            {
                AddDot(canvas.Children.Add, pts[0].X, pts[0].Y, 5, c.Brush, null, opacity);
                continue;
            }

            if (fill)
            {
                canvas.Children.Add(CurvePath(pts, broken, lay.PlotBottom, c, clip, 0, 0.16 * opacity));
            }

            canvas.Children.Add(CurvePath(pts, broken, null, c, clip, thickness, opacity));
        }
    }

    /// <summary><paramref name="baseline"/> 이 있으면 그 아래까지 채운 면, 없으면 선.</summary>
    private static System.Windows.Shapes.Path CurvePath(
        IReadOnlyList<Point> pts, bool smooth, double? baseline, DpsGraphCurve c, Geometry clip, double thickness, double opacity)
    {
        var geo = new StreamGeometry();
        using (StreamGeometryContext ctx = geo.Open())
        {
            ctx.BeginFigure(baseline is { } b ? new Point(pts[0].X, b) : pts[0], baseline != null, baseline != null);
            if (baseline != null)
            {
                ctx.LineTo(pts[0], true, false);
            }

            if (smooth)
            {
                SmoothTo(ctx, pts);
            }
            else
            {
                ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
            }

            if (baseline is { } end)
            {
                ctx.LineTo(new Point(pts[^1].X, end), true, false);
            }
        }

        geo.Freeze();
        var path = new System.Windows.Shapes.Path { Data = geo, Clip = clip, Opacity = opacity, IsHitTestVisible = false };
        if (baseline != null)
        {
            path.Fill = c.Brush;
        }
        else
        {
            path.Stroke = c.Brush;
            path.StrokeThickness = thickness;
            path.StrokeLineJoin = PenLineJoin.Round;
            if (c.Dashed)
            {
                path.StrokeDashArray = [3, 2];
            }
        }

        return path;
    }

    // Catmull-Rom control points → a smooth stroke through the points.
    private static void SmoothTo(StreamGeometryContext ctx, IReadOnlyList<Point> p)
    {
        for (int k = 0; k < p.Count - 1; k++)
        {
            Point p0 = p[Math.Max(k - 1, 0)], p1 = p[k], p2 = p[k + 1], p3 = p[Math.Min(k + 2, p.Count - 1)];
            ctx.BezierTo(
                new Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0),
                new Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0),
                p2, true, true);
        }
    }

    // ── 시점: 커서를 따라가는 것과 고정한 것 ──────────────────────────────────────────────────────────────

    private void OnGraphMouseMove(object sender, MouseEventArgs e)
    {
        ClearHover();
        if (_layout is not { } lay || DataContext is not DetailsViewModel vm)
        {
            return;
        }

        Point p = e.GetPosition(GraphCanvas);
        if (p.X < lay.PlotLeft || p.X > lay.PlotRight)
        {
            vm.HoverAt(null);
            return;
        }

        int slot = DpsCurve.SlotAt(lay.Graph.Times, lay.Sec(p.X));
        vm.HoverAt(slot);
        DrawMoment(lay, vm, slot, _hoverElements, pinned: false);
    }

    private void OnGraphClick(object sender, MouseButtonEventArgs e)
    {
        if (_layout is not { } lay || DataContext is not DetailsViewModel vm)
        {
            return;
        }

        Point p = e.GetPosition(GraphCanvas);
        if (p.X < lay.PlotLeft || p.X > lay.PlotRight)
        {
            return;
        }

        vm.PinAt(lay.Sec(p.X));
        if (MayTakeFocus?.Invoke() == true)
        {
            Activate();
            Focus();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (DataContext is DetailsViewModel { HasPin: true } vm && GraphCanvas.IsVisible)
        {
            switch (e.Key)
            {
                case Key.Left: vm.MovePin(-1); e.Handled = true; break;
                case Key.Right: vm.MovePin(1); e.Handled = true; break;
                case Key.Escape: vm.ClearPin(); e.Handled = true; break;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnPinBack(object sender, RoutedEventArgs e) => (DataContext as DetailsViewModel)?.MovePin(-1);

    private void OnPinForward(object sender, RoutedEventArgs e) => (DataContext as DetailsViewModel)?.MovePin(1);

    private void OnPinClear(object sender, RoutedEventArgs e) => (DataContext as DetailsViewModel)?.ClearPin();

    private void DrawPin()
    {
        foreach (UIElement el in _pinElements)
        {
            GraphCanvas.Children.Remove(el);
        }

        _pinElements.Clear();
        if (_layout is { } lay && DataContext is DetailsViewModel { PinnedSlot: { } slot } vm && slot < lay.Graph.Times.Count)
        {
            DrawMoment(lay, vm, slot, _pinElements, pinned: true);
        }
    }

    /// <summary>한 시점의 세로선과 곡선마다의 점, 그리고 시각 꼬리표. 값은 오른쪽 범례가 보여 준다.</summary>
    private void DrawMoment(GraphLayout lay, DetailsViewModel vm, int slot, List<UIElement> into, bool pinned)
    {
        void Add(UIElement el)
        {
            into.Add(el);
            GraphCanvas.Children.Add(el);
        }

        Brush fg = Skin("Skin.Fg", Colors.White);
        double x = lay.X(lay.Graph.Times[slot]);
        Line line = MakeLine(x, lay.TopY, x, lay.PlotBottom, WithOpacity(fg, pinned ? 0.9 : 0.5));
        Add(line);
        IReadOnlyList<DpsGraphCurve> curves = vm.VisibleCurves;
        foreach (DpsGraphCurve c in curves)
        {
            double y = lay.Y(c.Curve.ValueAt(slot));
            if (y >= lay.PlotTop) // 축 위로 넘친 값은 점을 찍을 자리가 없다
            {
                AddDot(el => { Add(el); return 0; }, x, y, 8, c.Brush, OpaqueBackground(), 1.0);
            }
        }

        string text = DetailsViewModel.ClockText(lay.Graph.Times[slot]);
        if (curves.FirstOrDefault(c => c.Uid == (_emphasizedUid ?? vm.Uid)) is { } shown)
        {
            text += $"   {shown.Curve.ValueAt(slot).ToString("N0", Inv)}/s";
        }

        var tip = new Border
        {
            Background = TipBackBrush,
            BorderBrush = Skin("Skin.Accent", Colors.Teal),
            BorderThickness = new Thickness(pinned ? 1.5 : 0.5),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 3, 6, 3),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 11 },
            IsHitTestVisible = false,
        };
        tip.Measure(Inf);
        double tw = tip.DesiredSize.Width;
        double left = x + 8 + tw <= lay.PlotRight ? x + 8 : x - 8 - tw;
        Canvas.SetLeft(tip, Math.Max(left, lay.PlotLeft));
        // 고정한 꼬리표와 커서 꼬리표가 겹치지 않게 위아래로 나눈다.
        Canvas.SetTop(tip, pinned ? lay.PlotTop + 2 : lay.PlotBottom - tip.DesiredSize.Height - 4);
        Add(tip);
    }

    private void ClearHover()
    {
        if (GraphCanvas is null)
        {
            return;
        }

        foreach (UIElement el in _hoverElements)
        {
            GraphCanvas.Children.Remove(el);
        }

        _hoverElements.Clear();
        if (!GraphCanvas.IsMouseOver)
        {
            (DataContext as DetailsViewModel)?.HoverAt(null);
        }
    }

    private void OnLegendClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DetailsViewModel vm && (sender as FrameworkElement)?.DataContext is GraphLegendRowVM row)
        {
            vm.ToggleCurve(row.Uid);
        }
    }

    private void OnLegendEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GraphLegendRowVM { IsOn: true } row)
        {
            Emphasize(row.Uid);
        }
    }

    private void OnLegendLeave(object sender, MouseEventArgs e) => Emphasize(null);

    private void Emphasize(int? uid)
    {
        if (_emphasizedUid != uid)
        {
            _emphasizedUid = uid;
            DrawGraph();
        }
    }

    // ── 그리기 도구 ───────────────────────────────────────────────────────────────────────────────────────

    private static void AddDot(Func<UIElement, int> add, double x, double y, double size, Brush fill, Brush? ring, double opacity)
    {
        var dot = new Ellipse { Width = size, Height = size, Fill = fill, Opacity = opacity, IsHitTestVisible = false };
        if (ring != null)
        {
            dot.Stroke = ring;
            dot.StrokeThickness = 1.5;
        }

        Canvas.SetLeft(dot, x - size / 2);
        Canvas.SetTop(dot, y - size / 2);
        add(dot);
    }

    private static void AddRect(Canvas canvas, double x, double y, double w, double h, Brush fill, double radius)
    {
        var rect = new Rectangle { Width = w, Height = h, RadiusX = radius, RadiusY = radius, Fill = fill, IsHitTestVisible = false };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        canvas.Children.Add(rect);
    }

    private static Line MakeLine(double x1, double y1, double x2, double y2, Brush stroke) => new()
    {
        X1 = x1,
        Y1 = y1,
        X2 = x2,
        Y2 = y2,
        Stroke = stroke,
        StrokeThickness = 1,
        IsHitTestVisible = false,
    };

    /// <summary>크기까지 잰 축 글자.</summary>
    private static TextBlock AxisLabel(string text, Brush brush)
    {
        var t = new TextBlock { Text = text, Foreground = brush, FontSize = 10, IsHitTestVisible = false };
        t.Measure(Inf);
        return t;
    }

    // A "nice" whole-second step ≥ the raw target, so the time labels land on readable boundaries.
    private static int NiceSeconds(double raw)
    {
        int[] steps = [1, 2, 5, 10, 15, 20, 30, 60, 120, 300, 600, 900];
        foreach (int s in steps)
        {
            if (s >= raw)
            {
                return s;
            }
        }

        return steps[^1];
    }

    private static string Compact(long v)
    {
        double d = v;
        return v >= 1_000_000_000 ? (d / 1_000_000_000).ToString("0.#", Inv) + "B"
            : v >= 1_000_000 ? (d / 1_000_000).ToString("0.#", Inv) + "M"
            : v >= 1_000 ? (d / 1_000).ToString("0.#", Inv) + "K"
            : v.ToString(Inv);
    }
}
