using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Data;
using WaffleMeter.Services;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 창 동작 네 가지의 배선 — 전투 중에만 표시, 대기 중 자동 투명화와 헤더 버튼, 가장자리 붙이기, 트레이 메뉴의
/// 두 항목. 판단은 App.Core(<see cref="CombatVisibilityGate"/>·<see cref="MeterIdleLook"/>·
/// <see cref="WindowEdgeSnap"/>)가 한다.
/// </summary>
public partial class App
{
    private readonly CombatVisibilityGate _combatGate = new(NowMs());
    private readonly MeterIdleLook _idleLook = new(NowMs());
    private DispatcherTimer? _idleLookTimer; // 투명화나 버튼 숨김을 켠 동안만 돈다
    private long _lobbySeenAtMs;             // 캐릭터 선택 목록을 마지막으로 받은 시각
    private long _lastCombatHitMs;           // 라이브 전투의 마지막 타격. 지난 전투를 보는 중에도 갱신된다

    private void WireWindowBehavior(
        OverlayController controller, OverlayViewModel viewModel, MeterSettings settings, DataManager data)
    {
        void NoteCharacter()
        {
            User? self = data.User(data.ExecutorId());
            _combatGate.OnCharacter(self?.Nickname, self?.Server ?? 0, data.ExecutorIdentityAtMs, _lobbySeenAtMs, NowMs());
        }

        controller.MeterGate = () =>
        {
            NoteCharacter();
            return _combatGate.ShouldShow(
                settings.CombatOnly, settings.CombatOnlyDelaySec, settings.CombatOnly && KeepMeterUp(), NowMs());
        };
        controller.ShownByUser += () => _combatGate.OnShownByUser(NowMs());

        // 100ms: 커서를 올렸을 때 헤더 버튼이 바로 나오는 것으로 느껴지는 간격. 클릭 통과 중인 창에는 WPF 의
        // 마우스 이벤트가 오지 않아서 커서 좌표를 직접 본다.
        _idleLookTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _idleLookTimer.Tick += (_, _) => RefreshIdleLook(viewModel, settings);
        void Sync()
        {
            RefreshIdleLook(viewModel, settings);
            _idleLookTimer.IsEnabled = settings.IdleDim || !settings.HeaderButtonsAlways;
        }

        settings.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(MeterSettings.IdleDim)
                    or nameof(MeterSettings.IdleDimDelaySec) or nameof(MeterSettings.IdleDimOpacity)
                    or nameof(MeterSettings.HeaderButtonsAlways))
            {
                Dispatcher.BeginInvoke(Sync);
            }
        };
        Sync();
    }

    /// <summary>라이브 리포트마다. 기록 재생으로 빠지기 <b>전에</b> 부른다 — 지난 전투를 보는 중에도 새 전투는
    /// 시작된다.</summary>
    private void NoteLiveCombat(DpsReport report)
    {
        if (report.Information.Count == 0)
        {
            return;
        }

        _lastCombatHitMs = report.BattleEnd;
        _combatGate.OnCombatActivity(report.BattleEnd);
        if (InCombatNow())
        {
            _controller?.WakeIfGated(); // 폴(300ms)을 기다리지 않고 바로 띄운다
        }
    }

    private bool InCombatNow() => NowMs() - _lastCombatHitMs < CombatVisibilityGate.ActivityMs;

    /// <summary>전투가 끝났어도 미터를 숨기면 안 되는 동안 — 사용자가 미터에서 연 창을 쓰는 중이거나 미터를
    /// 들여다보는 중이다.</summary>
    private bool KeepMeterUp() =>
        _settingsWindow is not null || _viewingHistory || _historyPanelVisible || _detailWindow is not null || _webBattles is not null
        || CursorOverMeter();

    private void RefreshIdleLook(OverlayViewModel viewModel, MeterSettings settings)
    {
        bool hovered = CursorOverMeter();
        bool dim = _idleLook.IsDimmed(
            settings.IdleDim, settings.IdleDimDelaySec, hovered || _viewingHistory || InCombatNow(), NowMs());
        viewModel.SetIdleLook(
            dim ? settings.IdleDimOpacity / 100.0 : 1.0,
            MeterIdleLook.ShowButtons(settings.HeaderButtonsAlways, hovered, _overlayWindow?.ClickThrough ?? false));
    }

    /// <summary>커서가 지금 보이는 미터 창(분리모드면 두 창 중 하나) 위에 있는가.</summary>
    private bool CursorOverMeter()
    {
        if (!GetCursorPos(out BehaviorPoint p))
        {
            return false;
        }

        return (_overlayWindow is { DiagParked: false } main && Contains(main, p))
               || (_splitBoss is { DiagParked: false } boss && Contains(boss, p))
               || (_splitRows is { DiagParked: false } rows && Contains(rows, p));

        static bool Contains(Window w, BehaviorPoint p) =>
            GetWindowRect(new WindowInteropHelper(w).Handle, out BehaviorRect r)
            && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    /// <summary>트레이 「환경설정 열기」. 헤더의 톱니바퀴는 토글이지만, 여기서는 이미 열려 있으면 앞으로 가져온다.</summary>
    private void OpenSettingsFromTray(OverlayWindow window)
    {
        if (_settingsWindow is not { } open)
        {
            window.RequestSettings();
            return;
        }

        if (open.WindowState == WindowState.Minimized)
        {
            open.WindowState = WindowState.Normal;
        }

        open.Activate();
    }

    /// <summary>트레이 「미터 위치 초기화」. 화면 밖으로 나갔거나 숨겨진 미터를 되찾는 길이라, 자리만 옮기지 않고
    /// 띄우기까지 한다.</summary>
    private void RecoverMeterPosition(MeterServices services, OverlayWindow window)
    {
        ResetPanelPosition("meter", services, window);
        _controller?.ShowFromTray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BehaviorPoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BehaviorRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out BehaviorPoint point);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out BehaviorRect rect);
}
