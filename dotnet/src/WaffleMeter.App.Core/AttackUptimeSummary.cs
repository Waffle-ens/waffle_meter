using System.Globalization;
using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>
/// 상세창 「공격 가동률」 줄에 들어갈 문구. 표시 계층(App.Wpf)에는 테스트 프로젝트가 없어서, 숫자 → 문장 변환을
/// 여기 두고 테스트로 고정한다.
/// <para>값이 없을 때 "0%"가 아니라 "—"를 쓴다. 0%는 "전투 내내 손을 놓았다"로 읽히는데, 실제 사유는 보스 전투가
/// 아니거나 · 기능이 생기기 전에 저장된 기록이라 타격 시각이 없거나 · 직접 타격이 하나도 없는 경우라서다.</para>
/// </summary>
/// <param name="HasValue">계산된 값이 있나.</param>
/// <param name="Rate">가동률 0~100(%). 값이 없으면 null.</param>
/// <param name="RateText">"87.3%" 또는 "—".</param>
/// <param name="DetailText">"활동 123.4초 / 가능 141.2초 · 무적 12.0초 · 최장 공백 6.2초" 또는 사유 한 줄.</param>
public sealed record AttackUptimeSummary(bool HasValue, double? Rate, string RateText, string DetailText)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string UnavailableText = "계산할 수 없어요 — 보스 전투가 아니거나, 타격 시각이 저장되기 전의 기록이에요.";

    /// <summary>값이 없는 상태.</summary>
    public static AttackUptimeSummary None { get; } = new(false, null, "—", UnavailableText);

    public static AttackUptimeSummary From(AttackUptime? uptime)
    {
        if (uptime is null || uptime.Rate is not { } rate)
        {
            return None;
        }

        double pct = rate * 100.0;
        string detail = $"활동 {Seconds(uptime.ActiveMs)} / 가능 {Seconds(uptime.AvailableMs)}";
        if (uptime.ImmuneMs > 0)
        {
            detail += $" · 무적 {Seconds(uptime.ImmuneMs)}";
        }

        detail += $" · 최장 공백 {Seconds(uptime.LongestGapMs)}";
        return new AttackUptimeSummary(true, pct, pct.ToString("F1", Inv) + "%", detail);
    }

    /// <summary>"123.4초". 소수 한 자리 — 3초 창 단위의 지표라 ms 까지 보여 줄 정밀도가 없다.</summary>
    public static string Seconds(int ms) => (ms / 1000.0).ToString("0.0", Inv) + "초";
}
