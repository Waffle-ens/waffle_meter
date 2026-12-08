using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WaffleMeter.App.Wpf.Controls;

/// <summary>
/// 미터 행 목록. 본체 창과 분리모드의 행 창이 **같은 인스턴스 타입**을 쓰고, DataContext 로는 둘 다
/// 같은 <see cref="OverlayViewModel"/> 을 받는다(두 번째 VM 을 만들면 <c>NameFxSheen.SetDemand</c> 가
/// 대입이라 서로의 수요를 지워 한쪽 창 연출이 간헐 정지한다).
/// </summary>
public partial class MeterRowsView : UserControl
{
    public MeterRowsView() => InitializeComponent();

    /// <summary>
    /// 이 창의 대기 카드(본인 캐릭터 카드)가 <b>다른 창에</b> 있는가. UI 분리모드의 행 창만 true 다.
    ///
    /// <para>본체에서는 바로 위 보스칸이 대기 카드를 그리므로 빈 상태 안내를 접는다 — 같은 말이 두 번
    /// 나오기 때문이다. 분리모드에서는 그 카드가 보스칸 <b>창</b>에 있어서, 같은 규칙을 그대로 쓰면 행 창이
    /// 아무 설명 없는 빈 띠 하나로 남는다. 뷰는 자기가 어느 창에 얹혔는지 알 방법이 없으므로 창이 알린다.</para>
    /// </summary>
    public static readonly DependencyProperty IdleCardElsewhereProperty =
        DependencyProperty.Register(
            nameof(IdleCardElsewhere), typeof(bool), typeof(MeterRowsView), new PropertyMetadata(false));

    public bool IdleCardElsewhere
    {
        get => (bool)GetValue(IdleCardElsewhereProperty);
        set => SetValue(IdleCardElsewhereProperty, value);
    }

    /// <summary>
    /// 행 클릭 → 전투 상세 선택 토글. 컴파일은 통과하면서 조용히 죽기 쉬운 경로라(행 Border 의
    /// Background 가 <c>{x:Null}</c> 이면 히트테스트 자체가 안 된다) 레이아웃을 바꿀 때마다 먼저 확인한다.
    /// </summary>
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.FrameworkElement { DataContext: RowViewModel row }
            && DataContext is OverlayViewModel vm)
        {
            vm.ToggleSelection(row.Id);
        }
    }

    // 지금 열린 요약 카드가 가리키는 uid(0 = 없음). 같은 행 안에서 마우스가 움직일 때 다시 계산하지 않기 위해 둔다.
    private int _hoverUid;

    /// <summary>
    /// 행 목록의 요약 카드가 열리려는 순간: 마우스 아래 행을 골라 그때 <b>한 번</b> 계산한다. 행이 아니거나(행 사이
    /// 여백·빈 상태) 공급자가 null(설정 꺼짐·데이터 없음)이면 열기를 취소한다.
    /// </summary>
    private void OnRowsToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (!TryFillCard(RowUnderMouse()))
        {
            e.Handled = true;
        }
    }

    /// <summary>카드가 열린 채 다른 행으로 옮겨 가면 그 행으로 바꿔 단다. 같은 행 안의 움직임·행 사이 여백은 무시한다
    /// — 매 마우스 이동마다 집계를 돌리지 않는다.</summary>
    private void OnRowsMouseMove(object sender, MouseEventArgs e)
    {
        if (RowsList.ToolTip is not ToolTip { IsOpen: true } tip)
        {
            return;
        }

        (RowViewModel Row, FrameworkElement Container)? hit = RowUnderMouse();
        if (hit is not { } h || h.Row.Id == _hoverUid)
        {
            return;
        }

        if (!TryFillCard(hit))
        {
            tip.IsOpen = false;
        }
    }

    private bool TryFillCard((RowViewModel Row, FrameworkElement Container)? hit)
    {
        if (hit is not { } h
            || DataContext is not OverlayViewModel vm
            || RowsList.ToolTip is not ToolTip tip
            || vm.HoverCardResolver?.Invoke(h.Row) is not { } card)
        {
            _hoverUid = 0;
            return false;
        }

        tip.Content = card;
        tip.PlacementTarget = RowsList;
        // 행 목록 오른쪽, 그 행의 윗변에 맞춘다. 화면 오른쪽 끝이면 WPF 가 왼쪽으로 뒤집는다.
        tip.VerticalOffset = h.Container.TranslatePoint(new Point(0, 0), RowsList).Y;
        _hoverUid = h.Row.Id;
        return true;
    }

    /// <summary>마우스 아래 행의 아이템 컨테이너. 행 비주얼은 틱마다 새로 만들어지므로 저장해 두지 않고 매번 찾는다.</summary>
    private (RowViewModel Row, FrameworkElement Container)? RowUnderMouse()
    {
        DependencyObject? d = RowsList.InputHitTest(Mouse.GetPosition(RowsList)) as DependencyObject;
        while (d != null && !ReferenceEquals(d, RowsList))
        {
            if (d is ContentPresenter { Content: RowViewModel row } cp)
            {
                return (row, cp);
            }

            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }

        return null;
    }
}
