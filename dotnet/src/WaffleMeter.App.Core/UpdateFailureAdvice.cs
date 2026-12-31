using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Authentication;

namespace WaffleMeter.App.Core;

/// <summary>업데이트가 실패한 원인의 갈래.</summary>
public enum UpdateFailureKind
{
    Unknown = 0,
    Network,
    Timeout,
    RateLimited,
    NotFound,
    ServerError,
    SecureConnection,
    Permission,
    DiskFull,
    FileInUse,
    FileWrite,
    Corrupted,
    Busy,
    NotInstalled,

    /// <summary>내려받기는 끝났는데 재시작 뒤에도 옛 버전이다(<see cref="UpdateFailureRecord.CheckApplied"/>).</summary>
    ApplyFailed,
}

/// <summary>업데이트 실패 한 건을 사용자에게 설명하는 문구.</summary>
/// <param name="Cause">무슨 일이 있었나 — 한 문장.</param>
/// <param name="Action">그래서 무엇을 하면 되나 — 한 문장.</param>
/// <param name="Detail">제보용 원문 요약(예외 종류와 메시지 첫 줄). 화면에는 작게, 로그에는 그대로.</param>
public sealed record UpdateFailure(UpdateFailureKind Kind, string Cause, string Action, string Detail)
{
    /// <summary>원인과 조치를 한 줄로.</summary>
    public string Summary => Cause + " " + Action;

    /// <summary>제보에 적을 짧은 분류 코드.</summary>
    public string Code => UpdateFailureAdvice.CodeOf(Kind);
}

/// <summary>
/// 업데이트 실패 예외를 사람이 읽을 수 있는 원인과 조치로 옮긴다. 순수 함수 — WPF·Velopack 참조 없이 예외의 종류,
/// HTTP 상태, Win32 오류 코드만 본다(Velopack 예외는 형식 이름으로 가린다. 그 어셈블리를 App.Core 가 참조할 이유가
/// 이것 하나뿐이라 끌어오지 않는다).
///
/// <para><b>왜 필요한가.</b> 종전에는 실패하면 미터 상태줄에 예외 메시지 원문(대개 영어)이 한 줄 뜨고 끝이었다.
/// "업데이트가 안 돼요" 제보의 원인은 몇 갈래로 정해져 있는데 — PC방·공유 회선의 GitHub 요청 한도, 백신이 설치
/// 폴더를 막음, 디스크 부족, 방화벽 — 원문만으로는 사용자가 무엇을 해야 할지 알 수 없었다.</para>
///
/// <para><b>판정 순서가 곧 규칙이다.</b> 예외는 겹겹이 싸여 온다(HttpRequestException ⊃ IOException ⊃
/// SocketException 처럼). 그래서 사슬 전체를 펴 놓고 <b>구체적인 원인부터</b> 찾는다 — 바깥 껍질의 종류만 보면
/// 네트워크 끊김이 "파일을 저장하지 못했습니다"로 나간다.</para>
/// </summary>
public static class UpdateFailureAdvice
{
    private const int ErrorAccessDenied = unchecked((int)0x80070005);
    private const int ErrorSharingViolation = unchecked((int)0x80070020);
    private const int ErrorLockViolation = unchecked((int)0x80070021);
    private const int ErrorHandleDiskFull = unchecked((int)0x80070027);
    private const int ErrorDiskFull = unchecked((int)0x80070070);

    private const string ManualInstall = "최신 설치 파일을 직접 받아 설치해 주세요.";

    /// <summary>분류 코드 — N 네트워크, D 디스크·권한, V 무결성, X 그 밖. 제보에 남는 값이라 <b>번호를 다시 쓰지 않는다</b>.</summary>
    public static string CodeOf(UpdateFailureKind kind) => kind switch
    {
        UpdateFailureKind.Network => "N1",
        UpdateFailureKind.Timeout => "N2",
        UpdateFailureKind.RateLimited => "N3",
        UpdateFailureKind.NotFound => "N4",
        UpdateFailureKind.ServerError => "N5",
        UpdateFailureKind.SecureConnection => "N6",
        UpdateFailureKind.Permission => "D1",
        UpdateFailureKind.DiskFull => "D2",
        UpdateFailureKind.FileInUse => "D3",
        UpdateFailureKind.FileWrite => "D4",
        UpdateFailureKind.Corrupted => "V1",
        UpdateFailureKind.Busy => "X1",
        UpdateFailureKind.NotInstalled => "X2",
        UpdateFailureKind.ApplyFailed => "X3",
        _ => "X0",
    };

