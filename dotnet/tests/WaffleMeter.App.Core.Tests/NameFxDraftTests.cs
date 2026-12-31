using WaffleMeter.App.Core;
using WaffleMeter.Stats;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class NameFxDraftTests
{
    private static NameFxDraft Loaded()
    {
        var draft = new NameFxDraft();
        draft.Load("me", "syrup", "matcha");
        return draft;
    }

    [Fact]
    public void Picking_changes_only_the_draft_and_revert_returns_to_what_is_applied()
    {
        NameFxDraft draft = Loaded();
        Assert.False(draft.IsDirty);
        Assert.False(draft.CanRevert);

        draft.PickEffect("berry");
        draft.PickGauge(null, "syrup");
        Assert.Equal(("berry", null, "syrup", "matcha"), (draft.Effect, draft.Gauge, draft.AppliedEffect, draft.AppliedGauge));

        draft.Revert();
        Assert.Equal(("syrup", "matcha", false), (draft.Effect, draft.Gauge, draft.CanRevert));
    }

    [Fact]
    public void After_applying_revert_offers_the_previous_look_once()
    {
        NameFxDraft draft = Loaded();
        draft.PickEffect("berry");
        draft.MarkApplied("me", "berry", "matcha");
        draft.Load("me", "berry", "matcha"); // 적용 직후 명단이 새 값을 돌려준다
        Assert.False(draft.IsDirty);
        Assert.True(draft.CanRevert);

        draft.Revert();
        Assert.Equal(("syrup", "berry", true), (draft.Effect, draft.AppliedEffect, draft.IsDirty));
        draft.Revert();
        Assert.Equal(("berry", false), (draft.Effect, draft.CanRevert));
    }

    [Fact]
    public void A_roster_refresh_keeps_an_unfinished_pick_but_another_character_does_not_inherit_it()
    {
        NameFxDraft draft = Loaded();
        draft.PickEffect("berry");
        draft.Load("me", "butter", "matcha");
        Assert.Equal(("berry", "butter"), (draft.Effect, draft.AppliedEffect));

        draft.Load("other", "crisp", null);
        Assert.Equal(("crisp", null, false), (draft.Effect, draft.Gauge, draft.CanRevert));
        draft.MarkApplied("me", "berry", null); // 늦게 도착한 앞 캐릭터의 결과
        Assert.Equal("crisp", draft.AppliedEffect);
    }

    [Fact]
    public void A_gauge_alone_brings_a_nickname_skin_with_it()
    {
        var draft = new NameFxDraft();
        draft.PickGauge("matcha", "syrup");
        Assert.Equal("syrup", draft.Effect);
        draft.PickEffect("berry");
        draft.PickGauge(null, "syrup");
        Assert.Equal("berry", draft.Effect);
    }

    [Fact]
    public void Clearing_the_gauge_is_sent_as_an_explicit_null() =>
        // 서버: 생략 = 그대로 두기, null = 비우기. 공통 직렬화 옵션은 null 을 생략한다.
        Assert.Contains("\"gaugeId\":null", StatsJson.Serialize(new NameFxChoiceRequest("h", "syrup", null)));
}
