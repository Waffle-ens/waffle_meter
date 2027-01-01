using Xunit;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Core.Tests;

public class SettingsPagesTests
{
    [Fact]
    public void Keys_are_unique_and_groups_are_contiguous()
    {
        Assert.Equal(17, SettingsPages.All.Count);
        Assert.Equal(SettingsPages.All.Count, SettingsPages.All.Select(p => p.Key).Distinct().Count());
        // 탐색은 묶음별로 나눠 그린다. 같은 묶음이 떨어져 있으면 목록 순서와 화면 순서가 달라진다.
        string[] runs = SettingsPages.All.Select(p => p.Group).Where((g, i) => i == 0 || g != SettingsPages.All[i - 1].Group).ToArray();
        Assert.Equal([SettingsPages.Meter, SettingsPages.Overlay, SettingsPages.Alert, SettingsPages.Me, SettingsPages.App], runs);
    }

    /// <summary>예전 버전이 저장해 둔 탭 이름으로도 그 내용이 있는 쪽이 열려야 한다.</summary>
    [Theory]
    [InlineData("display"), InlineData("theme"), InlineData("window"), InlineData("buffs"), InlineData("cooldown"), InlineData("memo"), InlineData("assist")]
    [InlineData("alarms"), InlineData("battle"), InlineData("hotkeys"), InlineData("stats"), InlineData("mystats"), InlineData("gameopt"), InlineData("advanced")]
    public void Every_old_tab_key_still_opens(string key) => Assert.Equal(key, SettingsPages.Find(key).Key);

    [Theory]
    [InlineData(null), InlineData(""), InlineData("no-such-page"), InlineData("DISPLAY")]
    public void Unknown_keys_fall_back_to_the_first_page(string? key) => Assert.Equal("display", SettingsPages.Find(key).Key);
}

public class SettingsWindowSizeTests
{
    private static readonly (double, double) Min = (640, 440);
    private static readonly (double, double) Work = (1920, 1040);

    [Fact]
    public void Nothing_saved_opens_at_the_default() => Assert.Equal((1200d, 900d), SettingsWindowSize.Resolve(null, Min, Work));

    [Fact]
    public void The_size_of_the_old_window_is_left_behind()
    {
        Assert.NotEqual("settingsWidth", SettingsWindowSize.WidthKey);
        Assert.NotEqual("settingsHeight", SettingsWindowSize.HeightKey);
    }

    [Theory]
    [InlineData(760, 560), InlineData(1200, 800), InlineData(640, 440), InlineData(2400, 1400)]
    public void A_size_the_user_chose_is_kept(double w, double h) => Assert.Equal((w, h), SettingsWindowSize.Resolve((w, h), Min, Work));

    [Theory]
    [InlineData(300, 800), InlineData(900, 100), InlineData(double.NaN, 800)]
    public void A_broken_size_is_ignored(double w, double h) => Assert.Equal((1200d, 900d), SettingsWindowSize.Resolve((w, h), Min, Work));

    [Fact]
    public void The_default_shrinks_to_a_small_monitor_but_not_below_the_minimum()
    {
        Assert.Equal((1093d, 574d), SettingsWindowSize.Resolve(null, Min, (1093, 574)));
        Assert.Equal((640d, 440d), SettingsWindowSize.Resolve(null, Min, (500, 400)));
    }
}
