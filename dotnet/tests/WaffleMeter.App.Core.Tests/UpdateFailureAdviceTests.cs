using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>업데이트 실패 원인 안내. 핵심은 판정 순서다 — 예외는 겹겹이 싸여 오므로, 바깥 껍질이 아니라 사슬 안의
/// 가장 구체적인 원인이 문구를 정해야 한다.</summary>
public sealed class UpdateFailureAdviceTests
{
    private sealed class ChecksumFailedException(string message) : Exception(message);

    private sealed class AcquireLockFailedException() : Exception("Failed to acquire exclusive lock file.");

    private sealed class NotInstalledException() : Exception("not installed");

    private static IOException Io(uint hresult, string message = "io") => new(message, unchecked((int)hresult));

    private static UpdateFailureKind Kind(Exception e) => UpdateFailureAdvice.Describe(e).Kind;

    [Fact]
    public void Github_refusals_are_explained_as_the_request_limit()
    {
        Assert.Equal(UpdateFailureKind.RateLimited, Kind(new HttpRequestException("403", null, HttpStatusCode.Forbidden)));
        Assert.Equal(UpdateFailureKind.RateLimited, Kind(new HttpRequestException("429", null, HttpStatusCode.TooManyRequests)));

        UpdateFailure f = UpdateFailureAdvice.Describe(new HttpRequestException("rate limit", null, HttpStatusCode.Forbidden));
        Assert.Contains("PC방", f.Cause);
        Assert.Contains("설치 파일", f.Action);
    }

    [Fact]
    public void Http_statuses_map_to_their_own_advice()
    {
        Assert.Equal(UpdateFailureKind.NotFound, Kind(new HttpRequestException("404", null, HttpStatusCode.NotFound)));
        Assert.Equal(UpdateFailureKind.ServerError, Kind(new HttpRequestException("502", null, HttpStatusCode.BadGateway)));
        Assert.Equal(UpdateFailureKind.ServerError, Kind(new HttpRequestException("400", null, HttpStatusCode.BadRequest)));
    }

    [Fact]
    public void A_dropped_connection_is_a_network_problem_even_when_wrapped_in_an_io_exception()
    {
        // 내려받는 도중 끊기면 IOException("Unable to read data from the transport connection") 안에 SocketException 이 온다.
        var dropped = new IOException("Unable to read data from the transport connection", new SocketException(10054));
        Assert.Equal(UpdateFailureKind.Network, Kind(dropped));
        Assert.Equal(UpdateFailureKind.Network, Kind(new HttpRequestException("No such host is known.", new SocketException(11001))));
    }

    [Fact]
    public void Timeouts_and_tls_failures_are_told_apart_from_a_plain_network_error()
    {
        Assert.Equal(UpdateFailureKind.Timeout, Kind(new TaskCanceledException("timeout", new TimeoutException())));
        Assert.Equal(UpdateFailureKind.Timeout, Kind(new TimeoutException()));
        Assert.Equal(UpdateFailureKind.SecureConnection,
            Kind(new HttpRequestException("The SSL connection could not be established", new AuthenticationException("cert"))));
    }

    [Fact]
    public void Local_problems_are_named_for_what_the_user_can_fix()
    {
        Assert.Equal(UpdateFailureKind.Permission, Kind(new UnauthorizedAccessException("Access to the path is denied.")));
        Assert.Equal(UpdateFailureKind.Permission, Kind(Io(0x80070005)));
        Assert.Equal(UpdateFailureKind.DiskFull, Kind(Io(0x80070070, "There is not enough space on the disk.")));
        Assert.Equal(UpdateFailureKind.FileInUse, Kind(Io(0x80070020, "being used by another process")));
        Assert.Equal(UpdateFailureKind.FileWrite, Kind(new IOException("something else")));
    }

    [Fact]
    public void Update_engine_failures_are_recognised_by_type_name_or_message()
    {
        Assert.Equal(UpdateFailureKind.Corrupted, Kind(new ChecksumFailedException("x")));
        Assert.Equal(UpdateFailureKind.Corrupted, Kind(new Exception("SHA256 doesn't match (a != b)")));
        Assert.Equal(UpdateFailureKind.Busy, Kind(new AcquireLockFailedException()));
        Assert.Equal(UpdateFailureKind.NotInstalled, Kind(new NotInstalledException()));
    }

    [Fact]
    public void The_most_specific_cause_in_the_chain_wins()
    {
        // 바깥은 일반 오류, 안쪽에 진짜 원인.
        var wrapped = new InvalidOperationException("update failed", new AggregateException(
            new HttpRequestException("403", null, HttpStatusCode.Forbidden)));
        Assert.Equal(UpdateFailureKind.RateLimited, Kind(wrapped));

        // 권한 문제는 같은 사슬의 네트워크 흔적보다 먼저다(조치가 전혀 다르다).
        var mixed = new AggregateException(new HttpRequestException("x"), new UnauthorizedAccessException("denied"));
        Assert.Equal(UpdateFailureKind.Permission, Kind(mixed));
    }

    [Fact]
    public void Anything_else_still_gets_a_usable_message_and_a_detail_line()
    {
        UpdateFailure f = UpdateFailureAdvice.Describe(new InvalidOperationException("weird\nsecond line"));
        Assert.Equal(UpdateFailureKind.Unknown, f.Kind);
        Assert.Equal("InvalidOperationException: weird", f.Detail);
        Assert.Contains("설치 파일", f.Action);
        Assert.Equal(f.Cause + " " + f.Action, f.Summary);

        Assert.Equal(UpdateFailureKind.Unknown, UpdateFailureAdvice.Describe(null).Kind);
        Assert.Equal("HttpRequestException(403): nope",
            UpdateFailureAdvice.Describe(new AggregateException(new HttpRequestException("nope", null, HttpStatusCode.Forbidden))).Detail);
    }

    [Fact]
    public void Every_kind_has_a_cause_and_an_action_in_korean()
    {
        Exception[] samples =
        [
            new HttpRequestException("x", null, HttpStatusCode.Forbidden),
            new HttpRequestException("x", null, HttpStatusCode.NotFound),
            new HttpRequestException("x", null, HttpStatusCode.InternalServerError),
            new HttpRequestException("x"),
            new TimeoutException(),
            new AuthenticationException(),
            new UnauthorizedAccessException(),
            Io(0x80070070),
            Io(0x80070020),
            new IOException("x"),
            new ChecksumFailedException("x"),
            new AcquireLockFailedException(),
            new NotInstalledException(),
            new Exception("x"),
        ];

        Assert.Equal(samples.Length, samples.Select(Kind).Distinct().Count());
        foreach (Exception sample in samples)
        {
            UpdateFailure f = UpdateFailureAdvice.Describe(sample);
            Assert.False(string.IsNullOrWhiteSpace(f.Cause));
            Assert.False(string.IsNullOrWhiteSpace(f.Action));
            Assert.Contains(f.Cause, c => c >= '가' && c <= '힣');
        }
    }
}
