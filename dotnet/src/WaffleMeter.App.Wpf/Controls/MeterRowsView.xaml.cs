using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace WaffleMeter.App.Wpf.Controls;

/// <summary>
/// 미터 행 목록. 본체 창과 분리모드의 행 창이 **같은 인스턴스 타입**을 쓰고, DataContext 로는 둘 다
/// 같은 <see cref="OverlayViewModel"/> 을 받는다(두 번째 VM 을 만들면 <c>NameFxSheen.SetDemand</c> 가
/// 대입이라 서로의 수요를 지워 한쪽 창 연출이 간헐 정지한다).
/// </summary>
public partial class MeterRowsView : UserControl
{
    public MeterRowsView()
    {
        InitializeComponent();
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = HoverDelay };
        _hoverTimer.Tick += OnHoverTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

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

    // ---- 행 요약 카드 ----
    //
    // 🔑 ToolTipService 에 맡기지 않고 직접 열고 닫는다. 행 비주얼은 틱마다 새로 만들어지므로 툴팁 주인은 행이 아니라
    //    목록(RowsList) 하나여야 하는데, 서비스는 "주인 위에서 마우스를 누르면 닫고, 주인을 나갔다 들어올 때까지
    //    다시 열지 않는다". 주인이 목록 전체라 행을 한 번 클릭하면 — 다른 행으로 옮겨 가도 — 목록 밖으로 나갔다
    //    오기 전까지 카드가 다시 안 떴다(3.5.0). 그래서 지연 타이머·닫기를 여기서 직접 다룬다:
    //      · 행에 들어온 뒤 HoverDelay 가 지나면 연다. 열린 채 다른 행으로 가면 바로 그 행으로 바꿔 단다.
    //      · 누르면 닫고, 누른 그 행에서는 다른 행에 다녀오거나 목록을 나갔다 올 때까지 다시 열지 않는다
    //        (클릭은 상세를 여는 동작이라 같은 자리에 카드가 다시 뜨면 방해다).
    //      · 목록을 나가면 닫는다. 창이 숨으면(Fade/Park = Opacity 0) 닫는다 — 숨는 창은 클릭 통과가 되어
    //        마우스가 가만히 있으면 MouseLeave 가 오지 않으므로, 그대로 두면 카드만 화면에 남는다.

    /// <summary>행에 들어온 뒤 카드가 뜨기까지. 종전 ToolTipService.InitialShowDelay 와 같은 값.</summary>
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(450);

    private readonly DispatcherTimer _hoverTimer;
    private Window? _hostWindow;

    // 지금 열린 요약 카드가 가리키는 uid(0 = 없음). 같은 행 안에서 마우스가 움직일 때 다시 계산하지 않기 위해 둔다.
    private int _hoverUid;

    // 지연 타이머가 기다리는 행(0 = 없음).
    private int _pendingUid;

    // 방금 누른 행(0 = 없음) — 다른 행에 다녀오거나 목록을 나갔다 올 때까지 카드를 띄우지 않는다.
    private int _mutedUid;

    private ToolTip? HoverTip => RowsList.ToolTip as ToolTip;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Window? host = Window.GetWindow(this);
        if (ReferenceEquals(host, _hostWindow))
        {
            return;
        }

        UnhookHost();
        _hostWindow = host;
        if (host is not null)
        {
            DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Window))
                .AddValueChanged(host, OnHostOpacityChanged);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        CloseCard();
        UnhookHost();
    }

    private void UnhookHost()
    {
        if (_hostWindow is { } host)
        {
            DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Window))
                .RemoveValueChanged(host, OnHostOpacityChanged);
            _hostWindow = null;
        }
    }

    private void OnHostOpacityChanged(object? sender, EventArgs e)
    {
        if (_hostWindow is { Opacity: <= 0.0 })
        {
            CloseCard();
        }
    }

    /// <summary>카드를 닫고 대기도 푼다. 방금 누른 행 기억(<see cref="_mutedUid"/>)은 건드리지 않는다.</summary>
    private void CloseCard()
    {
        _hoverTimer.Stop();
        _pendingUid = 0;
        _hoverUid = 0;
        if (HoverTip is { IsOpen: true } tip)
        {
            tip.IsOpen = false;
        }
    }

    /// <summary>열린 카드는 다른 행으로 옮겨 가면 그 행으로 바꿔 달고, 닫혀 있으면 새로 들어온 행에 대해 지연을 건다.
    /// 같은 행 안의 움직임·행 사이 여백은 무시한다 — 매 마우스 이동마다 집계를 돌리지 않는다.</summary>
    private void OnRowsMouseMove(object sender, MouseEventArgs e)
    {
        (RowViewModel Row, FrameworkElement Container)? hit = RowUnderMouse();
        int uid = hit?.Row.Id ?? 0;
        if (uid == 0)
        {
            return;
        }

        if (uid != _mutedUid)
        {
            _mutedUid = 0; // 다른 행에 왔다 — 누른 행 기억은 여기까지
        }

        if (HoverTip is { IsOpen: true })
        {
            if (uid != _hoverUid && !TryFillCard(hit))
            {
                CloseCard();
            }

            return;
        }

        if (uid == _mutedUid || uid == _pendingUid)
        {
            return;
        }

        _pendingUid = uid;
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void OnHoverTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        int waited = _pendingUid;
        _pendingUid = 0;

        if (HoverTip is not { } tip
            || _hostWindow is { Opacity: <= 0.0 }
            || Mouse.LeftButton == MouseButtonState.Pressed)
        {
            return;
        }

        // 기다리는 사이 마우스가 다른 행으로 갔으면 MouseMove 가 이미 새 지연을 걸었다(여기 오지 않는다). 행이
        // 마우스 아래에서 사라졌으면(정렬·전투 종료) 열지 않는다.
        (RowViewModel Row, FrameworkElement Container)? hit = RowUnderMouse();
        if (hit is not { } h || h.Row.Id != waited || h.Row.Id == _mutedUid)
        {
            return;
        }

        if (TryFillCard(hit))
        {
            tip.IsOpen = true;
        }
    }

    private void OnRowsMouseLeave(object sender, MouseEventArgs e)
    {
        CloseCard();
        _mutedUid = 0;
    }

    private void OnRowsPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        CloseCard();
        _mutedUid = RowUnderMouse()?.Row.Id ?? 0;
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
        // 화면 끝에서 WPF가 툴팁을 반대로 띄워도 HorizontalOffset의 부호는 그대로라 행을 덮는다.
        // 창 양옆의 간격을 배치 사각형에 담는다. 목록 좌표로 변환하면 배율·스크롤·창 여백도 반영된다.
        FrameworkElement host = (FrameworkElement?)_hostWindow ?? RowsList;
        double x1 = host.TranslatePoint(new Point(-HoverCardGap, 0), RowsList).X;
        double x2 = host.TranslatePoint(new Point(host.ActualWidth + HoverCardGap, 0), RowsList).X;
        double y = h.Container.TranslatePoint(new Point(0, 0), RowsList).Y;
        tip.PlacementRectangle = new Rect(x1, y, x2 - x1, h.Container.ActualHeight);
        tip.HorizontalOffset = 0;
        // 상세창이 오른쪽에 열려 있으면 왼쪽을 우선한다.
        bool left = vm.HoverCardOnLeft?.Invoke() == true;
        tip.Placement = left ? PlacementMode.Left : PlacementMode.Right;
        _hoverUid = h.Row.Id;
        return true;
    }

    /// <summary>카드와 미터 창 사이의 간격(DIP).</summary>
    private const double HoverCardGap = 8;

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
