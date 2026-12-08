using System.Runtime.InteropServices;
using WaffleMeter.App.Core;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>상세창 「공격 가동률」 문구와 이미지 복사의 클립보드 재시도 규칙.</summary>
public sealed class AttackUptimeSummaryTests
{
    [Fact]
    public void Missing_uptime_reads_as_a_dash_not_zero_percent()
    {
        AttackUptimeSummary s = AttackUptimeSummary.From(null);

        Assert.False(s.HasValue);
        Assert.Equal("—", s.RateText);
        Assert.Null(s.Rate);
    }

    [Fact]
    public void Summary_lists_active_available_immune_and_longest_gap()
    {
        AttackUptime u = AttackUptime.Build(60_000, [0, 3_000, 30_000], [10_000, 20_000]);

        AttackUptimeSummary s = AttackUptimeSummary.From(u);

        Assert.True(s.HasValue);
        Assert.Equal("18.0%", s.RateText); // 9초 / 50초
        Assert.Equal("활동 9.0초 / 가능 50.0초 · 무적 10.0초 · 최장 공백 27.0초", s.DetailText);
    }

    [Fact]
    public void Immune_part_is_omitted_when_the_boss_was_never_immune()
    {
        AttackUptime u = AttackUptime.Build(10_000, [0], []);

        Assert.Equal("활동 3.0초 / 가능 10.0초 · 최장 공백 7.0초", AttackUptimeSummary.From(u).DetailText);
    }

    [Fact]
    public void A_fully_immune_battle_has_no_rate()
    {
        AttackUptime u = AttackUptime.Build(10_000, [], [0, 10_000]);

        Assert.False(AttackUptimeSummary.From(u).HasValue);
    }

    // ── 클립보드 재시도 ───────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task Clipboard_write_succeeds_after_transient_lock()
    {
        int calls = 0;
        var delays = new List<int>();

        bool ok = await ClipboardRetry.TryWriteAsync(
            () =>
            {
                if (++calls < 3) throw new COMException("CLIPBRD_E_CANT_OPEN", unchecked((int)0x800401D0));
            },
            delay: ms => { delays.Add(ms); return Task.CompletedTask; });

        Assert.True(ok);
        Assert.Equal(3, calls);
        Assert.Equal([85, 85], delays);
    }

    [Fact]
    public async Task Clipboard_write_gives_up_after_three_attempts()
    {
        int calls = 0;

        bool ok = await ClipboardRetry.TryWriteAsync(
            () => { calls++; throw new COMException("locked"); },
            delay: _ => Task.CompletedTask);

        Assert.False(ok);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Non_clipboard_errors_are_not_retried()
    {
        int calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => ClipboardRetry.TryWriteAsync(
            () => { calls++; throw new InvalidOperationException(); },
            delay: _ => Task.CompletedTask));

        Assert.Equal(1, calls);
    }
}
