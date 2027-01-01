using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>왼쪽 탐색의 한 줄.</summary>
public sealed record SettingsNavItem(SettingsPage Page, Geometry Icon)
{
    public string Key => Page.Key;

    public string Group => Page.Group;

    public string Title => Page.Title;

    public override string ToString() => Title; // 화면 낭독기가 읽는 이름
}

/// <summary>
/// 카드 안의 설정 한 줄. 첫 자식은 글(제목 + 설명), 둘째는 오른쪽 조작이다. 폭이 모자라면 조작이 글 아래로 내려간다.
/// 위쪽 구분선과 하위 줄의 연결선도 여기서 그린다.
/// </summary>
public sealed class SettingRowPanel : Panel
{
    private const double Side = 16;
    private const double ChildIndent = 40;
    private const double Gap = 16;
    private const double StackGap = 8;
    private const double MinTextWidth = 150;
    private const double InactiveOpacity = 0.42;

    public static readonly DependencyProperty IsChildProperty = Register(nameof(IsChild), false);
    public static readonly DependencyProperty IsStackedProperty = Register(nameof(IsStacked), false);
    public static readonly DependencyProperty LineBrushProperty = Register<Brush?>(nameof(LineBrush), null);
    public static readonly DependencyProperty ConnectorBrushProperty = Register<Brush?>(nameof(ConnectorBrush), null);
    public static readonly DependencyProperty ActiveWhenProperty = DependencyProperty.Register(
        nameof(ActiveWhen), typeof(bool), typeof(SettingRowPanel), new PropertyMetadata(true, (d, _) => ((SettingRowPanel)d).ApplyActive()));

    private bool _below;

    public SettingRowPanel()
    {
        IsEnabledChanged += (_, _) => ApplyActive();
        Loaded += (_, _) =>
        {
            ApplyActive();
            NameControl();
        };
    }

    // 스위치·목록·슬라이더에는 글자가 없어서, 화면 낭독기에 줄 제목을 이름으로 준다.
    private void NameControl()
    {
        Control? control = InternalChildren.Count < 2 ? null
            : InternalChildren[1] as Control ?? (InternalChildren[1] as StackPanel)?.Children.OfType<Slider>().FirstOrDefault();
        if (control is not null and not Button && AutomationProperties.GetName(control).Length == 0
            && SettingTitles.In(this).FirstOrDefault() is { } title)
        {
            AutomationProperties.SetLabeledBy(control, title);
        }
    }

    /// <summary>위 줄에 딸린 설정. 들여 쓰고 연결선을 긋는다.</summary>
    public bool IsChild { get => (bool)GetValue(IsChildProperty); set => SetValue(IsChildProperty, value); }

    /// <summary>폭과 상관없이 조작을 글 아래에 둔다.</summary>
    public bool IsStacked { get => (bool)GetValue(IsStackedProperty); set => SetValue(IsStackedProperty, value); }

    public Brush? LineBrush { get => (Brush?)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    public Brush? ConnectorBrush { get => (Brush?)GetValue(ConnectorBrushProperty); set => SetValue(ConnectorBrushProperty, value); }

    /// <summary>이 설정이 지금 의미가 있는가. 아니면 흐리게만 한다 — 미리 맞춰 둘 수 있게 조작은 막지 않는다.</summary>
    public bool ActiveWhen { get => (bool)GetValue(ActiveWhenProperty); set => SetValue(ActiveWhenProperty, value); }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(SettingRowPanel),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private double Left => IsChild ? ChildIndent : Side;

    private double Top => IsChild ? 8 : 10;

    private double MinRowHeight => IsChild ? 42 : 48;

    // 막힌 조작은 자기 스타일이 이미 흐리게 그린다. 여기서 또 흐리면 두 번 먹어 안 보인다.
    private void ApplyActive()
    {
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            if (ActiveWhen || (i > 0 && !IsEnabled))
            {
                InternalChildren[i].ClearValue(OpacityProperty);
            }
            else
            {
                InternalChildren[i].Opacity = InactiveOpacity;
            }
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        double inner = double.IsInfinity(available.Width) ? 600 : Math.Max(0, available.Width - Left - Side);
        UIElement[] shown = Shown();
        double height = 0;
        if (shown.Length == 2 && !IsStacked)
        {
            shown[1].Measure(new Size(inner, double.PositiveInfinity));
            double control = shown[1].DesiredSize.Width;
            _below = control + Gap + MinTextWidth > inner;
            shown[0].Measure(new Size(_below ? inner : inner - control - Gap, double.PositiveInfinity));
            height = _below
                ? shown[0].DesiredSize.Height + StackGap + shown[1].DesiredSize.Height
                : Math.Max(shown[0].DesiredSize.Height, shown[1].DesiredSize.Height);
        }
        else
        {
            _below = true;
            foreach (UIElement child in shown)
            {
                child.Measure(new Size(inner, double.PositiveInfinity));
                height += child.DesiredSize.Height + (height > 0 ? StackGap : 0);
            }
        }

        return new Size(double.IsInfinity(available.Width) ? inner + Left + Side : available.Width, Math.Max(MinRowHeight, height + (2 * Top)));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double inner = Math.Max(0, final.Width - Left - Side);
        UIElement[] shown = Shown();
        if (!_below && shown.Length == 2)
        {
            Size text = shown[0].DesiredSize, control = shown[1].DesiredSize;
            shown[0].Arrange(new Rect(Left, (final.Height - text.Height) / 2, Math.Max(0, inner - control.Width - Gap), text.Height));
            shown[1].Arrange(new Rect(Left + inner - control.Width, (final.Height - control.Height) / 2, control.Width, control.Height));
            return final;
        }

        double total = shown.Sum(c => c.DesiredSize.Height) + (StackGap * Math.Max(0, shown.Length - 1));
        double y = (final.Height - total) / 2;
        foreach (UIElement child in shown)
        {
            child.Arrange(new Rect(Left, y, inner, child.DesiredSize.Height));
            y += child.DesiredSize.Height + StackGap;
        }

        return final;
    }

    private UIElement[] Shown() => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToArray();

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (LineBrush is { } line)
        {
            dc.DrawRectangle(line, null, new Rect(Left, 0, Math.Max(0, ActualWidth - Left - Side), 1));
        }

        if (IsChild && ConnectorBrush is { } brush)
        {
            const double x = 24, r = 6;
            double y = Math.Round(ActualHeight / 2);
            var figure = new PathFigure { StartPoint = new Point(x, 0), IsFilled = false };
            figure.Segments.Add(new LineSegment(new Point(x, y - r), true));
            figure.Segments.Add(new ArcSegment(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true));
            figure.Segments.Add(new LineSegment(new Point(x + 9, y), true));
            dc.PushOpacity(0.55);
            dc.DrawGeometry(null, new Pen(brush, 1.5), new PathGeometry([figure]));
            dc.Pop();
        }
    }
}

