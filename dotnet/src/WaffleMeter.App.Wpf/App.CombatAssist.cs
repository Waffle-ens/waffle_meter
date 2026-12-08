using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Data;
using WaffleMeter.Services;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 전투 보조 두 가지 — 무적 화면 효과와 공격 방향 오버레이 — 의 배선. 둘 다 기본 꺼짐이고, 판단은 App.Core
/// (<see cref="InvulnerabilityEdgeFader"/>·<see cref="AttackDirectionPolicy"/>·<see cref="AttackDirectionAlertState"/>)
/// 가 하고 여기는 창을 띄우고 내리기만 한다.
///
/// <para><b>유휴 비용 0 이 설계 목표다.</b> 둘 다 평소에는 아무 타이머도 돌지 않는다. 무적 효과는 보호 효과 변화
/// 이벤트로 깨어나 효과가 살아 있는 동안만 100ms 확인 타이머를, 밝기 전이 동안만 30ms 타이머를 돌린다. 방향 신호는
/// 소비자 스레드에서 판정해 <b>신호 종류가 바뀔 때만</b> UI 로 넘기고, 신호가 보이는 동안만 50ms 타이머가 흐려짐을
/// 그린다.</para>
/// <para>보이는 조건은 쿨타임 오버레이와 같다(<see cref="OverlayController.CompanionBaseShown"/> — 게임 포그라운드 +
/// 미터 표시 또는 '미터를 숨겨도 오버레이 유지'). 설정창의 미리보기만 그 조건을 건너뛴다(설정창이 포그라운드다).</para>
/// </summary>
public partial class App
{
    // ---- 무적 화면 효과 ----
    private InvulnerabilityEdgeWindow? _edgeLeft;
    private InvulnerabilityEdgeWindow? _edgeRight;
    private readonly InvulnerabilityEdgeFader _edgeFader = new();
    private DispatcherTimer? _edgeFadeTimer;   // 밝기 전이 동안만
    private DispatcherTimer? _edgeWatchTimer;  // 효과가 켜져 있는 동안만 — 만료·포그라운드 변화를 따라간다
    private long _edgePreviewUntil;

    /// <summary>미리보기로 빛을 켜 두는 시간. 실제 근성·구원(수 초)과 비슷한 길이라 감이 온다.</summary>
    private const long EdgePreviewMs = 1500;

    // ---- 공격 방향 ----
    private AttackDirectionPanel? _directionPanel;
    private AttackDirectionViewModel? _directionVm;
    private readonly AttackDirectionAlertState _directionState = new();
    private volatile int _directionPreferred; // PreferredAttackDirection — 소비자 스레드가 읽는다
    private DispatcherTimer? _directionTimer; // 신호가 보이는 동안만
    private long _directionPreviewUntil;
    private bool _directionPositioned;
    private bool _directionShown;

    /// <summary>위치 옮기기 미리보기 시간. 끌어다 놓기에 충분하고, 잊고 닫아도 저절로 사라진다.</summary>
    private const long DirectionPreviewMs = 8000;

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private void WireCombatAssist(MeterServices services, OverlayWindow overlay)
    {
        MeterSettings settings = _settings!;

        // 창은 지금 만들어 둔다(Show → Park/Fade). HWND 와 NOACTIVATE 를 미리 세워 둬야 첫 표시에서 포커스를 한 번도
        // 훔치지 않는다 — UI 분리모드 창들과 같은 이유.
        _edgeLeft = new InvulnerabilityEdgeWindow(leftEdge: true);
        _edgeRight = new InvulnerabilityEdgeWindow(leftEdge: false);
        foreach (InvulnerabilityEdgeWindow edge in new[] { _edgeLeft, _edgeRight })
        {
            edge.Show();
            edge.SetClickThrough(true);
            edge.Park();
            _controller?.RegisterOverlay(edge);
        }

        _edgeFadeTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        _edgeFadeTimer.Tick += (_, _) => StepInvulnEdge();
        _edgeWatchTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _edgeWatchTimer.Tick += (_, _) => RefreshInvulnEdge(services);

        services.Data.OwnerProtectionChanged += () => Dispatcher.BeginInvoke(() => RefreshInvulnEdge(services));

        // 공격 방향 창.
        _directionVm = new AttackDirectionViewModel();
        _directionPanel = new AttackDirectionPanel(_directionVm);
        if (LoadPanelPosition(services.Props, _directionPanel, "directionPanelX", "directionPanelY"))
        {
            _directionPositioned = true;
        }

        _directionPanel.Show();
        _directionPanel.Park();
        _controller?.RegisterOverlay(_directionPanel);
        AttachScreenClamp(_directionPanel);
        ClampWhenLoaded(_directionPanel);
        _directionPanel.PositionChanged += (left, top) =>
        {
            _directionPositioned = true;
            services.Props.SetProperty("directionPanelX", left.ToString("0", CultureInfo.InvariantCulture));
            services.Props.SetProperty("directionPanelY", top.ToString("0", CultureInfo.InvariantCulture));
        };

        _directionTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        _directionTimer.Tick += (_, _) => RefreshDirection(overlay);

        _directionPreferred = (int)AttackDirectionPolicy.Parse(settings.AttackDirection);
        services.Data.OwnHitObserved += hit => OnOwnHit(hit, overlay);

        settings.PropertyChanged += (_, e) =>
        {
            // ⚠️ 빈 이름도 받는다 — 설정 코드 가져오기(MeterSettings.Reload)는 그것만 발화한다.
            bool all = string.IsNullOrEmpty(e.PropertyName);
            if (all || e.PropertyName is nameof(MeterSettings.InvulnEdge)
                    or nameof(MeterSettings.InvulnEdgeSalvation)
                    or nameof(MeterSettings.InvulnEdgeBarrier)
                    or nameof(MeterSettings.InvulnEdgeTenacity))
            {
                Dispatcher.BeginInvoke(() => RefreshInvulnEdge(services));
            }

            if (all || e.PropertyName is nameof(MeterSettings.AttackDirection))
            {
                int next = (int)AttackDirectionPolicy.Parse(settings.AttackDirection);
                if (next != _directionPreferred)
                {
                    // 옛 방향 기준으로 쌓인 틀림을 새 방향 아래서 계속 보여 주면 거짓 신호다.
                    _directionPreferred = next;
                    _directionState.Reset();
                }

                Dispatcher.BeginInvoke(() => RefreshDirection(overlay));
            }
        };
    }

