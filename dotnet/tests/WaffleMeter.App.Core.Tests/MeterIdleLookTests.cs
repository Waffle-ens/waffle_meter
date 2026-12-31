using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class MeterIdleLookTests
{
    private const long T0 = 1_000_000;

    [Fact]
    public void Dims_only_after_the_delay_and_wakes_at_once()
    {
        var look = new MeterIdleLook(T0);
        Assert.False(look.IsDimmed(true, 5, awake: false, T0 + 100_000)); // 켠 순간부터 센다
        Assert.False(look.IsDimmed(true, 5, awake: false, T0 + 104_999));
        Assert.True(look.IsDimmed(true, 5, awake: false, T0 + 105_000));
        Assert.False(look.IsDimmed(true, 5, awake: true, T0 + 105_100));
        Assert.False(look.IsDimmed(true, 5, awake: false, T0 + 110_099));
        Assert.True(look.IsDimmed(true, 5, awake: false, T0 + 110_100));
    }

    [Fact]
    public void Off_is_never_dimmed()
    {
        var look = new MeterIdleLook(T0);
        Assert.False(look.IsDimmed(false, 5, awake: false, T0 + 1_000_000));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)] // 잠긴 미터 — 누를 수 없는 버튼은 안 나온다
    [InlineData(false, false, false, false)]
    public void Header_buttons(bool always, bool hovered, bool clickThrough, bool expected) =>
        Assert.Equal(expected, MeterIdleLook.ShowButtons(always, hovered, clickThrough));
}
