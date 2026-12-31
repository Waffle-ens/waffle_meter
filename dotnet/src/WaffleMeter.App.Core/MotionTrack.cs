namespace WaffleMeter.App.Core;

/// <summary>값 하나가 이전 값에서 새 값으로 이어지는 궤적. 끝나면 목표값을 <b>정확히</b> 돌려준다 — 화면에 남는
/// 숫자는 언제나 집계가 준 숫자여야 한다.</summary>
public struct MotionTrack
{
    private double _from;
    private double _startMs;
    private double _durationMs;

    public double Target { get; private set; }

    /// <summary>움직임 없이 그 값으로 놓는다.</summary>
    public void Snap(double value)
    {
        _from = Target = value;
        _durationMs = 0;
    }

    /// <summary>지금 보이는 값에서 새 목표로 방향을 튼다. 목표가 그대로면 진행 중인 움직임을 건드리지 않는다 —
    /// 같은 값을 다시 칠하는 갱신(색 변경 등)이 움직임을 처음부터 되풀이하면 안 된다.</summary>
    public void Retarget(double target, double nowMs, double durationMs)
    {
        if (target.Equals(Target))
        {
            return;
        }

        _from = At(nowMs);
        Target = target;
        _startMs = nowMs;
        _durationMs = double.IsFinite(_from) && double.IsFinite(target) ? durationMs : 0;
    }

    /// <summary>지금 보이는 자리를 <paramref name="from"/> 으로 두고 목표까지 움직인다.</summary>
    public void Start(double from, double target, double nowMs, double durationMs)
    {
        _from = from;
        Target = target;
        _startMs = nowMs;
        _durationMs = durationMs;
    }

    public readonly bool IsRunning(double nowMs) => _durationMs > 0 && nowMs < _startMs + _durationMs;

    public readonly double At(double nowMs)
    {
        if (!IsRunning(nowMs))
        {
            return Target;
        }

        double left = 1 - Math.Clamp((nowMs - _startMs) / _durationMs, 0, 1);
        return Target + (_from - Target) * left * left * left; // ease-out: 처음에 빠르고 끝에서 잦아든다
    }
}

/// <summary>미터 움직임의 길이와 조건.</summary>
public static class MeterMotionTiming
{
    /// <summary>초당 그리는 횟수의 상한(버프·쿨 링과 같다). 오버레이는 소프트웨어 렌더라 프레임마다 창 전체를 다시 올린다.</summary>
    public const double MaxFps = TimerRingMath.MaxFps;

    /// <summary>이보다 자주 갱신하면 움직이지 않는다. 값이 이미 촘촘히 바뀌어 이어 줄 틈이 없는데, 쉬는 프레임도 없어져
    /// 비용만 커진다.</summary>
    public const int MinRefreshIntervalMs = 300;

    /// <summary>게이지·숫자. 다음 갱신이 오기 전에 끝나야 숫자가 한 번은 멈춰 읽힌다.</summary>
    public static double ValueMs(int refreshIntervalMs) => Math.Min(200, refreshIntervalMs * 0.6);

    /// <summary>순위 이동. 멀리 갈수록 조금 더 걸리되 다음 갱신을 넘지 않는다.</summary>
    public static double RankMs(double rows, int refreshIntervalMs) =>
        Math.Min(Math.Clamp(140 + 40 * Math.Abs(rows), 180, 280), refreshIntervalMs * 0.8);

    /// <summary>보스 HP. 크게 깎일수록 조금 더 걸린다.</summary>
    public static double BossMs(double drop, int refreshIntervalMs) =>
        Math.Min(Math.Clamp(150 + 1000 * drop, 150, 350), refreshIntervalMs * 0.8);

    /// <summary>보스 HP 를 이어 줄지: 같은 대상의 HP 가 줄 때만. 대상이 바뀌거나 HP 가 늘면(재시도·회복) 바로 놓는다.</summary>
    public static bool BossFlows(int previousTarget, int target, double previousRatio, double ratio) =>
        previousTarget == target && target != 0 && ratio < previousRatio;
}
