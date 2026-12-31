using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class ApplicantNameRowTests
{
    [Theory]
    [InlineData(300, 60, 130, false)]
    [InlineData(292, 60, 130, false)]
    [InlineData(291, 60, 130, true)]
    [InlineData(200, 60, 130, true)]
    [InlineData(100, 60, 0, false)] // 칩이 없으면 내릴 것도 없다
    public void The_tier_moves_down_only_when_the_name_would_be_cut(double width, double name, double tier, bool below) =>
        Assert.Equal(below, ApplicantNameRow.TierBelow(width, icon: 32, name, tier, power: 70));
}