    public static string GroupLabel(UpdateFailureKind kind) => CodeOf(kind)[0] switch
    {
        'N' => "네트워크",
        'D' => "디스크·권한",
        'V' => "파일 손상",
        _ => kind == UpdateFailureKind.ApplyFailed ? "설치" : "기타",
    };

    public static UpdateFailure Describe(Exception? exception)
    {
        List<Exception> chain = Flatten(exception);
        string detail = DetailOf(chain);

        UpdateFailure Make(UpdateFailureKind kind, string cause, string action) => new(kind, cause, action, detail);

        if (chain.Count == 0)
        {
            return Make(UpdateFailureKind.Unknown, "알 수 없는 오류로 업데이트하지 못했습니다.",
                "다시 시도해도 같으면 " + ManualInstall);
        }

        // ── 업데이트 엔진이 직접 말해 준 원인 ──
        if (HasTypeNamed(chain, "ChecksumFailedException")
            || chain.Any(e => e is InvalidDataException)
            || MessageContains(chain, "SHA256 doesn't match", "SHA1 doesn't match", "Checksum failed"))
        {
            return Make(UpdateFailureKind.Corrupted, "내려받은 업데이트 파일이 손상되었습니다.",
                "'업데이트 확인'을 다시 눌러 주세요. 반복되면 보안 프로그램이 다운로드를 건드리는지 확인해 주세요.");
        }

        if (HasTypeNamed(chain, "AcquireLockFailedException"))
        {
            return Make(UpdateFailureKind.Busy, "다른 업데이트 작업이 아직 진행 중입니다.",
                "잠시 뒤 다시 시도하거나 미터를 다시 실행해 주세요.");
        }

        if (HasTypeNamed(chain, "NotInstalledException"))
        {
            return Make(UpdateFailureKind.NotInstalled, "설치해서 쓰는 실행본이 아니라 자동 업데이트를 쓸 수 없습니다.",
                ManualInstall);
        }

        // ── 이 PC 쪽 문제: 권한·디스크·파일 잠금 ──
        if (chain.Any(e => e is UnauthorizedAccessException or SecurityException || e.HResult == ErrorAccessDenied))
        {
            return Make(UpdateFailureKind.Permission, "설치 폴더에 쓸 수 없습니다(권한 부족 또는 보안 프로그램 차단).",
                "보안 프로그램의 검사 예외에 와플 미터를 추가하거나, " + ManualInstall);
        }

        if (chain.Any(e => e.HResult is ErrorDiskFull or ErrorHandleDiskFull))
        {
            return Make(UpdateFailureKind.DiskFull, "디스크 공간이 부족해 업데이트를 저장하지 못했습니다.",
                "드라이브에 여유 공간을 확보한 뒤 다시 시도해 주세요.");
        }

        if (chain.Any(e => e.HResult is ErrorSharingViolation or ErrorLockViolation))
        {
            return Make(UpdateFailureKind.FileInUse, "업데이트 파일을 다른 프로그램이 사용하고 있습니다.",
                "보안 프로그램 검사가 끝난 뒤 다시 시도하거나 PC를 다시 시작해 주세요.");
        }

        // ── 연결 문제. 보안 연결 실패는 일반 네트워크 오류보다 먼저 본다(같은 사슬에 함께 온다). ──
        if (chain.Any(e => e is AuthenticationException))
        {
            return Make(UpdateFailureKind.SecureConnection, "보안 연결(TLS)을 맺지 못했습니다.",
                "PC의 날짜·시간이 맞는지, 보안 프로그램이나 프록시가 연결을 가로채고 있지 않은지 확인해 주세요.");
        }

        HttpStatusCode? status = chain.OfType<HttpRequestException>().Select(e => e.StatusCode).FirstOrDefault(s => s != null);
        if (status is { } code)
        {
            int n = (int)code;
            if (n is 403 or 429)
            {
                return Make(UpdateFailureKind.RateLimited,
                    "GitHub가 요청을 거부했습니다. PC방·공유 회선에서는 요청 한도를 넘겨 자주 생깁니다.",
                    "한 시간쯤 뒤 다시 시도하거나 " + ManualInstall);
            }

            if (n == 404)
            {
                return Make(UpdateFailureKind.NotFound, "업데이트 파일을 찾지 못했습니다. 새 버전 배포가 진행 중일 수 있습니다.",
                    "몇 분 뒤 다시 시도해 주세요.");
            }

            // 그 밖의 상태도 "연결은 됐는데 답이 이상하다"이다 — 아래 네트워크 문구("연결하지 못했습니다")로 흘리지 않는다.
            return Make(UpdateFailureKind.ServerError,
                n >= 500 ? "GitHub 서버가 응답하지 못했습니다." : $"GitHub가 예상하지 못한 응답({n})을 보냈습니다.",
                "잠시 뒤 다시 시도해 주세요.");
        }

        if (chain.Any(e => e is TimeoutException or OperationCanceledException))
        {
            return Make(UpdateFailureKind.Timeout, "응답이 너무 늦어 업데이트를 중단했습니다.",
                "네트워크 상태를 확인하고 다시 시도해 주세요.");
        }

        if (chain.Any(e => e is SocketException or HttpRequestException or WebException))
        {
            return Make(UpdateFailureKind.Network, "GitHub에 연결하지 못했습니다.",
                "인터넷 연결을 확인해 주세요. 회사·PC방 방화벽이 github.com 을 막고 있을 수도 있습니다.");
        }

        if (chain.Any(e => e is IOException))
        {
            return Make(UpdateFailureKind.FileWrite, "업데이트 파일을 저장하지 못했습니다.",
                "디스크 여유 공간과 보안 프로그램의 차단 여부를 확인해 주세요.");
        }

        return Make(UpdateFailureKind.Unknown, "알 수 없는 오류로 업데이트하지 못했습니다.",
            "다시 시도해도 같으면 " + ManualInstall);
    }

