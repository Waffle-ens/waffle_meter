using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class CaptureGuidanceTests
{
    private const long T0 = 1_000_000;

    private static CaptureGuideInput At(long afterMs, bool game = true, CaptureStage stage = CaptureStage.Running,
        long segments = 0, long lastPacketAfterMs = -1, bool recognized = false, bool select = false) =>
        new(game, stage, segments, lastPacketAfterMs < 0 ? 0 : T0 + lastPacketAfterMs, recognized, select, T0 + afterMs);

    [Fact]
    public void Nothing_is_said_until_the_game_has_been_up_for_thirty_seconds_without_a_packet()
    {
        var g = new CaptureGuidance();
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(0)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(29_000)));
        Assert.Equal(CaptureGuideKind.NoTraffic, g.Evaluate(At(30_000)));
        Assert.False(g.Receiving);
    }

    [Fact]
    public void Without_the_game_running_there_is_nothing_to_explain()
    {
        var g = new CaptureGuidance();
        g.Evaluate(At(0));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(60_000, game: false)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(61_000))); // 다시 켜면 처음부터 센다
        Assert.Equal(CaptureGuideKind.NoTraffic, g.Evaluate(At(91_000)));
    }

    [Fact]
    public void Other_traffic_without_the_game_points_at_a_different_cause()
    {
        var g = new CaptureGuidance();
        g.Evaluate(At(0, segments: 500)); // 게임을 켜기 전에 쌓인 조각은 근거가 아니다
        Assert.Equal(CaptureGuideKind.NoTraffic, g.Evaluate(At(30_000, segments: 500)));
        Assert.Equal(CaptureGuideKind.NoGameTraffic, g.Evaluate(At(33_000, segments: 501)));
    }

    [Fact]
    public void The_first_game_packet_ends_the_no_packet_notice()
    {
        var g = new CaptureGuidance();
        g.Evaluate(At(0));
        Assert.Equal(CaptureGuideKind.NoTraffic, g.Evaluate(At(40_000)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(43_000, lastPacketAfterMs: 42_000)));
        Assert.True(g.Receiving);
    }

    [Fact]
    public void A_stream_that_stopped_is_not_reported_as_blocked()
    {
        var g = new CaptureGuidance();
        g.Evaluate(At(0));
        g.Evaluate(At(5_000, lastPacketAfterMs: 5_000, recognized: true));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(600_000, lastPacketAfterMs: 5_000, recognized: true)));
        Assert.False(g.Receiving);
    }

    [Fact]
    public void The_wait_for_the_helper_does_not_count_and_its_failure_is_said_at_once()
    {
        var g = new CaptureGuidance();
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(0, stage: CaptureStage.Starting)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(60_000, stage: CaptureStage.Starting)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(61_000)));
        Assert.Equal(CaptureGuideKind.HelperFailed, g.Evaluate(At(62_000, stage: CaptureStage.Failed)));
    }

    [Fact]
    public void An_unknown_character_is_reported_after_twenty_seconds_and_ends_on_recognition()
    {
        var g = new CaptureGuidance();
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(0, lastPacketAfterMs: 0)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(19_000, lastPacketAfterMs: 19_000)));
        Assert.Equal(CaptureGuideKind.NotRecognized, g.Evaluate(At(20_000, lastPacketAfterMs: 20_000)));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(23_000, lastPacketAfterMs: 23_000, recognized: true)));
    }

    [Fact]
    public void Lingering_on_character_select_is_given_three_minutes()
    {
        var g = new CaptureGuidance();
        g.Evaluate(At(0, lastPacketAfterMs: 0, select: true));
        Assert.Equal(CaptureGuideKind.None, g.Evaluate(At(170_000, lastPacketAfterMs: 169_000, select: true)));
        Assert.Equal(CaptureGuideKind.NotRecognized, g.Evaluate(At(180_000, lastPacketAfterMs: 179_000, select: true)));
    }

    [Theory]
    [InlineData("windivert", "Npcap으로")]
    [InlineData("npcap", "WinDivert로")]
    public void The_advice_names_the_other_capture_backend(string backend, string other)
    {
        Assert.Contains(other, CaptureGuideText.For(CaptureGuideKind.NoTraffic, backend).Body);
        Assert.Contains(other, CaptureGuideText.For(CaptureGuideKind.NoGameTraffic, backend).Body);
    }

    [Fact]
    public void A_helper_failure_repeats_the_cause_the_app_already_worked_out()
    {
        Assert.Equal("차단됨", CaptureGuideText.For(CaptureGuideKind.HelperFailed, "windivert", "차단됨").Body);
        Assert.NotEmpty(CaptureGuideText.For(CaptureGuideKind.HelperFailed, "windivert").Body);
    }
}
