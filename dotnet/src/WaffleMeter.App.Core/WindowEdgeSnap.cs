namespace WaffleMeter.App.Core;

/// <summary>화면 좌표 사각형(물리 픽셀). Right/Bottom 은 바깥 경계다.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>창이 붙어도 되는 변. 옆 모니터와 맞닿은 변은 false — 거기 붙으면 건너가려는 창이 걸린다.</summary>
public readonly record struct SnapEdges(bool Left, bool Top, bool Right, bool Bottom)
{
    /// <summary><paramref name="monitor"/> 의 각 변 바로 바깥에, <paramref name="moving"/> 과 세로(가로)로
    /// 겹치는 다른 모니터가 있으면 그 변을 뺀다. 작업표시줄이 그 변에 있으면 두 모니터의 작업 영역은 맞닿지
    /// 않지만, 그래도 건너가는 길목이라 빼는 쪽이 맞다 — 그래서 작업 영역이 아니라 모니터 전체로 잰다.</summary>
    public static SnapEdges Free(PixelRect monitor, PixelRect moving, IEnumerable<PixelRect> others)
    {
        bool left = true, top = true, right = true, bottom = true;
        foreach (PixelRect o in others)
        {
            bool overlapsV = o.Top < moving.Bottom && moving.Top < o.Bottom;
            bool overlapsH = o.Left < moving.Right && moving.Left < o.Right;
            left &= !(overlapsV && o.Right == monitor.Left);
            right &= !(overlapsV && o.Left == monitor.Right);
            top &= !(overlapsH && o.Bottom == monitor.Top);
            bottom &= !(overlapsH && o.Top == monitor.Bottom);
        }

        return new SnapEdges(left, top, right, bottom);
    }
}

/// <summary>
/// 창을 끄는 동안 작업 영역 가장자리에 붙이는 판정. 한 번의 드래그가 인스턴스 하나다.
/// <para>입력은 언제나 <b>붙이지 않았을 때의 자리</b>(커서 − 잡은 지점)다. 이미 붙인 사각형을 다시 넣으면 거리가
/// 늘 0 이라 영영 안 떨어진다.</para>
/// <para>가장자리에서 <c>attach</c> 안으로 들어오면 붙고, 붙은 뒤에는 가장 가까웠던 거리보다 <c>release</c>
/// 넘게 멀어지면 떨어진다. 떨어진 변은 <c>attach</c> 밖으로 나갔다 와야 다시 붙는다 — release 가 attach 보다
/// 작아서, 이 조건이 없으면 떨어지자마자 같은 자리에서 다시 붙어 떨린다.</para>
/// </summary>
public sealed class WindowEdgeSnap(int attach, int release)
{
    public const double AttachDip = 16;
    public const double ReleaseDip = 8;

    private Axis _x, _y;

    public PixelRect Resolve(PixelRect free, PixelRect workArea, SnapEdges edges)
    {
        int dx = _x.Resolve(free.Left, free.Right, workArea.Left, workArea.Right, edges.Left, edges.Right, attach, release);
        int dy = _y.Resolve(free.Top, free.Bottom, workArea.Top, workArea.Bottom, edges.Top, edges.Bottom, attach, release);
        return new PixelRect(free.Left + dx, free.Top + dy, free.Right + dx, free.Bottom + dy);
    }

    private struct Axis
    {
        private int _snapped;  // -1 = 시작 변(왼쪽·위), 1 = 끝 변, 0 = 안 붙음
        private int _closest;  // 붙은 뒤 자유 위치가 가장자리에 가장 가까웠던 거리
        private int _released; // 방금 떨어진 변 — attach 밖으로 나갈 때까지 다시 안 붙는다

        public int Resolve(int start, int end, int areaStart, int areaEnd, bool startOk, bool endOk, int attach, int release)
        {
            int toStart = areaStart - start, toEnd = areaEnd - end;

            if (_snapped != 0)
            {
                int offset = _snapped < 0 ? toStart : toEnd;
                if ((_snapped < 0 ? startOk : endOk) && Math.Abs(offset) <= _closest + release)
                {
                    _closest = Math.Min(_closest, Math.Abs(offset));
                    return offset;
                }

                _released = _snapped;
                _snapped = 0;
            }

            if (_released != 0 && Math.Abs(_released < 0 ? toStart : toEnd) > attach)
            {
                _released = 0;
            }

            bool canStart = startOk && _released != -1 && Math.Abs(toStart) <= attach;
            bool canEnd = endOk && _released != 1 && Math.Abs(toEnd) <= attach;
            if (!canStart && !canEnd)
            {
                return 0;
            }

            _snapped = canStart && (!canEnd || Math.Abs(toStart) <= Math.Abs(toEnd)) ? -1 : 1;
            int chosen = _snapped < 0 ? toStart : toEnd;
            _closest = Math.Abs(chosen);
            return chosen;
        }
    }
}
