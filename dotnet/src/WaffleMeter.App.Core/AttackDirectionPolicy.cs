using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>공격 방향 오버레이에서 사용자가 노리는 방향.</summary>
public enum PreferredAttackDirection
{
    Off = 0,
    Back = 1,
    Front = 2,
}

/// <summary>본인 타격 한 번을 방향 기준으로 본 결과.</summary>
public enum DirectionObservation
{
    /// <summary>판정 대상이 아니다(방향 끔·DoT·무방향·현재 보스가 아님·피해 0).</summary>
    Ignore = 0,
    Correct = 1,
    Mismatch = 2,
}

/// <summary>오버레이가 지금 그려야 하는 신호.</summary>
public enum DirectionCue
{
    None = 0,
    Mismatch = 1,
    Correct = 2,
}

/// <summary>
/// 공격 방향 오버레이의 판정 규칙. App.Wpf 에는 테스트 프로젝트가 없어서 결정은 여기 두고 창은 그리기만 한다
/// (<see cref="MemoOverlayPolicy"/> 와 같은 이유).
///
/// <para><b>방향은 위치 바이트 그대로다.</b> 0x3804 의 위치 바이트(1 = 후방, 2 = 정면, 0 = 측면·무방향)를 해석 없이
/// 쓴다. 0 은 맞지도 틀리지도 않다 — 측면 타격과 방향 자료가 없는 타격(원거리·광역 일부)이 섞여 있어 어느 쪽으로도
/// 읽을 수 없다. 스킬 코드 자릿수로 거르는 게이트는 두지 않는다(일의 자리에 주력 피해 컴포넌트가 있다).</para>
/// </summary>
public static class AttackDirectionPolicy
{
    public const int BackPosition = 1;
    public const int FrontPosition = 2;

    /// <summary>설정 파일에 저장하는 값. 저장 단위는 문자열로 고정한다(정수 인덱스는 항목이 늘면 구·신 빌드가 서로를
    /// 조용히 오독한다).</summary>
    public const string OffKey = "off";
    public const string BackKey = "back";
    public const string FrontKey = "front";

    /// <summary>저장값 → 방향. 모르는 값(손으로 고친 파일·미래 빌드)은 끔으로 읽는다 — 틀린 방향 경고를 띄우느니
    /// 아무것도 안 띄우는 게 낫다.</summary>
    public static PreferredAttackDirection Parse(string? key) => key switch
    {
        BackKey => PreferredAttackDirection.Back,
        FrontKey => PreferredAttackDirection.Front,
        _ => PreferredAttackDirection.Off,
    };

    public static string ToKey(PreferredAttackDirection direction) => direction switch
    {
        PreferredAttackDirection.Back => BackKey,
        PreferredAttackDirection.Front => FrontKey,
        _ => OffKey,
    };

    /// <summary>
    /// 본인 타격 하나를 판정한다. 맞다/틀리다는 <b>방향이 실린 직격이 현재 보스에 들어갔을 때만</b> 나온다.
    /// <list type="bullet">
    /// <item><description>DoT 틱은 제외 — 방향 바이트가 없고, 걸어 둔 뒤 자리를 옮겨도 계속 들어온다.</description></item>
    /// <item><description>현재 보스가 아닌 대상(쫄·수정체·다른 몹)은 제외 — 보스 뒤를 잡으려고 돌다가 옆의 쫄을 친
    /// 타격이 경고를 띄우면 안 된다.</description></item>
    /// <item><description>위치 0 은 제외(위 클래스 설명).</description></item>
    /// </list>
    /// </summary>
    public static DirectionObservation Classify(PreferredAttackDirection preferred, OwnHitObservation hit)
    {
        if (preferred == PreferredAttackDirection.Off
            || hit.Dot
            || hit.Damage <= 0
            || !hit.OnCurrentBossTarget
            || hit.Position is not (BackPosition or FrontPosition))
        {
            return DirectionObservation.Ignore;
        }

        int wanted = preferred == PreferredAttackDirection.Back ? BackPosition : FrontPosition;
        return hit.Position == wanted ? DirectionObservation.Correct : DirectionObservation.Mismatch;
    }
}

