namespace WaffleMeter.App.Wpf;

/// <summary>The combat-assist overlay window: a small draggable strip of the local player's active buff
/// slots. A parallel overlay (like the join/history panels); its content comes from
/// <see cref="BuffOverlayViewModel"/>, refreshed by App on a timer. Unlike the other panels this one is
/// <c>SizeToContent</c>, so its width grows with slot count × icon scale — App owns the resulting geometry
/// (width cap + off-screen guard); see <c>App.ReflowBuffOverlay</c>.</summary>
public partial class BuffOverlayPanel : OverlayPanelWindow
{
    // 링 프레임 보간. 패널이 떠 있고 흘러가는 버프가 있을 때만 렌더 콜백을 구독한다(OverlayRingAnimator).
    private readonly OverlayRingAnimator _rings;

    public BuffOverlayPanel(BuffOverlayViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        _rings = new OverlayRingAnimator(() => viewModel.HasActiveTimers, viewModel.AnimateFrame);
        viewModel.ActiveTimersChanged += _rings.Sync;
        // 정적 렌더 이벤트가 닫힌 창을 붙잡지 않게: 닫히면 구독을 뗀다.
        Closed += (_, _) => _rings.SetVisible(false);
    }

    protected override void OnPresented() => _rings.SetVisible(true);

    protected override void OnParked() => _rings.SetVisible(false);
}
