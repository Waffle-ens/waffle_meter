namespace WaffleMeter.App.Core;

/// <summary>
/// 대기 중인 미터의 겉모습 — 언제 흐려지고, 헤더 버튼을 언제 보이는가. 창 크기와 표시 여부는 바꾸지 않는다.
/// </summary>
public sealed class MeterIdleLook(long nowMs)
{
    public const int DelayDefaultSec = 5, DelayMinSec = 1, DelayMaxSec = 30;
    public const int OpacityDefault = 50, OpacityMin = 20, OpacityMax = 90;

    private long _lastActive = nowMs;
    private bool _wasEnabled;

    /// <summary>지금 흐리게 그릴지.</summary>
    /// <param name="awake">전투 중이거나, 커서가 미터 위에 있거나, 지난 전투를 보는 중. 이 동안은 언제나
    /// 또렷하고, 끝난 순간부터 지연을 센다.</param>
    public bool IsDimmed(bool enabled, int delaySec, bool awake, long nowMs)
    {
        if (!enabled || awake || !_wasEnabled)
        {
            _wasEnabled = enabled;
            _lastActive = nowMs;
            return false;
        }

        return nowMs - _lastActive >= Math.Clamp(delaySec, DelayMinSec, DelayMaxSec) * 1000L;
    }

    /// <summary>헤더 버튼을 보일지. 클릭 통과로 잠긴 미터에서는 커서를 올려도 안 나온다 — 누를 수 없는 버튼이
    /// 커서가 지나갈 때마다 깜빡이기만 한다(잠금 표시는 따로 언제나 보인다).</summary>
    public static bool ShowButtons(bool always, bool hovered, bool clickThrough) => always || (hovered && !clickThrough);

    public static int ClampOpacity(int percent) => Math.Clamp(percent, OpacityMin, OpacityMax);
}
