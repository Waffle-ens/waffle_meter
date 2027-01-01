using System.Globalization;
using WaffleMeter.Data;
using WaffleMeter.Services;

namespace WaffleMeter.App.Core;

/// <summary>전투 기록 보관 개수. 전투와 허수아비에 각각 적용한다.</summary>
public static class BattleHistoryRetention
{
    public const string Key = "history.keepCount";
    public const int Default = BattleLogRepository.DefaultLimit;

    /// <summary>⚠️ 더 늘리지 마라. 기록은 기동할 때 전부 읽어 들고 있는다 — 한 건이 평균 0.8MB 라 200 이면
    /// 허수아비까지 400건, 300MB 를 넘는다.</summary>
    public static readonly IReadOnlyList<int> Choices = [30, 50, 100];

    /// <summary>고를 수 없는 값(손으로 고친 파일, 다른 버전의 설정 코드)은 기본값으로 읽는다.</summary>
    public static int Normalize(int value) => Choices.Contains(value) ? value : Default;

    /// <summary>저장된 값. 기록은 설정 모델이 만들어지기 전에 불러온다.</summary>
    public static int Read(PropertyHandler props) =>
        int.TryParse(props.GetProperty(Key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? Normalize(v) : Default;

    /// <summary>이 개수로 줄이면 지워질 기록 수.</summary>
    public static (int Battles, int Dummies) Removed(IEnumerable<DpsReport> reports, int limit)
    {
        int battles = 0, dummies = 0;
        foreach (DpsReport report in reports)
        {
            _ = report.Target?.Mob.IsDummy == true ? dummies++ : battles++;
        }

        return (Math.Max(0, battles - limit), Math.Max(0, dummies - limit));
    }

    /// <summary>지우기 전에 보일 말.</summary>
    public static (string Heading, string Body, string Confirm) Ask((int Battles, int Dummies) removed, int limit)
    {
        string what = string.Join("와 ", new[]
        {
            removed.Battles > 0 ? $"전투 기록 {removed.Battles}개" : null,
            removed.Dummies > 0 ? $"허수아비 기록 {removed.Dummies}개" : null,
        }.Where(t => t != null));
        int total = removed.Battles + removed.Dummies;
        return ($"오래된 기록 {total}개를 지울까요?",
            $"보관 개수를 {limit}개로 줄이면 {what}가 지워집니다. 지운 기록은 되돌릴 수 없습니다.",
            $"{total}개 지우기");
    }
}
