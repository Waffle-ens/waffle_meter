using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>설정 창의 줄 제목에 붙이는 이름표: 이 줄이 바꾸는 설정 키(쉼표로 여러 개). 섹션 제목에 붙이면 줄이 따로 없는
/// 섹션 전체의 키다. 빠진 줄은 <c>SettingRowCoverageTests</c> 가 잡는다.</summary>
public static class SettingRow
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.RegisterAttached(
        "Keys", typeof(string), typeof(SettingRow), new PropertyMetadata(null));

    public static string? GetKeys(DependencyObject d) => (string?)d.GetValue(KeysProperty);

    public static void SetKeys(DependencyObject d, string? value) => d.SetValue(KeysProperty, value);

    internal static string[] SplitKeys(DependencyObject d) =>
        (GetKeys(d) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// 기본값과 다른 줄에 점과 ↺ 를, 카드 머리 오른쪽에 "↺ 초기화 N" 을 붙인다. 줄마다 XAML 에 버튼을 적지 않고 이름표가
/// 붙은 제목을 찾아 감싼다 — 새 줄은 이름표만 달면 된다.
/// </summary>
public sealed class SettingRowMarks
{
    private sealed record Row(TextBlock Title, IReadOnlyList<string> Keys, FrameworkElement Mark);

    private sealed record Section(TextBlock Title, Button Reset, List<string> Keys);

    internal const string HostName = "SettingTitleHost";

    private readonly List<Row> _rows = [];
    private readonly List<Section> _sections = [];
    private readonly SettingsViewModel _viewModel;
    private readonly Dispatcher _dispatcher;
    private readonly Style _buttonStyle;
    private bool _queued;

    /// <param name="confirmReset">섹션 이름과 바뀔 항목을 보여 주고 되돌려도 되는지 묻는다.</param>
    public SettingRowMarks(FrameworkElement root, SettingsViewModel viewModel, Func<string, IReadOnlyList<string>, bool> confirmReset)
    {
        _viewModel = viewModel;
        _dispatcher = root.Dispatcher;
        _buttonStyle = (Style)root.FindResource("InlineResetButton");
        Section? section = null;
        foreach (TextBlock title in SettingTitles.In(root).ToArray())
        {
            bool isSection = SettingTitles.IsSection(title);
            string[] keys = SettingRow.SplitKeys(title).Where(SettingsDefaults.CanReset).ToArray();
            if (isSection)
            {
                var reset = new Button { Style = _buttonStyle, Margin = new Thickness(6, 0, -6, 0), Visibility = Visibility.Collapsed };
                section = new Section(title, reset, [.. keys]);
                Section current = section;
                reset.Click += (_, _) =>
                {
                    IReadOnlyList<string> labels = _viewModel.ModifiedLabels(current.Keys);
                    if (labels.Count > 0 && confirmReset(current.Title.Text, labels))
                    {
                        _viewModel.ResetKeys(current.Keys);
                    }
                };
                _sections.Add(section);
                // 카드 머리의 오른쪽, 스위치가 있으면 그 왼쪽.
                var head = (DockPanel)title.Parent;
                DockPanel.SetDock(reset, Dock.Right);
                head.Children.Insert(head.Children.IndexOf(title), reset);
            }
            else if (keys.Length > 0)
            {
                section?.Keys.AddRange(keys);
                FrameworkElement mark = NewMark(title, keys);
                _rows.Add(new Row(title, keys, mark));
                Wrap(title, mark);
            }
        }

        viewModel.PropertyChanged += (_, _) => Queue();
        viewModel.Settings.PropertyChanged += OnChanged;
        viewModel.Theme.Changed += OnChanged;
        Refresh();
    }

    /// <summary>표시를 다시 센 뒤.</summary>
    public event Action? Refreshed;

    /// <summary>이 쪽에서 되돌릴 수 있는 설정 키 전부.</summary>
    public static IReadOnlyList<string> KeysIn(DependencyObject page) =>
        [.. SettingTitles.In(page).SelectMany(t => SettingRow.SplitKeys(t)).Where(SettingsDefaults.CanReset).Distinct()];

    public int RowCount => _rows.Count;

    public int ModifiedRowCount => _rows.Count(r => r.Mark.Visibility == Visibility.Visible);

    /// <summary>창이 닫힐 때. 설정·테마는 앱 수명이라 안 떼면 닫힌 창이 남는다.</summary>
    public void Detach()
    {
        _viewModel.Settings.PropertyChanged -= OnChanged;
        _viewModel.Theme.Changed -= OnChanged;
    }

    public void Refresh()
    {
        HashSet<string> modified = [.. _viewModel.ModifiedKeys(_rows.SelectMany(r => r.Keys).Concat(_sections.SelectMany(s => s.Keys)).Distinct())];
        foreach (Row row in _rows)
        {
            row.Mark.Visibility = row.Keys.Any(modified.Contains) ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (Section section in _sections)
        {
            int count = section.Keys.Distinct().Count(modified.Contains);
            section.Reset.Content = $"↺ 초기화 {count}";
            section.Reset.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        Refreshed?.Invoke();
    }

    private void OnChanged(object? sender, EventArgs e) => Queue();

    // 한 번의 조작이 알림 여러 개를 낸다(되돌리기는 모든 바인딩을 다시 읽는다). 끝난 뒤 한 번만 센다.
    private void Queue()
    {
        if (_queued)
        {
            return;
        }

        _queued = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _queued = false;
            Refresh();
        });
    }

    private FrameworkElement NewMark(TextBlock title, string[] keys)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Skin.Accent");
        var undo = new Button
        {
            Content = "↺", Style = _buttonStyle, FontSize = 14, Margin = new Thickness(2, -2, 0, -2), ToolTip = "기본값과 다릅니다. 누르면 기본값으로 되돌립니다.",
        };
        undo.Click += (_, _) => _viewModel.ResetKeys(keys);
        // 제목에 지금 값이 들어 있는 줄이 있다("투명도 — 80%"). 읽는 순간의 제목을 쓴다.
        undo.SetBinding(AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = title, StringFormat = "{0} 기본값으로 되돌리기" });
        return new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Children = { dot, undo } };
    }

    private static void Wrap(TextBlock title, FrameworkElement mark)
    {
        if (title.Parent is not Panel parent)
        {
            throw new InvalidOperationException($"설정 줄 제목 '{title.Text}' 은 패널의 직접 자식이어야 합니다.");
        }

        int index = parent.Children.IndexOf(title);
        parent.Children.RemoveAt(index);
        var host = new DockPanel { Name = HostName, Margin = title.Margin, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = title.VerticalAlignment };
        Grid.SetRow(host, Grid.GetRow(title));
        Grid.SetColumn(host, Grid.GetColumn(title));
        Grid.SetColumnSpan(host, Grid.GetColumnSpan(title));
        DockPanel.SetDock(host, DockPanel.GetDock(title));
        title.Margin = default;
        DockPanel.SetDock(mark, Dock.Right);
        host.Children.Add(mark);
        host.Children.Add(title);
        parent.Children.Insert(index, host);
    }
}

