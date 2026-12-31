using System.Globalization;

namespace WaffleMeter.App.Core;

/// <summary>
/// 버프 오버레이와 쿨타임 오버레이의 남은 시간 숫자. 둘이 같은 규칙을 쓴다 — <b>올림</b>이라 남아 있는 동안은
/// 절대 0 이 아니고, 60초부터는 m:ss 다. 종전에는 버프만 내림이라 마지막 1초 내내 "0s"였고, 같은 순간에 끝나는
/// 버프와 쿨이 1 차이로 보였다.
/// </summary>
public static class OverlayCountdown
{
    /// <summary>두 오버레이의 갱신 주기(ms). 숫자가 늦게 바뀌는 한도이기도 하다.</summary>
    public const int TickMs = 250;

    public static string Text(long remainingMs, string unit = "")
    {
        long s = (Math.Max(0, remainingMs) + 999) / 1000;
        return s >= 60
            ? $"{(s / 60).ToString(CultureInfo.InvariantCulture)}:{s % 60:D2}"
            : s.ToString(CultureInfo.InvariantCulture) + unit;
    }
}
