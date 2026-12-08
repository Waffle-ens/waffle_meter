using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 설정 › 업데이트의 '업데이트 내역'. 동봉된 RELEASE_NOTES.md 의 모든 버전을 최신순으로 한 줄씩 늘어놓고, 줄을 누르면
/// 그 버전에서 달라진 점이 그 자리에서 펼쳐진다. 지금 실행 중인 버전은 처음부터 펼쳐 둔다.
///
/// <para>글은 업데이트 직후 한 번 뜨는 팝업(<see cref="PatchNotesWindow"/>)과 같은 원본·같은 렌더러
/// (<see cref="PatchNotesRenderer"/>)를 쓴다 — 같은 버전이 두 곳에서 다르게 읽히면 안 된다. 오프라인에서도 열린다
/// (노트는 빌드에 임베드돼 있다).</para>
///
/// <para>본문은 <b>처음 펼칠 때</b> 만든다. 버전이 수십 개라 전부 미리 그리면 창을 여는 데 눈에 띄게 걸리고, 대부분은
/// 한 번도 펼쳐지지 않는다.</para>
/// </summary>
public partial class PatchHistoryWindow : Window
{
    private readonly bool _isLight;

    /// <param name="sections">최신순(<see cref="PatchNotesProvider.Sections"/>).</param>
    /// <param name="currentVersion">실행 중인 버전(접미사 포함 가능). 목록에서 '현재 버전'으로 표시하고 펼쳐 둔다.</param>
    public PatchHistoryWindow(IReadOnlyList<PatchNotesSection> sections, string? currentVersion, bool isLight = false)
    {
        InitializeComponent();
        _isLight = isLight;

        string current = PatchNotesProvider.BaseVersion(currentVersion);
        if (sections.Count == 0)
        {
            SubtitleText.Text = "표시할 업데이트 내역이 없습니다.";
            return;
        }

        SubtitleText.Text = "버전을 누르면 그 버전에서 달라진 점을 볼 수 있습니다.";

        // 실행 중인 버전이 목록에 없으면(노트 없는 핫픽스·개발 빌드) 가장 최근 버전을 펼친다.
        int open = 0;
        for (int i = 0; i < sections.Count; i++)
        {
            if (sections[i].Version == current)
            {
                open = i;
                break;
            }
        }

        for (int i = 0; i < sections.Count; i++)
        {
            VersionsPanel.Children.Add(BuildItem(sections[i], isCurrent: sections[i].Version == current, expanded: i == open));
        }
    }

    private UIElement BuildItem(PatchNotesSection section, bool isCurrent, bool expanded)
    {
        var body = new StackPanel { Margin = new Thickness(14, 2, 14, 12), Visibility = Visibility.Collapsed };
        bool rendered = false;

        var header = new ToggleButton
        {
            Style = (Style)Resources["VersionHeader"],
            Content = BuildHeaderContent(section, isCurrent),
        };

        void Apply()
        {
            bool show = header.IsChecked == true;
            if (show && !rendered)
            {
                rendered = true;
                new PatchNotesRenderer(body, _isLight).Render(section.Body);
            }

            body.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        header.Checked += (_, _) => Apply();
        header.Unchecked += (_, _) => Apply();
        header.IsChecked = expanded;

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(body);

        var item = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 6),
            Child = stack,
        };
        item.SetResourceReference(Border.BackgroundProperty, "Skin.StatBg");
        item.SetResourceReference(Border.BorderBrushProperty, isCurrent ? "Skin.Accent" : "Skin.SoftBorder");
        return item;
    }

    /// <summary>"v3.5.0  [현재 버전]            2026-12-08" — 버전은 왼쪽, 날짜는 오른쪽 끝.</summary>
    private static UIElement BuildHeaderContent(PatchNotesSection section, bool isCurrent)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var version = new TextBlock
        {
            Text = "v" + section.Version,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        version.SetResourceReference(TextBlock.ForegroundProperty, "Skin.Fg");
        grid.Children.Add(version);

        if (isCurrent)
        {
            var chipText = new TextBlock { Text = "현재 버전", FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            chipText.SetResourceReference(TextBlock.ForegroundProperty, "Skin.Accent");
            var chip = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = chipText,
            };
            chip.SetResourceReference(Border.BackgroundProperty, "Skin.AccentSoft");
            Grid.SetColumn(chip, 1);
            grid.Children.Add(chip);
        }

        if (section.Date is { } dateText)
        {
            var date = new TextBlock
            {
                Text = dateText,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            date.SetResourceReference(TextBlock.ForegroundProperty, "Skin.MutedFg");
            Grid.SetColumn(date, 2);
            grid.Children.Add(date);
        }

        return grid;
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
