namespace WaffleMeter.App.Core;

/// <summary>
/// 알림 토스트의 "보이는 자리" 계수기 + 대기열. 자리가 남으면 바로 들이고, 꽉 차 있으면 줄을 세웠다가 앞 카드가
/// <b>완전히</b> 빠진 뒤(퇴장 애니메이션이 끝난 뒤) 하나씩 들인다 — 퇴장 중에 다음 카드를 들이면 잠깐 상한을
/// 넘는 카드가 겹쳐 그려져 스택이 출렁인다. UI 스레드 전용.
/// </summary>
public sealed class ToastQueue<T>
{
    private readonly int _max;
    private readonly Queue<T> _pending = new();

    public ToastQueue(int maxVisible = ToastStackLayout.MaxVisible) => _max = Math.Max(1, maxVisible);

    /// <summary>자리를 차지한 카드 수(퇴장 애니메이션 중인 카드 포함).</summary>
    public int Visible { get; private set; }

    /// <summary>줄 서 있는 카드 수.</summary>
    public int Pending => _pending.Count;

    /// <summary>새 알림. 자리가 있으면 true(지금 띄운다), 없으면 줄을 세우고 false.</summary>
    public bool TryAdmit(T item)
    {
        if (Visible < _max)
        {
            Visible++;
            return true;
        }

        _pending.Enqueue(item);
        return false;
    }

    /// <summary>카드 하나가 다 빠졌다. 줄에 다음이 있으면 그 자리를 넘겨주고 true.</summary>
    public bool Release(out T next)
    {
        if (Visible > 0)
        {
            Visible--;
        }

        if (_pending.Count > 0 && Visible < _max)
        {
            next = _pending.Dequeue();
            Visible++;
            return true;
        }

        next = default!;
        return false;
    }
}