/// <summary>
/// 공격 방향 신호의 시간 규칙. 소비자 스레드(<see cref="Observe"/>)와 UI 스레드(<see cref="Current"/>)가 함께 쓰므로
/// 잠금으로 보호한다.
///
/// <para><b>틀림</b>은 마지막으로 틀린 타격부터 <see cref="MismatchHoldMs"/> 동안 보이고, 끝의
/// <see cref="MismatchFadeMs"/> 에 걸쳐 흐려진다. 틀린 타격이 계속 오면 계속 갱신된다.</para>
/// <para><b>맞음</b>은 "틀림이 떠 있는 동안 맞는 방향으로 친" 순간에만 짧게 뜬다 — 자리를 고쳤다는 확인이다. 원래
/// 맞는 자리에서 계속 치는 동안에는 아무것도 띄우지 않는다. 그렇지 않으면 타격마다 초록 신호가 깜빡여, 화면 구석에
/// 늘 무언가 움직이는 창이 된다.</para>
/// </summary>
public sealed class AttackDirectionAlertState
{
    /// <summary>틀림 신호가 마지막 틀린 타격 뒤로 남는 시간(흐려지는 구간 포함).</summary>
    public const long MismatchHoldMs = 1500;

    /// <summary>틀림 신호가 사라지기 전 흐려지는 구간.</summary>
    public const long MismatchFadeMs = 300;

    /// <summary>맞음 신호가 남는 시간(흐려지는 구간 포함). 확인 표시라 짧다.</summary>
    public const long CorrectHoldMs = 700;

    /// <summary>맞음 신호가 흐려지는 구간.</summary>
    public const long CorrectFadeMs = 250;

    private readonly object _gate = new();
    private long _mismatchAt = long.MinValue;
    private long _correctAt = long.MinValue;

    /// <summary>
    /// 판정 하나를 반영한다. 화면이 <b>새로 깨어나야 할 때</b>(신호 종류가 바뀌었을 때) true — 호출자는 그때만 UI
    /// 스레드로 넘기면 된다. 틀림이 이미 떠 있는 동안의 추가 틀림은 시각만 늘리고 false 다.
    /// </summary>
    public bool Observe(DirectionObservation observation, long nowMs)
    {
        lock (_gate)
        {
            DirectionCue before = CueLocked(nowMs);
            switch (observation)
            {
                case DirectionObservation.Mismatch:
                    _mismatchAt = nowMs;
                    _correctAt = long.MinValue;
                    break;
                case DirectionObservation.Correct when before == DirectionCue.Mismatch:
                    _correctAt = nowMs;
                    _mismatchAt = long.MinValue;
                    break;
                default:
                    return false;
            }

            return CueLocked(nowMs) != before;
        }
    }

    /// <summary>지금 그릴 신호와 불투명도(0..1). 신호가 없으면 (None, 0).</summary>
    public (DirectionCue Cue, double Opacity) Current(long nowMs)
    {
        lock (_gate)
        {
            DirectionCue cue = CueLocked(nowMs);
            return cue switch
            {
                DirectionCue.Mismatch => (cue, FadeOpacity(nowMs - _mismatchAt, MismatchHoldMs, MismatchFadeMs)),
                DirectionCue.Correct => (cue, FadeOpacity(nowMs - _correctAt, CorrectHoldMs, CorrectFadeMs)),
                _ => (DirectionCue.None, 0.0),
            };
        }
    }

    /// <summary>전부 지운다(방향을 끄거나 바꿨을 때 — 옛 방향 기준의 틀림이 남아 있으면 안 된다).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _mismatchAt = long.MinValue;
            _correctAt = long.MinValue;
        }
    }

    private DirectionCue CueLocked(long nowMs)
    {
        if (IsLive(_mismatchAt, nowMs, MismatchHoldMs))
        {
            return DirectionCue.Mismatch;
        }

        return IsLive(_correctAt, nowMs, CorrectHoldMs) ? DirectionCue.Correct : DirectionCue.None;
    }

    private static bool IsLive(long at, long nowMs, long holdMs) =>
        at != long.MinValue && nowMs >= at && nowMs - at < holdMs;

    /// <summary>보이는 구간의 앞쪽은 1, 마지막 <paramref name="fadeMs"/> 동안 1 → 0 으로 곧게 내려간다.</summary>
    private static double FadeOpacity(long elapsedMs, long holdMs, long fadeMs)
    {
        long fadeStart = holdMs - fadeMs;
        if (elapsedMs <= fadeStart)
        {
            return 1.0;
        }

        return Math.Clamp((double)(holdMs - elapsedMs) / fadeMs, 0.0, 1.0);
    }
}
