using WaffleMeter.App.Core;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class DetailRosterTests
{
    private static DpsReport Report(params (int Uid, string? Name, double Amount)[] people) => new()
    {
        Contributors = people.Select(p => new User(p.Uid, p.Name, 1001, JobClass.RANGER, isExecutor: p.Uid == 1)).ToList(),
        Information = people.ToDictionary(p => p.Uid, p => new DpsInformation(p.Amount, p.Amount / 10, p.Amount / 10, p.Amount / 10)),
    };

    private static ShownPlayer Row(int uid, string? name, bool self = false) => new(uid, name, JobClass.RANGER, self);

    private static int[] Uids(IEnumerable<DetailMember> members) => members.Select(m => m.Uid).ToArray();

    [Fact]
    public void Follows_the_meter_rows_by_damage()
    {
        DpsReport r = Report((1, "가", 100), (2, "나", 300), (3, "다", 200), (9, "구경꾼", 50));

        // 9는 피해를 냈지만 미터에 없다. 7은 미터에 있지만 이 전투에 없다.
        Assert.Equal([2, 3, 1], Uids(DetailRoster.Build(
            r, [Row(1, "가", true), Row(2, "나"), Row(3, "다"), Row(7, "대기")], 1, NameDisplay.All)));
    }

    [Fact]
    public void The_person_being_viewed_stays_even_off_the_meter()
    {
        DpsReport r = Report((1, "가", 100), (2, null, 300));

        IReadOnlyList<DetailMember> m = DetailRoster.Build(r, [Row(1, "가", true)], 2, NameDisplay.All);

        Assert.Equal([2, 1], Uids(m));
        Assert.Equal("플레이어 2", m[0].Name);
    }

    [Theory]
    [InlineData(NameDisplay.All, 1, "가나다")]
    [InlineData(NameDisplay.All, 2, "라마바")]
    [InlineData(NameDisplay.MeOnly, 1, "가나다")]
    [InlineData(NameDisplay.MeOnly, 2, "라***")]
    [InlineData(NameDisplay.Hidden, 1, "가***")]
    [InlineData(NameDisplay.Hidden, 3, "복***")] // 리포트에는 이름이 없고 미터만 안다
    [InlineData(NameDisplay.Hidden, 4, "처***")] // 창을 열 때의 이름만 남았다
    public void The_title_hides_names_like_the_tabs(NameDisplay mode, int uid, string expected)
    {
        DpsReport r = Report((1, "가나다", 100), (2, "라마바", 300), (3, null, 200), (4, null, 50));
        IReadOnlyList<DetailMember> m = DetailRoster.Build(
            r, [Row(1, "가나다", true), Row(2, "라마바"), Row(3, "복구됨"), Row(4, null)], uid, mode);

        Assert.Equal(expected, DetailRoster.TitleName(r, uid, m, uid == 4 ? "처음이름" : null, mode));
        Assert.Equal("플레이어 4", DetailRoster.TitleName(r, 4, m, "4", mode));
    }

    [Fact]
    public void Without_meter_rows_named_contributors_stand_in()
    {
        DpsReport r = Report((1, "가", 100), (2, null, 300), (3, "다", 200));

        Assert.Equal([3, 1], Uids(DetailRoster.Build(r, [], 1, NameDisplay.All)));
        Assert.Equal([3, 1], Uids(DetailRoster.Build(r, [Row(77, "다른 전투")], 1, NameDisplay.All)));
    }

    [Fact]
    public void Crowds_are_cut_to_ten_but_never_drop_me_or_the_viewed_one()
    {
        DpsReport r = Report(Enumerable.Range(1, 30).Select(i => (i, (string?)$"이름{i}", i * 10.0)).ToArray());
        ShownPlayer[] rows = Enumerable.Range(1, 30).Select(i => Row(i, $"이름{i}", self: i == 1)).ToArray();

        int[] uids = Uids(DetailRoster.Build(r, rows, 2, NameDisplay.All));

        Assert.Equal(DetailRoster.MaxMembers, uids.Length);
        Assert.Equal([30, 29, 28, 27, 26, 25, 24, 23, 2, 1], uids);
    }

    [Fact]
    public void Live_fights_keep_their_places_and_a_finished_one_sorts()
    {
        DpsReport r = Report((1, "가", 100), (2, "나", 300), (3, "다", 200), (4, "라", 900));

        Assert.Equal([1, 3, 2, 4], Uids(DetailRoster.Build(r, [], 1, NameDisplay.All, [1, 3, 2])));
        r.BattleFinished = true;
        Assert.Equal([4, 2, 3, 1], Uids(DetailRoster.Build(r, [], 1, NameDisplay.All, [1, 3, 2])));
    }

    [Fact]
    public void Names_follow_the_masking_setting()
    {
        DpsReport r = Report((1, "가나", 100), (2, "다라", 300));

        IReadOnlyList<DetailMember> m = DetailRoster.Build(r, [], 1, NameDisplay.MeOnly);

        Assert.Equal(MeterFormat.DisplayName("다라", NameDisplay.MeOnly, false), m[0].Name);
        Assert.NotEqual("다라", m[0].Name);
        Assert.Equal("가나", m[1].Name);
    }
}