/// <summary>설정 창에 적힌 줄 제목과 섹션 제목.</summary>
internal static class SettingTitles
{
    /// <summary>화면에 놓인 순서대로. 논리 트리를 걷는다 — 접혀 있는 탭은 시각 트리가 아직 없다.</summary>
    public static IEnumerable<TextBlock> In(DependencyObject node)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is TextBlock text)
            {
                if (SettingRow.GetKeys(text) is not null || IsSection(text) || HasStyle(text, "SettingTitle"))
                {
                    yield return text;
                }

                continue;
            }

            foreach (TextBlock found in In(child))
            {
                yield return found;
            }
        }
    }

    public static bool IsSection(TextBlock text) => HasStyle(text, "SectionHeader");

    public static bool HasStyle(TextBlock text, string key) => text.Style is { } style && ReferenceEquals(style, text.TryFindResource(key));
}

/// <summary>설정 검색이 고르는 자리 하나.</summary>
public sealed record SettingSearchHit(SettingsSearchEntry Entry, TextBlock Title);

/// <summary>설정 창에 실제로 적힌 글에서 검색 목록을 만든다. 따로 적은 색인이 없으므로 줄을 더하거나 문구를 바꾸면
/// 검색도 같이 바뀐다.</summary>
public static class SettingSearchIndex
{
    /// <param name="panels">탭 키와 그 탭의 내용.</param>
    /// <param name="tabLabel">탭 키의 화면 이름.</param>
    public static IReadOnlyList<SettingSearchHit> Build(IEnumerable<(string Tab, FrameworkElement Panel)> panels, Func<string, string> tabLabel)
    {
        var hits = new List<SettingSearchHit>();
        foreach ((string tab, FrameworkElement panel) in panels)
        {
            string section = string.Empty;
            foreach (TextBlock title in SettingTitles.In(panel))
            {
                if (title.Text.Length == 0 || IsHidden(title, panel))
                {
                    continue;
                }

                bool isSection = SettingTitles.IsSection(title);
                section = isSection ? title.Text : section;
                string[] keys = SettingRow.SplitKeys(title);
                hits.Add(new SettingSearchHit(
                    new SettingsSearchEntry(tab, tabLabel(tab), isSection ? string.Empty : section, title.Text, Description(title), keys), title));
            }
        }

        return hits;
    }

    // 조건이 안 맞아 접혀 있는 줄은 골라도 갈 곳이 없다. 탭 자체가 접힌 것은 상관없다 — 고르면 열린다.
    private static bool IsHidden(DependencyObject node, FrameworkElement panel)
    {
        for (DependencyObject? at = node; at is not null && !ReferenceEquals(at, panel); at = LogicalTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: not Visibility.Visible })
            {
                return true;
            }
        }

        return false;
    }

    private static string Description(TextBlock title)
    {
        // 변경 표시가 제목을 한 겹 감싸고 있을 수 있다.
        FrameworkElement anchor = title.Parent is DockPanel { Name: SettingRowMarks.HostName } host ? host : title;
        return (After(anchor).FirstOrDefault(IsDescription)
            // 카드 제목 옆에 설명이 없으면 카드 머리 바로 아래의 안내 글이 그 설명이다.
            ?? (SettingTitles.IsSection(title) && anchor.Parent is FrameworkElement head
                ? (After(head).FirstOrDefault() as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault(IsDescription)
                : null) as UIElement) is TextBlock found ? found.Text : string.Empty;

        static IEnumerable<UIElement> After(FrameworkElement at) => at.Parent is Panel parent
            ? parent.Children.OfType<UIElement>().SkipWhile(c => !ReferenceEquals(c, at)).Skip(1) : [];

        static bool IsDescription(UIElement e) =>
            e is TextBlock t && (SettingTitles.HasStyle(t, "SettingDesc") || SettingTitles.HasStyle(t, "SectionNote"));
    }
}
