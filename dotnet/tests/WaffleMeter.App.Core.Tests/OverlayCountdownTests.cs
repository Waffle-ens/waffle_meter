using WaffleMeter.App.Core;
using WaffleMeter.Services;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class OverlayCountdownTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wm_vol").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(-5, "0s")]
    [InlineData(1, "1s")]
    [InlineData(999, "1s")]
    [InlineData(1000, "1s")]
    [InlineData(1001, "2s")]
    [InlineData(59_000, "59s")]
    [InlineData(59_001, "1:00")]
    [InlineData(125_000, "2:05")]
    public void Remaining_time_is_rounded_up(long ms, string expected) =>
        Assert.Equal(expected, OverlayCountdown.Text(ms, "s"));

    // ── 음량 분리 ──

    private MeterSettings Load() => new(new PropertyHandler(_dir));

    [Fact]
    public void The_old_single_volume_carries_over_to_the_voice_once()
    {
        new PropertyHandler(_dir).SetProperty("alarms.volume", "0.2");
        MeterSettings first = Load();
        Assert.Equal(0.2, first.AlarmVolume);
        Assert.Equal(0.2, first.TtsVolume);

        first.AlarmVolume = 0.9; // 그 뒤로는 서로 따로 논다
        Assert.Equal(0.2, Load().TtsVolume);
    }

    [Fact]
    public void A_later_sound_change_never_leaks_into_an_untouched_voice_volume()
    {
        MeterSettings fresh = Load();
        Assert.Equal(0.5, fresh.TtsVolume);
        fresh.AlarmVolume = 0.1;
        Assert.Equal(0.5, Load().TtsVolume);
    }
}
