using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class ScheduleTimersTests
{
    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);
    private static readonly ScheduleTimerOptions All = new(true, true, true, true, WithinMinutes: 0, MaxRows: 10);
    private static readonly Dictionary<int, long> NoBosses = [];

    // 2027-01-01 은 금요일.
    private static DateTimeOffset At(int hour, int minute, int second = 0) => new(2027, 1, 1, hour, minute, second, Kst);

    private static IReadOnlyList<ScheduleRow> Build(DateTimeOffset now, ScheduleTimerOptions? options = null,
        IReadOnlyDictionary<int, long>? bosses = null, HashSet<int>? disabled = null, params CustomAlarm[] custom) =>
        ScheduleTimers.Build(now, options ?? All, bosses ?? NoBosses, disabled ?? [], custom);

    private static DateTimeOffset Time(ScheduleRow row) => DateTimeOffset.FromUnixTimeMilliseconds(row.TargetMs).ToOffset(Kst);

    [Fact]
    public void Rows_come_soonest_first_from_the_same_clocks_the_alarms_use()
    {
        IReadOnlyList<ScheduleRow> rows = Build(At(19, 59, 18));
        Assert.Equal(["슈고 페스타", "감시자 카이라"], rows.Select(r => r.Title));
        Assert.Equal([At(20, 0), At(21, 0)], rows.Select(Time));
        Assert.Equal("0:42", ScheduleTimers.RemainingText(rows[0].TargetMs, At(19, 59, 18).ToUnixTimeMilliseconds()));
    }

    [Fact]
    public void A_row_says_now_for_one_minute_then_moves_on()
    {
        Assert.Equal(At(20, 0), Time(Build(At(20, 0, 59))[0]));
        Assert.Equal(ScheduleStage.Now, ScheduleTimers.StageOf(At(20, 0).ToUnixTimeMilliseconds(), At(20, 0, 59).ToUnixTimeMilliseconds()));
        Assert.Contains(At(21, 0), Build(At(20, 1)).Where(r => r.Kind == ScheduleKind.Shugo).Select(Time));
    }

    [Fact]
    public void Nothing_inside_the_window_means_no_rows_at_all()
    {
        ScheduleTimerOptions soon = All with { WithinMinutes = 10 };
        Assert.Empty(Build(At(19, 30), soon));
        Assert.Equal("슈고 페스타", Assert.Single(Build(At(19, 50), soon)).Title);
    }

    [Fact]
    public void Custom_alarms_follow_their_weekdays_and_switch()
    {
        CustomAlarm raid = new() { Title = "레이드", Hour = 21, Minute = 30, Days = [(int)DayOfWeek.Saturday] };
        ScheduleTimerOptions custom = new(false, false, false, true, 0, 10);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 21, 30, 0, Kst), Time(Assert.Single(Build(At(22, 0), custom, custom: raid))));
        Assert.Empty(Build(At(22, 0), custom, custom: raid with { Enabled = false }));

        // 매주 이 시각이고 방금 지났으면 다음 주다.
        CustomAlarm friday = raid with { Days = [(int)DayOfWeek.Friday] };
        Assert.Equal(new DateTimeOffset(2027, 1, 8, 21, 30, 0, Kst), Time(Assert.Single(Build(At(21, 31), custom, custom: friday))));
    }

    [Fact]
    public void Field_bosses_follow_the_picker_and_never_repeat_a_group()
    {
        ScheduleTimerOptions bosses = new(false, true, false, false, 0, 20);
        int[] group = FieldBossCatalog.All().Select(b => b.Code).Where(c => FieldBossCatalog.AlarmGroup(c) != 0 && !FieldBossCatalog.IsRemovedFromGame(c)).ToArray();
        int plain = FieldBossCatalog.All().First(b => FieldBossCatalog.AlarmGroup(b.Code) == 0 && !FieldBossCatalog.HasOwnAlarm(b.Code) && !FieldBossCatalog.IsRemovedFromGame(b.Code)).Code;
        var timers = group.ToDictionary(c => c, _ => At(20, 30).ToUnixTimeMilliseconds());
        timers[plain] = At(20, 10).ToUnixTimeMilliseconds();
        foreach (FieldBossInfo own in FieldBossCatalog.All().Where(b => FieldBossCatalog.HasOwnAlarm(b.Code) || FieldBossCatalog.IsRemovedFromGame(b.Code)))
        {
            timers[own.Code] = At(20, 5).ToUnixTimeMilliseconds();
        }

        IReadOnlyList<ScheduleRow> rows = Build(At(20, 0), bosses, timers);
        Assert.Equal(FieldBossCatalog.Name(plain), rows[0].Title);
        Assert.Equal(group.Length == 0 ? 1 : 2, rows.Count);
        Assert.DoesNotContain(FieldBossCatalog.Name(plain), Build(At(20, 0), bosses, timers, [plain]).Select(r => r.Title));
        Assert.DoesNotContain(FieldBossCatalog.Name(plain), Build(At(20, 11), bosses, timers).Select(r => r.Title)); // 지난 리젠
    }

    [Theory]
    [InlineData(true, true, 1, true, false, true)]
    [InlineData(false, true, 1, true, false, false)]
    [InlineData(true, false, 1, false, false, false)] // 게임이 뒤로 갔거나 미터를 숨겼다
    [InlineData(true, true, 0, false, false, false)] // 보여 줄 줄이 없다
    [InlineData(true, true, 1, true, true, false)]
    [InlineData(true, true, 1, false, true, true)]
    public void The_window_shows_only_when_it_has_something_to_say(bool show, bool overlays, int rows, bool hide, bool combat, bool expected) =>
        Assert.Equal(expected, ScheduleTimers.IsVisible(show, overlays, rows, hide, combat));

    [Theory]
    [InlineData(1, "0:01")]
    [InlineData(59_001, "1:00")]
    [InlineData(258_000, "4:18")]
    [InlineData(600_000, "10:00")]
    [InlineData(601_000, "10분")]
    [InlineData(3_600_000, "1시간")]
    [InlineData(4_320_000, "1시간 12분")]
    [InlineData(0, "지금")]
    [InlineData(-5_000, "지금")]
    public void Remaining_time_reads_naturally(long left, string expected) => Assert.Equal(expected, ScheduleTimers.RemainingText(left, 0));

    [Theory]
    [InlineData(601_000, ScheduleStage.Far)]
    [InlineData(600_000, ScheduleStage.Within10)]
    [InlineData(300_000, ScheduleStage.Within5)]
    [InlineData(60_000, ScheduleStage.Within1)]
    [InlineData(0, ScheduleStage.Now)]
    public void Stages_change_at_ten_five_and_one_minute(long left, ScheduleStage expected) => Assert.Equal(expected, ScheduleTimers.StageOf(left, 0));
}