    /// <summary>설정창의 미리보기 버튼. "invuln" = 무적 화면 효과를 잠깐 켠다, "direction" = 방향 신호 견본을 띄워
    /// 끌어 옮길 수 있게 한다.</summary>
    private void PreviewCombatAssist(string which, MeterServices services, OverlayWindow overlay)
    {
        long now = NowMs();
        if (which == "invuln")
        {
            _edgePreviewUntil = now + EdgePreviewMs;
            RefreshInvulnEdge(services);
        }
        else if (which == "direction")
        {
            _directionPreviewUntil = now + DirectionPreviewMs;
            RefreshDirection(overlay);
        }
    }

    // ---------------------------------------------------------------- 무적 화면 효과

    private void RefreshInvulnEdge(MeterServices services)
    {
        if (_settings is not { } s || _edgeLeft is null || _edgeRight is null)
        {
            return;
        }

        long now = NowMs();
        bool preview = now < _edgePreviewUntil;
        long? end = s.InvulnEdge
            ? services.Data.OwnerProtectionEnd(now, s.InvulnEdgeSalvation, s.InvulnEdgeBarrier, s.InvulnEdgeTenacity)
            : null;
        bool live = InvulnerabilityEdgeFader.ShouldGlow(s.InvulnEdge, end, now);
        bool want = preview || (live && (_controller?.CompanionBaseShown ?? true));

        if (want && !_edgeFader.Target)
        {
            // 켜지는 순간에만 자리를 잡는다 — 게임이 지금 있는 모니터. 켜져 있는 동안 게임 창을 다른 모니터로 옮기는
            // 일은 없다고 봐도 되고, 매 틱 SetWindowPos 를 부르면 그게 곧 z-order 소음이다.
            System.Drawing.Rectangle monitor = GameMonitorBounds();
            _edgeLeft.PlaceOn(monitor);
            _edgeRight.PlaceOn(monitor);
            _edgeLeft.Present(true);
            _edgeRight.Present(true);
        }

        if (_edgeFader.SetTarget(want, now))
        {
            _edgeFadeTimer?.Start();
        }

        StepInvulnEdge();

        // 최상위 재선점 — 미터가 트레이로 숨은 동안은 컨트롤러 폴이 등록 창을 재선점하지 않는다(메모와 같은 이유).
        // 위에 아무것도 없으면 SetWindowPos 없는 no-op 이다.
        if (want)
        {
            _edgeLeft.ReassertTopmostIfBuried();
            _edgeRight.ReassertTopmostIfBuried();
        }

        // 보호 효과가 살아 있는 동안은 (잠깐 alt-tab 으로 가려졌더라도) 계속 지켜본다 — 돌아왔을 때 남은 무적 시간에
        // 다시 빛나야 하고, 만료는 이벤트가 아니라 시각이라 누가 깨워 주지 않는다. 효과가 끝나면 타이머도 멈춘다.
        if (live || preview)
        {
            _edgeWatchTimer?.Start();
        }
        else
        {
            _edgeWatchTimer?.Stop();
        }
    }

