using System.Windows;
using System.Windows.Input;
using WaffleMeter.App.Core;
using WaffleMeter.Stats;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 통계 웹에 있는 내 대표 전투를 찾아보는 창. 줄을 누르면 웹 상세가 브라우저로 열린다.
/// <para>검색칸에 글자를 넣어야 하므로 오버레이 패널이 아니라 설정창처럼 활성화되는 창이다.</para>
/// </summary>
public partial class WebBattlesWindow : Window
{
    private readonly WebBattlesViewModel _vm;

    public WebBattlesWindow(WebBattlesViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        vm.PeriodsReset += () => PeriodPills.Items.Refresh();
        Closed += (_, _) => vm.Stop();
    }

    /// <summary>줄을 눌렀다(App 이 웹 상세를 연다).</summary>
    public event Action<MyBattle>? OpenRequested;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled)
        {
            e.Handled = true;
            if (_vm.Search.Length > 0)
            {
                SearchBox.Clear();
            }
            else
            {
                Close();
            }
        }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnPeriod(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as WebBattlesPeriod)?.Pick();

    private void OnRefresh(object sender, RoutedEventArgs e) => _ = _vm.Refresh();

    private void OnMore(object sender, RoutedEventArgs e) => _ = _vm.More();

    private void OnClearFilter(object sender, RoutedEventArgs e) => _vm.ClearFilter();

    private void OnRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WebBattlesRow row })
        {
            OpenRequested?.Invoke(row.Text.Battle);
        }
    }
}