/// <summary>같은 폭의 칸을 늘어놓는다. 칸 수는 폭이 허락하는 만큼, 많아야 <see cref="MaxColumns"/> 이다.</summary>
public sealed class CardGrid : Panel
{
    private const double Gap = 8;

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
        nameof(MaxColumns), typeof(int), typeof(CardGrid), new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(
        nameof(MinColumnWidth), typeof(double), typeof(CardGrid), new FrameworkPropertyMetadata(150d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }

    private int Columns(double width) => Math.Clamp((int)((width + Gap) / (MinColumnWidth + Gap)), 1, MaxColumns);

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 600 : available.Width;
        int columns = Columns(width);
        double cell = Math.Max(0, (width - (Gap * (columns - 1))) / columns);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(cell, double.PositiveInfinity));
        }

        double[] rows = RowHeights(columns);
        return new Size(width, rows.Sum() + (Gap * Math.Max(0, rows.Length - 1)));
    }

    protected override Size ArrangeOverride(Size final)
    {
        int columns = Columns(final.Width);
        double cell = Math.Max(0, (final.Width - (Gap * (columns - 1))) / columns);
        double[] rows = RowHeights(columns);
        double y = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect(i % columns * (cell + Gap), y, cell, rows[i / columns]));
            if (i % columns == columns - 1)
            {
                y += rows[i / columns] + Gap;
            }
        }

        return final;
    }

    private double[] RowHeights(int columns) =>
        InternalChildren.Cast<UIElement>().Chunk(columns).Select(row => row.Max(c => c.DesiredSize.Height)).ToArray();
}

/// <summary>두 줄이 넘는 설명을 접고 "더 보기" 를 붙인다. 실제로 넘칠 때만 나온다.</summary>
internal static class SettingDescFold
{
    private const double LineHeight = 17;
    private const double FoldedHeight = (2 * LineHeight) + 1;

    public static void Attach(FrameworkElement root)
    {
        var buttonStyle = (Style)root.FindResource("MoreButton");
        foreach (TextBlock desc in Descriptions(root).ToArray())
        {
            // 가로로 늘어놓는 자리에서는 아래에 버튼을 붙일 수 없다.
            if (desc.Parent is StackPanel { Orientation: Orientation.Vertical } parent)
            {
                Attach(desc, parent, buttonStyle);
            }
        }
    }

    private static void Attach(TextBlock desc, StackPanel parent, Style buttonStyle)
    {
        bool open = false;
        var more = new Button { Style = buttonStyle, Visibility = Visibility.Collapsed };
        parent.Children.Insert(parent.Children.IndexOf(desc) + 1, more);
        desc.LineHeight = LineHeight;
        desc.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        desc.TextTrimming = TextTrimming.CharacterEllipsis;
        Apply();
        more.Click += (_, _) =>
        {
            open = !open;
            Apply();
        };
        desc.SizeChanged += (_, _) => Update();
        desc.IsVisibleChanged += (_, _) => Update();

        void Apply()
        {
            desc.MaxHeight = open ? double.PositiveInfinity : FoldedHeight;
            more.Content = open ? "접기" : "더 보기";
        }

        void Update() => more.Visibility = desc.IsVisible && desc.ActualWidth > 0 && FullHeight(desc) > FoldedHeight
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private static double FullHeight(TextBlock desc)
    {
        var probe = new TextBlock
        {
            Text = desc.Text, TextWrapping = TextWrapping.Wrap, FontFamily = desc.FontFamily, FontSize = desc.FontSize, FontWeight = desc.FontWeight,
            LineHeight = LineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        probe.Measure(new Size(desc.ActualWidth, double.PositiveInfinity));
        return probe.DesiredSize.Height;
    }

    private static IEnumerable<TextBlock> Descriptions(DependencyObject node)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is TextBlock text)
            {
                if (SettingTitles.HasStyle(text, "SettingDesc"))
                {
                    yield return text;
                }

                continue;
            }

            foreach (TextBlock found in Descriptions(child))
            {
                yield return found;
            }
        }
    }
}
