using System.Globalization;
using WaffleMeter.Services;

namespace WaffleMeter.App.Core;

/// <summary>
/// 마지막 업데이트 실패. 재시작 뒤에도 "왜 안 됐는지"를 볼 수 있게 설정 파일에 한 줄로 남긴다.
/// <para>그 뒤에 버전이 올라갔으면 지난 일이라 보여 주지 않는다(<see cref="Load"/>).</para>
/// </summary>
public sealed record UpdateFailureRecord(DateTimeOffset At, string AppVersion, UpdateFailureKind Kind, string Detail)
{
    private const string FailureKey = "update.lastFailure";
    private const string ApplyingKey = "update.applying";

    public string Code => UpdateFailureAdvice.CodeOf(Kind);

    /// <summary>"1월 1일 14:03 · 네트워크 N3 · HttpRequestException(403): …"</summary>
    public string Summary
    {
        get
        {
            string when = At.ToLocalTime().ToString("M월 d일 HH:mm", CultureInfo.InvariantCulture);
            string line = $"{when} · {UpdateFailureAdvice.GroupLabel(Kind)} {Code}";
            return Detail.Length > 0 ? $"{line} · {Detail}" : line;
        }
    }

    public void Save(PropertyHandler props) => props.SetProperty(FailureKey, string.Join('|',
        At.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), AppVersion, Kind.ToString(),
        Detail.ReplaceLineEndings(" ")));

    /// <summary>남아 있는 실패. 없거나, 깨졌거나, 다른 버전에서 난 것이면 null.</summary>
    public static UpdateFailureRecord? Load(PropertyHandler props, string appVersion)
    {
        string[] parts = (props.GetProperty(FailureKey) ?? string.Empty).Split('|', 4);
        if (parts.Length != 4
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long ms)
            || ms > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            || !Enum.TryParse(parts[2], out UpdateFailureKind kind) || !Enum.IsDefined(kind)
            || parts[1] != appVersion)
        {
            return null;
        }

        return new UpdateFailureRecord(DateTimeOffset.FromUnixTimeMilliseconds(ms), parts[1], kind, parts[3]);
    }

    /// <summary>「지금 재시작」을 눌러 설치로 넘어가기 직전. 설치는 이 프로세스가 끝난 뒤에 일어나 결과를 볼 수 없으므로,
    /// 목표 버전을 적어 두고 다음 실행에서 맞춰 본다(<see cref="CheckApplied"/>).</summary>
    public static void MarkApplying(PropertyHandler props, string targetVersion) =>
        props.SetProperty(ApplyingKey, targetVersion);

    /// <summary>기동 시 한 번. 적용하려던 버전으로 올라오지 않았으면 그 사실을 실패로 남긴다.</summary>
    public static void CheckApplied(PropertyHandler props, string appVersion, DateTimeOffset now)
    {
        if (props.GetProperty(ApplyingKey) is not { Length: > 0 } target)
        {
            return;
        }

        props.RemoveProperty(ApplyingKey);
        if (IsOlder(appVersion, target))
        {
            new UpdateFailureRecord(now, appVersion, UpdateFailureKind.ApplyFailed, $"v{target} 설치가 끝나지 않음").Save(props);
        }
    }

    private static bool IsOlder(string current, string target) =>
        Version.TryParse(current.Split('-', '+')[0], out Version? a)
        && Version.TryParse(target.Split('-', '+')[0], out Version? b)
        && a < b;
}
