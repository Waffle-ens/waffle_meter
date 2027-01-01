using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using WaffleMeter.Services;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class BattleHistoryRetentionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wm_keep_" + Guid.NewGuid().ToString("N"));

    public BattleHistoryRetentionTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(null, 30)]
    [InlineData("100", 100)]
    [InlineData("200", 30)]
    [InlineData("-1", 30)]
    [InlineData("많이", 30)]
    public void Startup_and_the_settings_model_read_the_same_value(string? stored, int expected)
    {
        var props = new PropertyHandler(_dir);
        if (stored != null)
        {
            props.SetProperty(BattleHistoryRetention.Key, stored);
        }

        Assert.Equal(expected, BattleHistoryRetention.Read(props));
        Assert.Equal(expected, new MeterSettings(props).BattleHistoryLimit);
    }

    private static IEnumerable<DpsReport> Reports(int battles, int dummies) =>
        Enumerable.Range(0, battles + dummies).Select(i => new DpsReport { Target = new MobInfo(i, new Mob(1, "몹", true, i >= battles)) });

    [Fact]
    public void Each_kind_is_counted_on_its_own()
    {
        Assert.Equal((0, 0), BattleHistoryRetention.Removed(Reports(30, 30), 30));
        Assert.Equal((20, 0), BattleHistoryRetention.Removed(Reports(50, 12), 30));
        Assert.Equal((20, 5), BattleHistoryRetention.Removed(Reports(50, 35), 30));
    }

    [Fact]
    public void The_question_says_how_many_go()
    {
        Assert.Equal("보관 개수를 30개로 줄이면 전투 기록 20개와 허수아비 기록 5개가 지워집니다. 지운 기록은 되돌릴 수 없습니다.",
            BattleHistoryRetention.Ask((20, 5), 30).Body);
        Assert.Equal("보관 개수를 30개로 줄이면 허수아비 기록 5개가 지워집니다. 지운 기록은 되돌릴 수 없습니다.",
            BattleHistoryRetention.Ask((0, 5), 30).Body);
        Assert.Equal("25개 지우기", BattleHistoryRetention.Ask((20, 5), 30).Confirm);
    }
}