    private void StepInvulnEdge()
    {
        if (_edgeLeft is null || _edgeRight is null)
        {
            return;
        }

        long now = NowMs();
        double opacity = _edgeFader.Opacity(now);
        double scale = _edgeFader.Scale(now);
        _edgeLeft.SetLevel(opacity, scale);
        _edgeRight.SetLevel(opacity, scale);

        if (!_edgeFader.IsSettled(now))
        {
            return;
        }

        _edgeFadeTimer?.Stop();
        if (!_edgeFader.Target)
        {
            // 다 꺼졌으면 창을 내린다. Fade(불투명도 0 + 클릭 통과)지 Park 가 아니다 — 최상위 밴드를 흔들지 않는다.
            _edgeLeft.Fade();
            _edgeRight.Fade();
        }
    }

    /// <summary>게임이 떠 있는 모니터(물리 픽셀). 포그라운드 창의 모니터를 쓴다 — 보이는 조건이 "게임이 포그라운드"
    /// 이므로 실제로는 게임 창이다(미리보기 때는 설정창의 모니터). 포그라운드를 못 얻으면 미터의 모니터.</summary>
    private System.Drawing.Rectangle GameMonitorBounds()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero && _overlayWindow is { } meter)
        {
            fg = new WindowInteropHelper(meter).Handle;
        }

        return fg != IntPtr.Zero
            ? System.Windows.Forms.Screen.FromHandle(fg).Bounds
            : System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    // ---------------------------------------------------------------- 공격 방향

    /// <summary>소비자 스레드. 판정은 여기서 끝내고 UI 는 신호 종류가 바뀔 때만 깨운다 — 타격은 초당 수십 번이다.</summary>
    private void OnOwnHit(OwnHitObservation hit, OverlayWindow overlay)
    {
        var preferred = (PreferredAttackDirection)_directionPreferred;
        if (preferred == PreferredAttackDirection.Off)
        {
            return;
        }

        DirectionObservation observation = AttackDirectionPolicy.Classify(preferred, hit);
        if (observation != DirectionObservation.Ignore && _directionState.Observe(observation, NowMs()))
        {
            Dispatcher.BeginInvoke(() => RefreshDirection(overlay));
        }
    }

    private void RefreshDirection(OverlayWindow overlay)
    {
        if (_directionPanel is null || _directionVm is null || _settings is null)
        {
            return;
        }

        long now = NowMs();
        bool preview = now < _directionPreviewUntil;
        var preferred = (PreferredAttackDirection)_directionPreferred;
        (DirectionCue cue, double opacity) = _directionState.Current(now);
        bool show = preview
                    || (preferred != PreferredAttackDirection.Off && cue != DirectionCue.None
                        && (_controller?.CompanionBaseShown ?? true));

        if (!show)
        {
            // 신호는 살아 있는데 게임이 앞에 없어서(다른 창을 눌렀다) 숨긴 경우에는 타이머를 계속 돌린다. 틀린 타격이
            // 이어지는 동안 신호 종류는 '틀림' 그대로라 OnOwnHit 이 UI 를 다시 깨우지 않는다 — 여기서 멈추면 게임으로
            // 돌아와 계속 틀린 방향으로 쳐도, 1.5초 넘게 쉬어 신호가 한 번 꺼지기 전까지 창이 다시 안 떴다(3.5.0).
            // 신호가 꺼지면(None) 타이머도 멈춘다 — 유휴 비용 0 은 그대로다.
            if (preferred != PreferredAttackDirection.Off && cue != DirectionCue.None)
            {
                _directionTimer?.Start();
            }
            else
            {
                _directionTimer?.Stop();
            }

            if (_directionShown)
            {
                _directionShown = false;
                _directionPanel.Fade();
            }

            return;
        }

        // 방향을 끈 채 미리보기를 누르면 후방 견본으로 보여 준다(위치만 잡으면 되니까).
        _directionVm.Show(preferred == PreferredAttackDirection.Off ? PreferredAttackDirection.Back : preferred, cue, opacity, preview);

        if (!_directionShown)
        {
            if (!_directionPositioned)
            {
                // 자리를 정한 적이 없으면 미터 아래쪽에 둔다 — 버프·쿨타임 오버레이와 겹치지 않는 자리.
                Window anchor = PanelAnchor(overlay);
                _directionPanel.Left = anchor.Left;
                _directionPanel.Top = anchor.Top + anchor.ActualHeight + 12;
            }

            _directionShown = true;
        }

        // 미리보기 동안만 클릭을 받는다(끌어 옮기기). 실제 신호는 전투 중에 뜨므로 절대 클릭을 먹지 않는다.
        _directionPanel.SetClickThrough(!preview);
        _directionPanel.Present(true);
        _directionPanel.ReassertTopmostIfBuried();
        _directionTimer?.Start();
    }

    private void StopCombatAssist()
    {
        _edgeFadeTimer?.Stop();
        _edgeWatchTimer?.Stop();
        _directionTimer?.Stop();
    }
}
