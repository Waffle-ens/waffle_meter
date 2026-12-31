using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class SettingsSearchTests
{
    private static readonly SettingsSearchEntry[] Entries =
    [
        new("display", "미터 화면", "표시 설정", "행 요약 카드", "미터 행에 마우스를 올리면 DPS를 요약해 보여줍니다.", ["rowHoverSummary"]),
        new("display", "미터 화면", "표시 설정", "투명도 — 80%", "미터 배경의 투명도입니다.", ["meterOpacity"]),
        new("display", "미터 화면", "성능", "저사양 모드", "효과를 줄입니다.", ["lowSpecMode"]),
        new("window", "창 동작", "표시 조건", "작업표시줄 / Alt+Tab 모드", "", ["taskbarMode"]),
        new("memo", "메모", "메모 오버레이", "투명도 — 90%", "메모 배경입니다.", ["memo.opacity"]),
        new("battle", "전투 집계", "허수아비 테스트", "허수아비 DPS 초기화", "측정 중인 값을 지웁니다.", []),
    ];

    private static string[] Titles(string query) =>
        SettingsSearch.Find(Entries, query).Select(e => $"{e.Tab}:{e.Title}").ToArray();

    [Theory]
    [InlineData("투명")]
    [InlineData("ㅌㅁㄷ")]
    [InlineData("투ㅁ")] // 치는 중
    [InlineData("투며")] // 받침 전
    [InlineData("  투 명 도 ")]
    public void Finds_a_title_however_far_the_typing_got(string query) =>
        Assert.Equal(["display:투명도 — 80%", "memo:투명도 — 90%"], Titles(query));

    [Fact]
    public void Every_word_has_to_match_and_the_place_counts()
    {
        Assert.Equal(["memo:투명도 — 90%"], Titles("메모 투명"));
        Assert.Empty(Titles("메모 허수아비"));
    }

    [Fact]
    public void Title_hits_come_before_synonyms_and_descriptions()
    {
        // '효과를 줄입니다' 설명보다 제목이 먼저다.
        Assert.Equal("battle:허수아비 DPS 초기화", Titles("dps")[0]);
        Assert.Contains("display:행 요약 카드", Titles("dps"));
    }

    [Theory]
    [InlineData("렉", "display:저사양 모드")]
    [InlineData("alt tab", "window:작업표시줄 / Alt+Tab 모드")]
    [InlineData("ALTTAB", "window:작업표시줄 / Alt+Tab 모드")]
    [InlineData("디스코드", "window:작업표시줄 / Alt+Tab 모드")]
    public void Words_people_use_find_the_row(string query, string expected) => Assert.Equal([expected], Titles(query));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("—")]
    [InlineData("없는말")]
    [InlineData(null)]
    public void Nothing_to_find_finds_nothing(string? query) => Assert.Empty(SettingsSearch.Find(Entries, query));

    [Fact]
    public void Initials_do_not_match_inside_long_descriptions() =>
        Assert.DoesNotContain("display:행 요약 카드", Titles("ㅁㅇㅅ")); // "마우스"

    [Fact]
    public void Synonyms_belong_to_real_settings() =>
        Assert.Empty(SettingsSearch.Synonyms.Keys.Where(k => !SettingsKeyCatalog.IsKnown(k) && k is not ("captureBackend" or "vrrCompatMode")));
}
