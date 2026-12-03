using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// 계산기 딥링크의 <c>aa</c>(속성 피해 증폭). 시트의 순간값이 아니라 호출부가 넘긴 전투 평균을 싣고, 없으면 키를
/// 생략한다(웹 기본 0). <c>tt</c>(대상 속성 내성)는 싣지 않는다.
/// </summary>
public sealed class StatSheetAttributeAmplifyTests
{
    // 순간값 35% — 이게 링크로 새면 안 된다.
    private static PlayerStatSheet Sheet() => new(
        new Dictionary<int, int> { [PlayerStatIds.AttributeAmplifyAllPercent] = 3_500 },
        UpdatedAt: 0, FullSnapshotSeen: true);

    private static string[] Query(string url) => url[(url.IndexOf('?') + 1)..].Split('&');

    [Fact]
    public void The_battle_average_is_sent_rounded_to_one_decimal()
    {
        string url = StatSheetExport.BuildCalculatorUrl(Sheet(), attributeAmplifyAverage: 13.26);

        Assert.Contains("aa=13.3", Query(url));
    }

    [Fact]
    public void Without_an_average_the_key_is_omitted_even_if_the_sheet_has_a_value()
    {
        string url = StatSheetExport.BuildCalculatorUrl(Sheet());

        Assert.DoesNotContain(Query(url), q => q.StartsWith("aa="));
    }

    [Fact]
    public void An_average_that_rounds_to_zero_is_omitted()
    {
        string url = StatSheetExport.BuildCalculatorUrl(Sheet(), attributeAmplifyAverage: 0.04);

        Assert.DoesNotContain(Query(url), q => q.StartsWith("aa="));
    }

    [Fact]
    public void Target_attribute_resistance_is_never_sent()
    {
        string url = StatSheetExport.BuildCalculatorUrl(Sheet(), attributeAmplifyAverage: 20);

        Assert.DoesNotContain(Query(url), q => q.StartsWith("tt="));
    }

    [Fact]
    public void The_settings_list_shows_the_same_average_the_link_sends()
    {
        IReadOnlyList<StatSheetGroup> groups = StatSheetExport.Groups(Sheet(), attributeAmplifyAverage: 13.26);

        StatSheetRow row = Assert.Single(groups.SelectMany(g => g.Rows), r => r.Label.StartsWith("속성 피해 증폭"));
        Assert.Equal("13.3%", row.Value);
    }

    [Fact]
    public void Stat_188_is_named_and_read_as_a_percent()
    {
        Assert.Equal("모든 속성 증폭", PlayerStatIds.Label(PlayerStatIds.AttributeAmplifyAllPercent));
        Assert.True(PlayerStatIds.IsPercent(PlayerStatIds.AttributeAmplifyAllPercent));
    }
}
