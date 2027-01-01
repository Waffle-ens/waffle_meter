using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>설정 검색 결과 한 줄.</summary>
public sealed record SettingsSearchResult(SettingSearchHit Hit)
{
    public string Title => Hit.Entry.Title;

    public string Description => Hit.Entry.Description;

    public string Place => Hit.Entry.Section.Length == 0 ? Hit.Entry.TabLabel : $"{Hit.Entry.TabLabel} › {Hit.Entry.Section}";

    public Visibility DescriptionVisibility => Description.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public override string ToString() => $"{Title}, {Place}"; // 화면 낭독기가 읽는 이름
}

// 창 위쪽 검색칸과 그 아래로 펼쳐지는 결과 목록. 포커스는 늘 검색칸에 두고 목록은 화살표로 옮긴다.
public partial class SettingsWindow
{
    private IReadOnlyList<SettingSearchHit>? _searchIndex; // 목록이 닫히면 버린다 — 조건에 따라 접히는 줄이 있다
    private RowHighlight? _highlight;

    private void InitSearch()
    {
        // 한글을 조합하는 도중에는 글자가 확정될 때까지 TextChanged 가 안 올 수 있다. 조합 갱신도 직접 듣는다.
        TextCompositionManager.AddPreviewTextInputUpdateHandler(SearchBox,
            (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, UpdateSearch));
        PreviewMouseDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && !IsInside(source, SearchBar) && !IsInside(source, SearchDrop))
            {
                CloseSearch();
            }
        };
    }

    // 좁은 창에서는 아이콘만 보이다가 쓰는 동안만 펴진다.
    private void ApplySearchWidth()
    {
        bool folded = IsNarrow && !SearchBox.IsKeyboardFocusWithin && !IsSearchOpen;
        SearchBar.Width = IsNarrow ? (folded ? 32 : 300) : 215;
        SearchBar.Margin = new Thickness(IsNarrow ? 8 : 12, 12, 0, 0);
        SearchDrop.Margin = new Thickness(IsNarrow ? 8 : 12, 50, 12, 12);
        SearchHint.Visibility = folded || SearchBox.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchClear.Visibility = folded || SearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.Foreground = folded ? System.Windows.Media.Brushes.Transparent : (Brush)FindResource("Skin.Fg");
        SearchBox.ToolTip = folded ? "설정 찾기 (Ctrl+K)" : null;
    }

    public bool IsSearchOpen => SearchDrop.Visibility == Visibility.Visible;

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => UpdateSearch();

    private void OnSearchFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        UpdateSearch();
        ApplySearchWidth();
    }

    private void OnSearchBlurred(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not null) // null = 다른 프로그램으로 넘어갔다. 돌아오면 이어서 고른다.
        {
            CloseSearch();
            ApplySearchWidth();
        }
    }

    private void OnSearchClear(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    // 단축키 입력칸은 모든 키를 먼저 가져가므로 여기까지 오지 않는다 — Ctrl+K 를 단축키로 지정할 수 있다.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.K or Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when !IsSearchOpen:
                UpdateSearch();
                break;
            case Key.Down or Key.Up when SearchResults.Items.Count > 0:
                int count = SearchResults.Items.Count;
                SearchResults.SelectedIndex = (SearchResults.SelectedIndex + (e.Key == Key.Down ? 1 : count - 1)) % count;
                SearchResults.ScrollIntoView(SearchResults.SelectedItem);
                break;
            case Key.Enter when IsSearchOpen && SearchResults.SelectedItem is SettingsSearchResult result:
                GoTo(result.Hit);
                break;
            case Key.Escape when IsSearchOpen:
                CloseSearch();
                break;
            case Key.Escape when SearchBox.Text.Length > 0:
                SearchBox.Clear();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnSearchResultClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SettingsSearchResult result)
        {
            e.Handled = true;
            GoTo(result.Hit);
        }
    }

    private void UpdateSearch()
    {
        string query = SearchBox.Text;
        ApplySearchWidth();
        if (string.IsNullOrWhiteSpace(query) || !SearchBox.IsKeyboardFocusWithin)
        {
            CloseSearch();
            return;
        }

        _highlight?.Remove(); // 다시 찾기 시작했으면 앞에서 찾은 표시는 지난 것이다
        _highlight = null;
        _searchIndex ??= BuildSearchIndex();
        Dictionary<SettingsSearchEntry, SettingSearchHit> byEntry = new(ReferenceEqualityComparer.Instance);
        foreach (SettingSearchHit hit in _searchIndex)
        {
            byEntry[hit.Entry] = hit;
        }

        SettingsSearchResult[] results = SettingsSearch.Find(_searchIndex.Select(h => h.Entry), query)
            .Select(e => new SettingsSearchResult(byEntry[e])).ToArray();
        SearchResults.ItemsSource = results;
        SearchResults.SelectedIndex = results.Length > 0 ? 0 : -1;
        if (results.Length > 0)
        {
            SearchResults.ScrollIntoView(results[0]);
        }

        SearchResults.Visibility = results.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchEmpty.Visibility = results.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchEmpty.Text = $"'{query.Trim()}'에 맞는 설정이 없습니다. 다른 말이나 초성으로 찾아보세요.";
        SearchDrop.Visibility = Visibility.Visible;
    }

    private void CloseSearch()
    {
        SearchDrop.Visibility = Visibility.Collapsed;
        _searchIndex = null;
    }

    private IReadOnlyList<SettingSearchHit> BuildSearchIndex()
    {
        IEnumerable<(string Tab, FrameworkElement Panel)> panels = SettingsPages.All.Select(p => (p.Key, PanelOf(p.Key)));
        return SettingSearchIndex.Build(panels, tab => SettingsPages.Find(tab).Title);
    }

    /// <summary>다른 창에서 이 설정의 줄을 연다.</summary>
    public void GoToSetting(string key) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (BuildSearchIndex().FirstOrDefault(h => SettingRow.SplitKeys(h.Title).Contains(key)) is { } hit)
        {
            GoTo(hit);
        }
    });

    private void GoTo(SettingSearchHit hit)
    {
        CloseSearch();
        _viewModel.SelectedNav = hit.Entry.Tab;
        ShowNav(hit.Entry.Tab);
        ScrollTo(hit.Title);
        // 처음 여는 탭은 바인딩이 한 박자 늦게 채워지며 높이가 바뀐다. 다 채워진 뒤 자리를 다시 잡는다.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            FrameworkElement row = ScrollTo(hit.Title);
            _highlight?.Remove();
            _highlight = RowHighlight.Show(row);
        });
    }

    private FrameworkElement ScrollTo(TextBlock title)
    {
        FrameworkElement row = RowOf(title);
        double top = row.TranslatePoint(default, (UIElement)ContentScroll.Content).Y;
        ContentScroll.ScrollToVerticalOffset(Math.Max(0, top - (ContentScroll.ViewportHeight / 4)));
        ContentScroll.UpdateLayout();
        return row;
    }

    /// <summary>제목이 든 줄 전체(설명과 오른쪽 조작까지). 다른 제목이 섞이기 직전까지 올라간다.</summary>
    private static FrameworkElement RowOf(TextBlock title)
    {
        FrameworkElement row = title;
        while (row.Parent is Panel or Border && row.Parent is FrameworkElement parent
               && parent.ActualHeight <= 170 && SettingTitles.In(parent).Take(2).Count() == 1)
        {
            row = parent;
        }

        return row;
    }

    private static bool IsInside(DependencyObject node, DependencyObject host)
    {
        for (DependencyObject? at = node; at is not null;
             at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, host))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>찾아간 줄에 두른 테두리. 잠시 뒤 스스로 옅어져 사라진다.</summary>
    private sealed class RowHighlight : Adorner
    {
        private readonly AdornerLayer _layer;

        private RowHighlight(FrameworkElement row, AdornerLayer layer) : base(row)
        {
            _layer = layer;
            IsHitTestVisible = false;
        }

        public static RowHighlight? Show(FrameworkElement row)
        {
            if (AdornerLayer.GetAdornerLayer(row) is not { } layer)
            {
                return null;
            }

            var mark = new RowHighlight(row, layer);
            layer.Add(mark);
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(2200) };
            fade.Completed += (_, _) => mark.Remove();
            mark.BeginAnimation(OpacityProperty, fade);
            return mark;
        }

        public void Remove() => _layer.Remove(this);

        protected override void OnRender(DrawingContext dc)
        {
            var bounds = new Rect(AdornedElement.RenderSize);
            if (AdornedElement is SettingRowPanel)
            {
                bounds.Inflate(-6, -3); // 줄이 카드 폭을 다 쓴다. 바깥으로 넓히면 카드 밖으로 나간다
            }
            else
            {
                bounds.Inflate(8, 6);
            }

            dc.DrawRoundedRectangle((Brush)FindResource("Skin.AccentSoft"), new Pen((Brush)FindResource("Skin.Accent"), 1.5), bounds, 6, 6);
        }
    }
}
