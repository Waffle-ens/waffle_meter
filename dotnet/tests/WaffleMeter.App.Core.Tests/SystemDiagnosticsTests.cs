using WaffleMeter.App.Core;
using WaffleMeter.Services;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class SystemDiagnosticsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 14, 3, 0, TimeSpan.FromHours(9));
    private readonly string _dir = Directory.CreateTempSubdirectory("wm_diag").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private PropertyHandler Props() => new(_dir);

    // ── 주기 확인과 알림 ──

    [Fact]
    public void The_hourly_check_waits_for_combat_to_end()
    {
        var r = new UpdateReminder();
        r.OnCheckStarted(1000);
        Assert.False(r.IsCheckDue(1000 + UpdateReminder.IntervalMs - 1, inCombat: false));
        Assert.False(r.IsCheckDue(1000 + UpdateReminder.IntervalMs, inCombat: true));
        Assert.True(r.IsCheckDue(1000 + UpdateReminder.IntervalMs, inCombat: false));
    }

    [Fact]
    public void A_ready_update_is_announced_once_per_version_and_never_in_combat()
    {
        var r = new UpdateReminder();
        Assert.Null(r.TakeAnnouncement(false));
        r.OnReady("3.7.0");
        Assert.Null(r.TakeAnnouncement(inCombat: true));
        Assert.Equal("3.7.0", r.TakeAnnouncement(false));
        r.OnReady("3.7.0");
        Assert.Null(r.TakeAnnouncement(false));
        r.OnReady("3.7.1");
        Assert.Equal("3.7.1", r.TakeAnnouncement(false));
    }

    // ── 실패 기록 ──

    [Fact]
    public void Every_failure_kind_has_its_own_code()
    {
        string[] codes = Enum.GetValues<UpdateFailureKind>().Select(UpdateFailureAdvice.CodeOf).ToArray();
        Assert.Equal(codes.Length, codes.Distinct().Count());
        Assert.Equal("디스크·권한", UpdateFailureAdvice.GroupLabel(UpdateFailureKind.DiskFull));
        Assert.Equal("파일 손상", UpdateFailureAdvice.GroupLabel(UpdateFailureKind.Corrupted));
    }

    [Fact]
    public void The_last_failure_survives_a_restart_until_the_version_changes()
    {
        new UpdateFailureRecord(Now, "3.6.3", UpdateFailureKind.RateLimited, "Http(403): a|b\r\nc").Save(Props());

        UpdateFailureRecord loaded = Assert.IsType<UpdateFailureRecord>(UpdateFailureRecord.Load(Props(), "3.6.3"));
        Assert.Equal(Now, loaded.At);
        Assert.Equal("Http(403): a|b c", loaded.Detail);
        Assert.Contains("네트워크 N3", loaded.Summary);
        Assert.Null(UpdateFailureRecord.Load(Props(), "3.7.0"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("x|3.6.3|Network|d")]
    [InlineData("1|3.6.3|999|d")]
    [InlineData("9999999999999999999|3.6.3|Network|d")]
    [InlineData("999999999999999999|3.6.3|Network|d")]
    public void A_broken_record_is_ignored(string stored)
    {
        PropertyHandler props = Props();
        props.SetProperty("update.lastFailure", stored);
        Assert.Null(UpdateFailureRecord.Load(props, "3.6.3"));
    }

    [Theory]
    [InlineData("3.6.3", true)]
    [InlineData("3.7.0", false)]
    [InlineData("3.10.0", false)]
    public void An_update_that_did_not_take_is_found_on_the_next_start(string running, bool failed)
    {
        UpdateFailureRecord.MarkApplying(Props(), "3.7.0");
        UpdateFailureRecord.CheckApplied(Props(), running, Now);
        Assert.Equal(failed ? UpdateFailureKind.ApplyFailed : null, UpdateFailureRecord.Load(Props(), running)?.Kind);

        PropertyHandler props = Props();
        props.RemoveProperty("update.lastFailure");
        UpdateFailureRecord.CheckApplied(props, "3.6.3", Now); // 한 번 맞춰 봤으면 끝이다
        Assert.Null(UpdateFailureRecord.Load(props, "3.6.3"));
    }

    // ── 진단 글 ──

    [Theory]
    [InlineData(@"C:\Users\Kim\AppData\x.log", @"%USERPROFILE%\AppData\x.log")]
    [InlineData("c:/users/kim/AppData", "%USERPROFILE%/AppData")]
    [InlineData(@"C:\\Users\\Kim\\AppData", @"%USERPROFILE%\\AppData")]
    [InlineData(@"at 'C:\Users\Kim'", "at '%USERPROFILE%'")]
    [InlineData(@"C:\Users\Kim Minsu\a", @"%USERPROFILE%\a")] // 이 PC 의 다른 계정
    [InlineData(@"C:\Users\KIM~1\a", @"%USERPROFILE%\a")]
    [InlineData(@"D:\games\Kim", @"D:\games\Kim")]
    public void User_folder_names_are_masked(string text, string expected) =>
        Assert.Equal(expected, DiagnosticReport.MaskUserPath(text, @"C:\Users\Kim"));

    [Fact]
    public void A_profile_outside_the_usual_place_is_masked_too()
    {
        Assert.Equal(@"%USERPROFILE%\a", DiagnosticReport.MaskUserPath(@"E:\Home\Kim\a", @"E:\Home\Kim\"));
        Assert.Equal(@"E:\Home\Kimchi\a", DiagnosticReport.MaskUserPath(@"E:\Home\Kimchi\a", @"E:\Home\Kim"));
    }

    [Fact]
    public void The_report_lists_what_is_known_and_masks_the_whole_text()
    {
        var info = new DiagnosticInfo("3.6.3", "Windows 11", "npcap", "실패", "실행 중", "최신",
            new UpdateFailureRecord(Now, "3.6.3", UpdateFailureKind.Permission, @"IOException: C:\Users\Kim\x"),
            LastCrash: @"예외 at C:\Users\Kim\y");
        string text = DiagnosticReport.Build(info, Now, @"C:\Users\Kim");

        Assert.Contains("버전: v3.6.3", text);
        Assert.Contains("캡처 방식: npcap", text);
        Assert.Contains("디스크·권한 D1", text);
        Assert.DoesNotContain("Kim", text);
        Assert.DoesNotContain("마지막 캡처 오류", text); // 없는 항목은 줄째 뺀다
    }

    [Fact]
    public void Only_the_last_crash_is_taken_and_a_long_one_is_cut()
    {
        Assert.Null(DiagnosticReport.LastLogEntry("  "));
        Assert.Equal("2\nB", DiagnosticReport.LastLogEntry("1\r\nA\r\n\r\n2\r\nB\r\n\r\n"));
        Assert.Equal(1501, DiagnosticReport.LastLogEntry(new string('x', 9000))!.Length);
    }

    [Fact]
    public void A_startup_failure_names_the_stage_the_real_error_and_the_log()
    {
        var ex = new TypeInitializationException("T", new FileNotFoundException("missing.json\nmore"));
        string text = StartupFailure.Describe("설정 읽기", ex, @"C:\x\crash.log");
        Assert.Contains("단계: 설정 읽기", text);
        Assert.Contains("FileNotFoundException — missing.json\n", text);
        Assert.Contains(@"C:\x\crash.log", text);
        Assert.Contains("남기지 못했습니다", StartupFailure.Describe("s", ex, null));
    }
}
