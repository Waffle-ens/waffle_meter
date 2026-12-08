namespace WaffleMeter.App.Wpf;

/// <summary>The skill-cooldown overlay window: a draggable grid of the local player's skills with a pie that
/// wipes away as each cooldown runs out. A parallel overlay to the buff panel — same window shell, same
/// geometry rules (App owns the width cap + off-screen guard; see <c>App.ReflowOverlay</c>) — but a separate
/// window with its own toggle, because "what is on me" and "what can I press" are read at different moments
/// and users park them in different places.</summary>
public partial class CooldownOverlayPanel : OverlayPanelWindow
{
    // 파이 프레임 보간. 패널이 떠 있고 쿨이 도는 슬롯이 있을 때만 렌더 콜백을 구독한다(OverlayRingAnimator).
    private readonly OverlayRingAnimator _pies;

    public CooldownOverlayPanel(CooldownOverlayViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        _pies = new OverlayRingAnimator(() => viewModel.HasActiveTimers, viewModel.AnimateFrame);
        viewModel.ActiveTimersChanged += _pies.Sync;
        // 정적 렌더 이벤트가 닫힌 창을 붙잡지 않게: 닫히면 구독을 뗀다.
        Closed += (_, _) => _pies.SetVisible(false);
    }

    protected override void OnPresented() => _pies.SetVisible(true);

    protected override void OnParked() => _pies.SetVisible(false);
}
