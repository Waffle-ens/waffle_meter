using System.Diagnostics;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 버프/쿨타임 오버레이의 링·파이 프레임 보간 구동기. 패널마다 하나.
///
/// <para><b>구독 조건이 전부다.</b> <c>CompositionTarget.Rendering</c> 은 구독하는 동안 WPF 렌더 루프를 디스플레이
/// 주사율로 깨워 두므로, (1) 패널이 화면에 떠 있고 (2) 흘러가는 타이머가 하나라도 있을 때만 구독한다. 둘 중 하나라도
/// 아니면 구독을 떼서 유휴 비용이 정확히 0 이 된다(전투 밖·오버레이 숨김·전부 준비 상태).</para>
///
/// <para><b>그리는 횟수.</b> 콜백은 <see cref="TimerRingMath.MaxFps"/>(24) 이하로 솎고, 그 안에서도 슬롯은 각도 계단이
/// 바뀔 때만 기하를 다시 만든다(<see cref="TimerRingMath"/>). 그래서 실제 다시 그리기는 짧은 쿨이 돌 때 24fps,
/// 긴 버프만 있을 때 초당 몇 번이다. 데이터 틱(버프 500ms·쿨 250ms)은 그대로이고, 이건 그 사이를 채울 뿐이다.</para>
///
/// <para><see cref="GaugeFxClock"/> 과 같은 모양(공유 시계 하나 + 수요가 있을 때만 구독)이지만, 그쪽은 닉네임 연출
/// 게이트에 묶여 있어 쓰지 않는다 — 저사양 모드가 버프 링 보간까지 끄는 건 다른 결정이다.</para>
/// </summary>
internal sealed class OverlayRingAnimator
{
    private readonly Func<bool> _hasActiveTimers;
    private readonly Action<long> _frame;
    private readonly FrameThrottle _throttle = new(TimerRingMath.MaxFps);
    private bool _visible;
    private bool _subscribed;

    private static bool _enabled = true;
    private static event Action? EnabledChanged;

    /// <summary>설정 "버프·쿨 링 부드럽게"(<c>overlayRingInterpolation</c>). 끄면 모든 구동기가 구독을 떼고, 링은 데이터 틱이
    /// 놓는 자리에서 한 칸씩 움직이던 예전 모습으로 돌아간다(뷰모델이 틱마다 진행률을 직접 놓으므로 따로 할 일이 없다).</summary>
    public static bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
            {
                return;
            }

            _enabled = value;
            EnabledChanged?.Invoke();
        }
    }

    /// <summary>지금 구독 중인 구동기 수(진단·측정용).</summary>
    public static int Running { get; private set; }

    public OverlayRingAnimator(Func<bool> hasActiveTimers, Action<long> frame)
    {
        _hasActiveTimers = hasActiveTimers;
        _frame = frame;
        EnabledChanged += Sync;
    }

    /// <summary>창이 닫혔다: 렌더 구독과 전역 토글 구독을 함께 뗀다(정적 이벤트가 닫힌 창을 붙잡지 않게).</summary>
    public void Detach()
    {
        EnabledChanged -= Sync;
        SetVisible(false);
    }

    /// <summary>패널이 화면에 떴다/내려갔다(OverlayPanelWindow.OnPresented/OnParked).</summary>
    public void SetVisible(bool visible)
    {
        _visible = visible;
        Sync();
    }

    /// <summary>수요(흘러가는 타이머 유무)가 바뀌었을 수 있다 — 뷰모델의 ActiveTimersChanged 에 물린다.</summary>
    public void Sync()
    {
        bool want = _enabled && _visible && _hasActiveTimers();
        if (want == _subscribed)
        {
            return;
        }

        if (want)
        {
            _throttle.Reset();
            CompositionTarget.Rendering += OnRendering;
            Running++;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
            Running--;
        }

        _subscribed = want;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        if (!_throttle.ShouldRun(now / (double)Stopwatch.Frequency))
        {
            return;
        }

        _frame(now);
    }
}
