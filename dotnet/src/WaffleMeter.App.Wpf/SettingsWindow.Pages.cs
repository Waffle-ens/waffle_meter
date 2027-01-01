using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>쪽 머리의 구역 바로 가기 하나.</summary>
public sealed class SettingsJumpItem(TextBlock heading, string title) : INotifyPropertyChanged
{
    private bool _isCurrent;

    public TextBlock Heading { get; } = heading;

    public string Title { get; } = title;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent != value)
            {
                _isCurrent = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

// 왼쪽 탐색, 쪽 머리, 창 폭에 따른 모양.
public partial class SettingsWindow
{
    /// <summary>창이 좁아 탐색이 아이콘만 남은 상태.</summary>
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(SettingsWindow), new PropertyMetadata(false, (d, _) => ((SettingsWindow)d).ApplyNarrow()));

    private IReadOnlyList<SettingsJumpItem> _jumps = [];

    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    private void InitPages()
    {
        var items = new ListCollectionView(SettingsPages.All
            .Select(p => new SettingsNavItem(p, (Geometry)FindResource("Icon." + p.Key))).ToArray());
        items.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SettingsNavItem.Group)));
        NavRail.ItemsSource = items;
        SizeChanged += (_, e) => IsNarrow = e.NewSize.Width < SettingsWindowSize.NarrowBelow;
    }

    private FrameworkElement PanelOf(string page) => Pages.Children.OfType<FrameworkElement>().First(p => PageKeyOf(p) == page);

    // 패널은 자기 키를 Visibility 바인딩의 ConverterParameter 로 말한다. 따로 적은 이름표가 없으므로 어긋날 수 없다.
    private static string PageKeyOf(FrameworkElement panel) =>
        BindingOperations.GetBinding(panel, VisibilityProperty)?.ConverterParameter as string ?? "<none>";

    /// <summary>쪽 목록과 내용 패널이 어긋나면 오른쪽이 빈 채로 열리는데 오류는 어디에도 안 난다. 개발 중에 바로 걸리게 한다.</summary>
    [Conditional("DEBUG")]
    private void VerifyNavContract()
    {
        string[] panels = Pages.Children.OfType<FrameworkElement>().Select(PageKeyOf).ToArray();
        Debug.Assert(panels.SequenceEqual(SettingsViewModel.NavKeys, StringComparer.Ordinal),
            $"설정창 패널이 SettingsPages 와 어긋납니다.\n  panels: {string.Join(", ", panels)}\n  pages : {string.Join(", ", SettingsViewModel.NavKeys)}");
    }

    private void ShowPageHead(string page)
    {
        FrameworkElement panel = PanelOf(page);
        PageHead.DataContext = SettingsPages.Find(page);
        SettingsJumpItem[] sections = SettingTitles.In(panel).Where(t => SettingTitles.IsSection(t) && CardOf(t) is { Visibility: Visibility.Visible })
            .Select(t => new SettingsJumpItem(t, t.Text)).ToArray();
        _jumps = sections.Length > 2 ? sections : [];
        JumpBar.ItemsSource = _jumps;
        JumpBar.Visibility = _jumps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshPageReset();
    }

    private static FrameworkElement CardOf(FrameworkElement heading)
    {
        FrameworkElement at = heading;
        while (at is not Border && at.Parent is FrameworkElement parent)
        {
            at = parent;
        }

        return at;
    }

    private void RefreshPageReset()
    {
        int count = _shownNav is null ? 0 : _viewModel.ModifiedKeys(SettingRowMarks.KeysIn(PanelOf(_shownNav))).Count;
        PageReset.IsEnabled = count > 0;
        PageResetCount.Text = count > 0 ? count.ToString() : string.Empty;
        PageResetCount.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnResetPage(object sender, RoutedEventArgs e)
    {
        string page = _viewModel.SelectedNav;
        IReadOnlyList<string> keys = SettingRowMarks.KeysIn(PanelOf(page));
        IReadOnlyList<string> labels = _viewModel.ModifiedLabels(keys);
        if (labels.Count > 0 && new ResetDisplayDialog(labels, SettingsPages.Find(page).Title) { Owner = this }.ShowDialog() == true)
        {
            _viewModel.ResetKeys(keys);
        }
    }

    private void OnGoAbout(object sender, RoutedEventArgs e) => _viewModel.SelectedNav = "about";

    private void OnJump(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SettingsJumpItem target)
        {
            return;
        }

        ContentScroll.ScrollToVerticalOffset(Math.Max(0, TopOf(target) - 12));
        ContentScroll.UpdateLayout();
        // 아래쪽 구역은 맨 위까지 못 올라온다. 그래도 방금 고른 것이 켜져 있어야 한다.
        MarkCurrent(target);
    }

    private double TopOf(SettingsJumpItem item) => CardOf(item.Heading).TranslatePoint(default, PageHost).Y;

    private void OnContentScrolled(object sender, ScrollChangedEventArgs e)
    {
        MoreBelow.Visibility = ContentScroll.ScrollableHeight - ContentScroll.VerticalOffset > 1 ? Visibility.Visible : Visibility.Collapsed;
        MarkCurrentSection();
    }

    private void OnNavScrolled(object sender, ScrollChangedEventArgs e) =>
        NavMore.Visibility = e.ExtentHeight - e.ViewportHeight - e.VerticalOffset > 1 ? Visibility.Visible : Visibility.Collapsed;

    private void MarkCurrentSection()
    {
        if (_jumps.Count == 0)
        {
            return;
        }

        bool atEnd = ContentScroll.ScrollableHeight > 0 && ContentScroll.VerticalOffset >= ContentScroll.ScrollableHeight - 1;
        MarkCurrent(atEnd ? _jumps[^1] : _jumps.LastOrDefault(j => TopOf(j) <= ContentScroll.VerticalOffset + 40) ?? _jumps[0]);
    }

    private void MarkCurrent(SettingsJumpItem current)
    {
        foreach (SettingsJumpItem item in _jumps)
        {
            item.IsCurrent = ReferenceEquals(item, current);
        }
    }

    private void ApplyNarrow()
    {
        bool narrow = IsNarrow;
        NavColumn.Width = new GridLength(narrow ? 48 : 240);
        NavLinks.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        NavBottom.Padding = narrow ? new Thickness(9, 8, 9, 8) : new Thickness(10, 7, 10, 9);
        PageHost.Margin = new Thickness(narrow ? 14 : 24, 0, narrow ? 14 : 24, 0);
        PageHead.Margin = narrow ? new Thickness(0, 12, 0, 10) : new Thickness(0, 20, 0, 12);
        PageTitle.FontSize = narrow ? 17 : 20;
        FooterBar.Margin = new Thickness(narrow ? 14 : 24, 0, 16, 0);
        if (narrow)
        {
            Resources["Settings.ComboWidth"] = 148d;
            Resources["Settings.SliderWidth"] = 92d;
        }
        else
        {
            Resources.Remove("Settings.ComboWidth");
            Resources.Remove("Settings.SliderWidth");
        }

        ApplySearchWidth();
    }
}
