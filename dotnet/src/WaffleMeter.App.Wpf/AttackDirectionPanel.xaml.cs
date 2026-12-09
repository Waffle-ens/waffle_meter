namespace WaffleMeter.App.Wpf;

/// <summary>공격 방향 오버레이 창. 본인 직격이 현재 보스에 노리지 않은 방향으로 들어가면 잠깐 뜨는 작은 다이얼.
/// 판정과 시간 규칙은 <see cref="WaffleMeter.App.Core.AttackDirectionPolicy"/>·
/// <see cref="WaffleMeter.App.Core.AttackDirectionAlertState"/> 가 정하고, 이 창은 그 값을 그리기만 한다.</summary>
public partial class AttackDirectionPanel : OverlayPanelWindow
{
    public AttackDirectionPanel(AttackDirectionViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
