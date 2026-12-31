using System.Text;
using System.Text.RegularExpressions;

namespace WaffleMeter.App.Core;

/// <summary>「진단 정보 복사」에 담기는 재료. 모으는 일은 앱이 하고, 여기서는 글로 만들기만 한다.</summary>
public sealed record DiagnosticInfo(
    string AppVersion,
    string Os,
    string CaptureBackend,
    string CaptureState,
    string GameState,
    string UpdateState,
    UpdateFailureRecord? LastUpdateFailure = null,
    string? LastCaptureError = null,
    string? LastCrash = null);

/// <summary>
/// 제보에 붙여 넣을 진단 글. <b>보내지 않는다</b> — 클립보드에 넣기만 하고, 어디에 붙일지는 사용자가 정한다.
/// <para>캐릭터 이름·서버·설치 식별자는 재료에 아예 없고, 예외 글에 섞여 들어오는 사용자 폴더 경로는 전체를
/// <see cref="MaskUserPath"/> 로 한 번 거른다.</para>
/// </summary>
public static partial class DiagnosticReport
{
    private const int MaxCrashChars = 1500;

    public static string Build(DiagnosticInfo info, DateTimeOffset now, string userProfile)
    {
        var text = new StringBuilder();
        void Line(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                text.Append(label).Append(": ").AppendLine(value.Trim());
            }
        }

        text.AppendLine("[와플 미터 진단 정보]");
        Line("시각", now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        Line("버전", "v" + info.AppVersion);
        Line("Windows", info.Os);
        Line("캡처 방식", info.CaptureBackend);
        Line("캡처 상태", info.CaptureState);
        Line("게임", info.GameState);
        Line("업데이트", info.UpdateState);
        Line("마지막 업데이트 실패", info.LastUpdateFailure?.Summary);
        Line("마지막 캡처 오류", info.LastCaptureError);
        if (!string.IsNullOrWhiteSpace(info.LastCrash))
        {
            text.AppendLine("마지막 오류:").AppendLine(info.LastCrash.Trim());
        }

        return MaskUserPath(text.ToString(), userProfile);
    }

    /// <summary>오류 기록 파일의 마지막 항목(빈 줄로 나뉜 "시각 + 예외"). 길면 앞부분만 — 원인은 앞에 있다.</summary>
    public static string? LastLogEntry(string? log)
    {
        if (string.IsNullOrWhiteSpace(log))
        {
            return null;
        }

        string entry = log.ReplaceLineEndings("\n").TrimEnd().Split("\n\n")[^1].Trim();
        return entry.Length <= MaxCrashChars ? entry : entry[..MaxCrashChars] + "…";
    }

    /// <summary>사용자 폴더 경로를 <c>%USERPROFILE%</c> 로 바꾼다. 프로필이 기본 위치가 아닐 수도 있고(드라이브 이동),
    /// 글 안의 경로가 다른 표기(슬래시, 역슬래시 두 번)일 수도 있어서 실제 프로필 경로와 <c>X:\Users\이름</c> 모양을 둘 다
    /// 거른다. 폴더 이름의 공백까지 이름으로 보므로, 구분자가 뒤따르지 않으면 그 줄 끝까지 지워진다 — 덜 지우는 것보다 낫다.</summary>
    public static string MaskUserPath(string text, string userProfile)
    {
        const string mask = "%USERPROFILE%";
        text = UsersFolder().Replace(text, mask); // 먼저 — 이름에 공백이 있는 다른 계정이 앞토막만 지워지지 않게
        string profile = userProfile.TrimEnd('\\', '/');
        if (profile.Length > 3)
        {
            string pattern = string.Join(@"[\\/]+", profile.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape))
                             + @"(?![^\\/\s""'<>|:*?,;)])";
            text = Regex.Replace(text, pattern, mask, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return text;
    }

    [GeneratedRegex(@"[a-z]:[\\/]+Users[\\/]+[^\\/\r\n""'<>|:*?]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UsersFolder();
}

/// <summary>시작에 실패했을 때 보여 줄 글.</summary>
public static class StartupFailure
{
    /// <param name="stage">어디까지 갔나("설정 읽기" 등).</param>
    /// <param name="logPath">기록 파일. 못 남겼으면 null.</param>
    public static string Describe(string stage, Exception error, string? logPath)
    {
        Exception cause = error;
        while (cause is TypeInitializationException or System.Reflection.TargetInvocationException or AggregateException
               && cause.InnerException is { } inner)
        {
            cause = inner; // 껍데기 예외의 메시지는 "형식 이니셜라이저에서 예외"뿐이라 아무것도 알려 주지 않는다
        }

        string message = cause.Message.Split('\n')[0].Trim();
        return "와플 미터를 시작하지 못했습니다.\n\n"
               + $"단계: {stage}\n"
               + $"오류: {cause.GetType().Name}" + (message.Length > 0 ? $" — {message}" : string.Empty) + "\n"
               + (logPath is null ? "기록 파일을 남기지 못했습니다." : $"기록 파일: {logPath}");
    }
}
