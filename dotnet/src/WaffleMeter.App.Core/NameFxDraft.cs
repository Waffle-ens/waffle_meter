namespace WaffleMeter.App.Core;

/// <summary>스킨 고르기의 초안: 지금 적용된 모습과 미리 보고 있는 모습을 따로 든다. 적용을 누르기 전에는 서버도 미터도
/// 바뀌지 않는다.</summary>
public sealed class NameFxDraft
{
    private (string Effect, string? Gauge)? _previous;

    /// <summary>누구의 초안인가(신원 해시). 캐릭터가 바뀌면 앞사람의 초안을 이어 쓰지 않는다.</summary>
    public string? Owner { get; private set; }

    public string? AppliedEffect { get; private set; }

    public string? AppliedGauge { get; private set; }

    public string? Effect { get; private set; }

    public string? Gauge { get; private set; }

    public bool IsDirty => Effect != AppliedEffect || Gauge != AppliedGauge;

    public bool CanRevert => IsDirty || _previous is not null;

    /// <summary>명단이 말하는 현재 상태를 받는다. 고르던 중이면 고른 것은 남긴다 — 명단은 한 시간마다 새로 온다.</summary>
    public void Load(string? owner, string? effect, string? gauge)
    {
        bool keep = owner == Owner && IsDirty;
        if (owner != Owner)
        {
            _previous = null;
        }

        Owner = owner;
        AppliedEffect = effect;
        AppliedGauge = gauge;
        if (!keep)
        {
            Effect = effect;
            Gauge = gauge;
        }
    }

    public void PickEffect(string effect) => Effect = effect;

    /// <summary>게이지만 따로 적용할 수는 없으므로(서버가 닉네임 스킨을 필수로 받는다) 고른 것이 없으면
    /// <paramref name="fallbackEffect"/> 를 함께 고른다.</summary>
    public void PickGauge(string? gauge, string fallbackEffect)
    {
        Gauge = gauge;
        Effect ??= fallbackEffect;
    }

    /// <summary>적용에 성공했다. 바뀌기 전 모습을 기억해 되돌릴 수 있게 한다. 그 사이 캐릭터가 바뀌었으면 무시한다.</summary>
    public void MarkApplied(string? owner, string effect, string? gauge)
    {
        if (owner != Owner)
        {
            return;
        }

        _previous = AppliedEffect is { } before ? (before, AppliedGauge) : null;
        AppliedEffect = effect;
        AppliedGauge = gauge;
    }

    /// <summary>고르던 중이면 적용된 모습으로, 아니면 직전에 적용했던 모습을 다시 고른다(적용은 따로 눌러야 한다).</summary>
    public void Revert()
    {
        if (IsDirty)
        {
            Effect = AppliedEffect;
            Gauge = AppliedGauge;
        }
        else if (_previous is { } before)
        {
            (Effect, Gauge) = before;
            _previous = null;
        }
    }
}
