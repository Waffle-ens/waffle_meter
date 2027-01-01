using System.Windows;
using System.Windows.Controls;

namespace WaffleMeter.App.Wpf;

/// <summary>전투 기록 패널의 「웹 기록」 탭 내용. 줄을 누르면 웹 상세가 브라우저로 열린다.</summary>
public partial class WebBattlesView : UserControl
{
    public WebBattlesView() => InitializeComponent();

    private WebBattlesViewModel? Vm => DataContext as WebBattlesViewModel;

    private void OnRefresh(object sender, RoutedEventArgs e) => _ = Vm?.Refresh();

    private void OnMore(object sender, RoutedEventArgs e) => _ = Vm?.More();

    private void OnClearFilter(object sender, RoutedEventArgs e) => Vm?.ClearFilter();

    private void OnRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WebBattlesRow row })
        {
            Vm?.OpenDetail(row);
        }
    }
}
