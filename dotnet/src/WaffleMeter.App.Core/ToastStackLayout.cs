namespace WaffleMeter.App.Core;

/// <summary>
/// 알림 토스트 스택의 배치 규칙. 순수 함수라 헤드리스로 고정한다(WPF 없음, 좌표는 전부 DIP).
///
/// <para><b>스택은 창 하나다.</b> 카드마다 창을 띄우면 리플로가 창 위치 애니메이션(SetWindowPos 연타)이 되는데,
/// 이 앱은 소프트웨어 렌더 + 레이어드 창이라 그 비용과 떨림이 그대로 보인다. 그래서 고정 크기 창 하나 안에서
/// 카드만 움직이고, 창은 스택이 비었다 다시 찰 때만 옮긴다.</para>
///
/// <para><b>기준 가장자리.</b> 미터 아래에 공간이 있으면 아래로 쌓고(최신이 미터 바로 아래), 없으면 위로
/// 쌓는다(최신이 미터 바로 위). 어느 쪽도 다 안 들어가면 더 넓은 쪽을 고르고 <b>창 높이를 그 공간만큼
/// 줄인다</b> — 화면 밖에는 절대 두지 않고, 미터도 덮지 않는다.</para>
///
/// <para><b>미터를 덮지 않는다.</b> 창 높이(최대 카드 수를 담는 예약분)는 실제 카드 높이가 아니다. 그 예약분이
/// 안 들어간다고 창을 작업 영역 안으로 끌어오면 창이 미터 위로 올라와, 미터에 붙어 있어야 할 최신 카드가
/// 미터 맨 아래 행을 가린다(화면 세로 중앙쯤에 둔 미터에서 실제로 그랬다). 그래서 끌어오지 않고 창을 줄인다.
/// 넘친 오래된 카드는 창 끝에서 잘린다 — 여러 장이 동시에 떠 있고 공간도 모자랄 때만 생기는 일이다.
/// 카드 한 장도 못 놓는 자리(<see cref="MinRoom"/> 미만)에서만 종전처럼 작업 영역 안으로 끌어온다.</para>
/// </summary>
public static class ToastStackLayout
{
    /// <summary>카드 사이 간격이자 미터와 스택 사이 간격. 종전 단일 토스트의 "미터 아래 8px"와 같다.</summary>
    public const double Gap = 8;

    /// <summary>동시에 보이는 카드 수 상한. 넘친 알림은 대기열로 가서 앞 카드가 빠질 때 들어온다.</summary>
    public const int MaxVisible = 4;

    /// <summary>카드 한 장(제목 + 설명 두 줄)이 들어가는 높이. 고른 쪽의 공간이 이보다 좁으면 미터를 피할 길이
    /// 없으므로 작업 영역 안으로 끌어온다.</summary>
    public const double MinRoom = 96;

    /// <summary>스택이 자라는 방향. Down = 미터 아래로(최신이 위), Up = 미터 위로(최신이 아래).</summary>
    public enum Direction
    {
        Down,
        Up,
    }

    /// <summary>창 좌상단, 방향, 창 높이(공간이 모자라면 예약 높이보다 작다).</summary>
    public readonly record struct Placement(double Left, double Top, Direction Direction, double Height);

    /// <summary>
    /// 스택 창의 자리를 고른다.
    /// </summary>
    /// <param name="anchorLeft">기준(미터) 사각형. 미터가 없으면 호출자가 크기 0 사각형을 넘긴다.</param>
    /// <param name="waLeft">기준이 놓인 모니터의 작업 영역(작업표시줄 제외).</param>
    /// <param name="width">스택 창 폭.</param>
    /// <param name="height">스택 창의 예약 높이(최대 카드 수를 담는 높이). 결과 높이는 이보다 클 수 없다.</param>
    /// <param name="prefer">이미 카드가 떠 있는 동안 방향을 고정하고 싶을 때. 쌓이는 도중에 방향이 뒤집히면
    /// 떠 있던 카드들이 반대편으로 순간이동하므로, 스택이 빌 때까지 같은 방향을 유지한다.</param>
    public static Placement Place(
        double anchorLeft, double anchorTop, double anchorRight, double anchorBottom,
        double waLeft, double waTop, double waRight, double waBottom,
        double width, double height,
        Direction? prefer = null,
        double gap = Gap)
    {
        double left = Clamp(anchorLeft, waLeft, Math.Max(waLeft, waRight - width));

        double below = anchorBottom + gap;
        double roomBelow = waBottom - below;
        double roomAbove = anchorTop - gap - waTop;

        Direction dir;
        if (prefer is { } p)
        {
            dir = p;
        }
        else if (roomBelow >= height)
        {
            dir = Direction.Down;
        }
        else if (roomAbove >= height)
        {
            dir = Direction.Up;
        }
        else
        {
            dir = roomBelow >= roomAbove ? Direction.Down : Direction.Up;
        }

        // 고른 쪽에 카드 한 장이라도 들어가면 창을 그 공간에 맞춰 줄여 미터 가장자리에 붙인다(미터를 덮지 않는다).
        // 그마저 안 되면(미터가 화면을 거의 다 덮는다) 예약 높이 그대로 작업 영역 안으로 끌어온다.
        double room = dir == Direction.Down ? roomBelow : roomAbove;
        double h = room >= MinRoom ? Math.Min(height, room) : height;
        double top = dir == Direction.Down ? below : anchorTop - gap - h;
        top = Clamp(top, waTop, Math.Max(waTop, waBottom - h));
        return new Placement(left, top, dir, h);
    }

    private static double Clamp(double value, double min, double max) =>
        Math.Clamp(double.IsFinite(value) ? value : min, min, max);
}
