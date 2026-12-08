using WaffleMeter.App.Core;
using WaffleMeter.Data;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>
/// 공격 방향 오버레이의 판정·시간 규칙. 방향은 위치 바이트(1 = 후방, 2 = 정면, 0 = 측면·무방향) 그대로 쓰고, 맞다/틀리다는
/// 방향이 실린 직격이 현재 보스에 들어갔을 때만 나온다.
/// </summary>
public sealed class AttackDirectionPolicyTests
{
    private static OwnHitObservation Hit(int position, bool dot = false, long damage = 1000, bool onBoss = true) =>
        new(position, dot, damage, onBoss);

    [Theory]
    [InlineData(PreferredAttackDirection.Back, 1, DirectionObservation.Correct)]
    [InlineData(PreferredAttackDirection.Back, 2, DirectionObservation.Mismatch)]
    [InlineData(PreferredAttackDirection.Front, 2, DirectionObservation.Correct)]
    [InlineData(PreferredAttackDirection.Front, 1, DirectionObservation.Mismatch)]
    public void Direction_match_follows_the_position_byte(PreferredAttackDirection preferred, int position, DirectionObservation expected)
    {
        Assert.Equal(expected, AttackDirectionPolicy.Classify(preferred, Hit(position)));
    }

    [Theory]
    [InlineData(PreferredAttackDirection.Back)]
    [InlineData(PreferredAttackDirection.Front)]
    public void A_positionless_hit_is_neither_right_nor_wrong(PreferredAttackDirection preferred)
    {
        // 0 = 측면 또는 방향 자료 없음. 어느 쪽으로도 읽을 수 없다.
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(preferred, Hit(0)));
        // 위치 바이트의 미지 값도 마찬가지 — 해석을 지어내지 않는다.
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(preferred, Hit(3)));
    }

    [Fact]
    public void Dot_ticks_are_excluded_even_with_a_position()
    {
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(PreferredAttackDirection.Back, Hit(2, dot: true)));
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(PreferredAttackDirection.Back, Hit(1, dot: true)));
    }

    [Fact]
    public void Hits_on_anything_but_the_current_boss_are_excluded()
    {
        // 보스 뒤를 잡으려고 돌다가 옆의 쫄을 정면으로 친 타격이 경고를 띄우면 안 된다.
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(PreferredAttackDirection.Back, Hit(2, onBoss: false)));
    }

    [Fact]
    public void Zero_damage_and_off_are_ignored()
    {
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(PreferredAttackDirection.Back, Hit(2, damage: 0)));
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(PreferredAttackDirection.Off, Hit(2)));
        Assert.Equal(DirectionObservation.Ignore, AttackDirectionPolicy.Classify(PreferredAttackDirection.Off, Hit(1)));
    }

    [Theory]
    [InlineData("back", PreferredAttackDirection.Back)]
    [InlineData("front", PreferredAttackDirection.Front)]
    [InlineData("off", PreferredAttackDirection.Off)]
    [InlineData(null, PreferredAttackDirection.Off)]
    [InlineData("", PreferredAttackDirection.Off)]
    [InlineData("BACK", PreferredAttackDirection.Off)] // 저장값은 소문자 고정 — 모르는 값은 끔
    [InlineData("side", PreferredAttackDirection.Off)]
    public void Stored_value_round_trips_and_unknowns_read_as_off(string? key, PreferredAttackDirection expected)
    {
        PreferredAttackDirection parsed = AttackDirectionPolicy.Parse(key);
        Assert.Equal(expected, parsed);
        Assert.Equal(parsed, AttackDirectionPolicy.Parse(AttackDirectionPolicy.ToKey(parsed)));
    }

    // ---- 시간 규칙 ----

    private const long T0 = 1_000_000;

    [Fact]
    public void A_mismatch_shows_then_fades_out_after_the_hold()
    {
        var state = new AttackDirectionAlertState();
        Assert.True(state.Observe(DirectionObservation.Mismatch, T0)); // 새로 깨어남

        Assert.Equal((DirectionCue.Mismatch, 1.0), state.Current(T0));
        Assert.Equal((DirectionCue.Mismatch, 1.0), state.Current(T0 + AttackDirectionAlertState.MismatchHoldMs - AttackDirectionAlertState.MismatchFadeMs));

        (DirectionCue cue, double mid) = state.Current(T0 + AttackDirectionAlertState.MismatchHoldMs - AttackDirectionAlertState.MismatchFadeMs / 2);
        Assert.Equal(DirectionCue.Mismatch, cue);
        Assert.InRange(mid, 0.45, 0.55); // 흐려지는 구간의 한가운데

        Assert.Equal((DirectionCue.None, 0.0), state.Current(T0 + AttackDirectionAlertState.MismatchHoldMs));
    }

    [Fact]
    public void Each_new_mismatch_extends_the_cue_without_waking_the_ui_again()
    {
        var state = new AttackDirectionAlertState();
        state.Observe(DirectionObservation.Mismatch, T0);

        // 떠 있는 동안의 추가 틀림은 시각만 늘린다(UI 로 다시 넘길 필요 없음).
        Assert.False(state.Observe(DirectionObservation.Mismatch, T0 + 1_000));

        Assert.Equal(DirectionCue.Mismatch, state.Current(T0 + 2_000).Cue); // 첫 틀림 기준이면 이미 꺼졌을 시각
        Assert.Equal(DirectionCue.None, state.Current(T0 + 1_000 + AttackDirectionAlertState.MismatchHoldMs).Cue);
    }

    [Fact]
    public void Fixing_position_while_the_mismatch_is_up_flashes_a_brief_correct()
    {
        var state = new AttackDirectionAlertState();
        state.Observe(DirectionObservation.Mismatch, T0);

        Assert.True(state.Observe(DirectionObservation.Correct, T0 + 400));
        Assert.Equal((DirectionCue.Correct, 1.0), state.Current(T0 + 400));
        Assert.Equal(DirectionCue.None, state.Current(T0 + 400 + AttackDirectionAlertState.CorrectHoldMs).Cue);
    }

    [Fact]
    public void Correct_hits_with_no_mismatch_up_show_nothing()
    {
        // 원래 맞는 자리에서 계속 치는 동안 타격마다 초록이 깜빡이면 안 된다.
        var state = new AttackDirectionAlertState();
        Assert.False(state.Observe(DirectionObservation.Correct, T0));
        Assert.Equal(DirectionCue.None, state.Current(T0).Cue);

        // 틀림이 이미 꺼진 뒤의 맞음도 마찬가지.
        state.Observe(DirectionObservation.Mismatch, T0 + 10_000);
        Assert.False(state.Observe(DirectionObservation.Correct, T0 + 10_000 + AttackDirectionAlertState.MismatchHoldMs));
        Assert.Equal(DirectionCue.None, state.Current(T0 + 10_000 + AttackDirectionAlertState.MismatchHoldMs).Cue);
    }

    [Fact]
    public void A_mismatch_after_a_correct_flash_takes_over_immediately()
    {
        var state = new AttackDirectionAlertState();
        state.Observe(DirectionObservation.Mismatch, T0);
        state.Observe(DirectionObservation.Correct, T0 + 100);

        Assert.True(state.Observe(DirectionObservation.Mismatch, T0 + 200));
        Assert.Equal((DirectionCue.Mismatch, 1.0), state.Current(T0 + 200));
    }

    [Fact]
    public void Ignored_hits_never_change_the_state_and_reset_clears_it()
    {
        var state = new AttackDirectionAlertState();
        Assert.False(state.Observe(DirectionObservation.Ignore, T0));
        Assert.Equal(DirectionCue.None, state.Current(T0).Cue);

        state.Observe(DirectionObservation.Mismatch, T0);
        Assert.False(state.Observe(DirectionObservation.Ignore, T0 + 100));
        Assert.Equal(DirectionCue.Mismatch, state.Current(T0 + 100).Cue);

        state.Reset(); // 방향을 바꾸면 옛 기준의 틀림은 버린다
        Assert.Equal(DirectionCue.None, state.Current(T0 + 100).Cue);
    }
}
