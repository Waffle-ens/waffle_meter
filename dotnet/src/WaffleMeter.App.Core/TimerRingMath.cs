namespace WaffleMeter.App.Core;

/// <summary>
/// 버프 링·쿨타임 파이의 <b>프레임 보간</b> 규칙. 데이터는 그대로 500ms(버프)/250ms(쿨) 틱으로 오고, 그 사이를
/// "마지막 스냅샷 + 흐른 시간"으로 채워 링이 초당 2~4번 툭툭 끊기지 않고 흐르게 한다. 순수 함수라 헤드리스로 고정한다.
///
/// <para><b>왜 각도를 계단으로 자르나.</b> 앱은 소프트웨어 렌더 + 레이어드 창이라 프레임마다 그리면 그만큼 CPU 를
/// 쓴다(쿨 오버레이 32칸을 24fps 로 매번 다시 그리면 코어 ~10%였다는 실측이 이 저장소에 있다). 그래서 보간된 진행률을
/// <see cref="StepsPerTurn"/> 칸으로 자르고, 칸이 실제로 바뀐 슬롯만 기하를 다시 만든다 — 다시 만들지 않은 슬롯은
/// 무효화도 없어서 그리지 않는다. 2°(180칸)면 100% 배율 링 둘레 135 DIP 에서 칸당 0.75px 로, 눈에는 연속으로 읽히고
/// 60초 버프는 초당 3번, 10초 쿨은 초당 18번만 다시 그린다.</para>
/// </summary>
public static class TimerRingMath
{
    /// <summary>한 바퀴를 몇 칸으로 자르나(2° 한 칸).</summary>
    public const int StepsPerTurn = 180;

    /// <summary>보간 프레임 상한. 계단이 이보다 자주 바뀌어도(짧은 쿨) 이 이상 그리지 않는다. 24 = GaugeFxClock 과 같은
    /// 박자. 합성 실측(SoftwareOnly, 쿨 16칸)에서 30 과 24 의 차이는 잡음 안이었고 — 비용은 프레임당 창 재렌더가
    /// 대부분이다 — 링이 끊겨 보이지 않는 선에서 낮은 쪽을 골랐다.</summary>
    public const double MaxFps = 24.0;

    /// <summary>스냅샷 시점 잔여 <paramref name="remainingAtSnapshotMs"/> 에서 <paramref name="elapsedMs"/> 가 흐른 뒤의
    /// 진행률(남은 비율, 0..1). 전체 길이를 모르면(≤0) 1(가득) — 모르는 분모로 움직이는 거짓을 그리지 않는다.</summary>
    public static double Progress(long remainingAtSnapshotMs, long totalMs, double elapsedMs)
    {
        if (totalMs <= 0)
        {
            return 1.0;
        }

        double remaining = remainingAtSnapshotMs - Math.Max(0, elapsedMs);
        return Math.Clamp(remaining / totalMs, 0.0, 1.0);
    }

    /// <summary>진행률 → 계단 번호(0..<see cref="StepsPerTurn"/>). 올림이라 조금이라도 남았으면 최소 한 칸은 보인다 —
    /// 0 칸(링 없음)은 정말로 다 끝났을 때만이다.</summary>
    public static int Step(double progress)
    {
        if (progress <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Ceiling(progress * StepsPerTurn - 1e-9), 1, StepsPerTurn);
    }

    /// <summary>계단 번호 → 그릴 진행률.</summary>
    public static double FromStep(int step) => Math.Clamp(step, 0, StepsPerTurn) / (double)StepsPerTurn;
}

/// <summary>프레임 상한 거르개. 디스플레이 주사율로 오는 렌더 콜백을 <c>maxFps</c> 이하로 솎는다.</summary>
public sealed class FrameThrottle
{
    private readonly double _minInterval;
    private double _last = double.NegativeInfinity;

    public FrameThrottle(double maxFps) => _minInterval = maxFps > 0 ? 1.0 / maxFps : 0;

    /// <summary>이번 콜백에서 일할지. 시간은 초 단위 단조 시계. 주사율이 상한의 배수가 아니어도(144Hz 등) 평균이
    /// 상한을 넘지 않도록, 지난 실행 시각이 아니라 간격만큼 앞으로 민 시각을 기준으로 삼되 오래 멈췄다 돌아오면
    /// 몰아치지 않게 현재로 다시 맞춘다.</summary>
    public bool ShouldRun(double nowSeconds)
    {
        // 1ms 여유: 60Hz 콜백 두 번(33.3ms)이 30fps 간격(33.3ms)에 부동소수 오차로 못 미쳐 한 프레임 밀리는 것을 막는다.
        if (nowSeconds - _last < _minInterval - 0.001)
        {
            return false;
        }

        _last = nowSeconds - _last > 2 * _minInterval ? nowSeconds : _last + _minInterval;
        return true;
    }

    /// <summary>재개 시 첫 콜백을 곧바로 통과시킨다.</summary>
    public void Reset() => _last = double.NegativeInfinity;
}