    /// <summary>예외 사슬을 바깥에서 안쪽 순으로 편다(AggregateException 은 가지를 전부). 순환·과도한 깊이는 끊는다.</summary>
    private static List<Exception> Flatten(Exception? root)
    {
        var chain = new List<Exception>();
        var pending = new Stack<Exception>();
        if (root != null)
        {
            pending.Push(root);
        }

        while (pending.Count > 0 && chain.Count < 32)
        {
            Exception e = pending.Pop();
            if (chain.Contains(e))
            {
                continue;
            }

            chain.Add(e);
            if (e is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions.Reverse())
                {
                    pending.Push(inner);
                }
            }
            else if (e.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }

        return chain;
    }

    private static bool HasTypeNamed(List<Exception> chain, string typeName) =>
        chain.Any(e => string.Equals(e.GetType().Name, typeName, StringComparison.Ordinal));

    private static bool MessageContains(List<Exception> chain, params string[] needles) =>
        chain.Any(e => needles.Any(n => (e.Message ?? string.Empty).Contains(n, StringComparison.OrdinalIgnoreCase)));

    /// <summary>"HttpRequestException(403): Response status code does not indicate success" — 가장 바깥 예외의 종류,
    /// 있으면 HTTP 상태, 메시지 첫 줄(최대 160자). AggregateException 껍질은 건너뛴다.</summary>
    private static string DetailOf(List<Exception> chain)
    {
        Exception? outer = chain.FirstOrDefault(e => e is not AggregateException) ?? chain.FirstOrDefault();
        if (outer is null)
        {
            return string.Empty;
        }

        string message = (outer.Message ?? string.Empty).Split('\n')[0].Trim();
        if (message.Length > 160)
        {
            message = message[..160];
        }

        int? status = chain.OfType<HttpRequestException>().Select(e => (int?)e.StatusCode).FirstOrDefault(s => s != null);
        string name = outer.GetType().Name + (status is { } s ? $"({s})" : string.Empty);
        return message.Length > 0 ? $"{name}: {message}" : name;
    }
}
