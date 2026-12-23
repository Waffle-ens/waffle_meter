using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// 2026-12-23 '전후방 피해 증폭/내성'. 와이어 id 가 추정값인 동안은 "(확인 필요)"로 보여 주기만 하고 계산에는
/// 넣지 않는다.
/// </summary>
public sealed class StatSheetFrontBackTests
{
    private static PlayerStatSheet Sheet() => new(
        new Dictionary<int, int>
        {
            [PlayerStatIds.FrontDamageAmplifyPercent] = 500,
            [PlayerStatIds.BackDamageAmplifyPercent] = 700,
            [PlayerStatIds.FrontBackDamageAmplifyPercent] = 1_250,
            [PlayerStatIds.FrontBackDamageResistPercent] = 330,
        },
        UpdatedAt: 0, FullSnapshotSeen: true);

    [Fact]
    public void The_combined_rows_are_added_and_the_directional_rows_stay()
    {
        Dictionary<string, string> rows = StatSheetExport.Groups(Sheet())
            .SelectMany(g => g.Rows).ToDictionary(r => r.Label, r => r.Value);

        Assert.Equal("5%", rows["전방 피해 증폭"]);
        Assert.Equal("7%", rows["후방 피해 증폭"]);
        Assert.Equal("12.5%", rows[PlayerStatIds.Label(PlayerStatIds.FrontBackDamageAmplifyPercent)!]);
        Assert.Equal("3.3%", rows[PlayerStatIds.Label(PlayerStatIds.FrontBackDamageResistPercent)!]);
    }

    [Fact]
    public void An_unconfirmed_id_is_marked_and_left_out_of_every_calculation()
    {
        // 라이브 대조로 id 를 확정하면 FrontBackIdsConfirmed 와 함께 이 테스트를 합산 기대값으로 바꾼다.
        Assert.False(PlayerStatIds.FrontBackIdsConfirmed);
        Assert.EndsWith("(확인 필요)", PlayerStatIds.Label(PlayerStatIds.FrontBackDamageAmplifyPercent));
        Assert.EndsWith("(확인 필요)", PlayerStatIds.Label(PlayerStatIds.FrontBackDamageResistPercent));

        string[] query = StatSheetExport.BuildCalculatorUrl(Sheet()).Split('?')[1].Split('&');
        Assert.Contains("da=7", query);
        Assert.Contains("di=b", query);
        Assert.Equal(5.0, Sheet().GainBaseline().FrontAmpPercent, 9);
    }

    [Theory]
    [InlineData(5.0, 12.5, 17.5)]
    [InlineData(5.0, null, 5.0)]
    [InlineData(null, 12.5, 12.5)]
    [InlineData(null, null, null)]
    public void Directional_and_combined_amplify_add_up(double? directional, double? combined, double? expected) =>
        Assert.Equal(expected, PlayerStatSheet.SumDirectional(directional, combined));
}
