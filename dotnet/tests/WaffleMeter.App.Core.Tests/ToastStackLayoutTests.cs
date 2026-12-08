using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>알림 토스트 스택 배치 + 대기열 고정. 핵심 계약은 "어떤 경우에도 작업 영역 밖으로 안 나간다".</summary>
public sealed class ToastStackLayoutTests
{
    // 1920x1040 작업 영역(아래 40px 작업표시줄), 스택 창 300x376.
    private const double WaL = 0, WaT = 0, WaR = 1920, WaB = 1040, W = 300, H = 376;

    private static ToastStackLayout.Placement Place(double l, double t, double r, double b,
        ToastStackLayout.Direction? prefer = null) =>
        ToastStackLayout.Place(l, t, r, b, WaL, WaT, WaR, WaB, W, H, prefer);

    [Fact]
    public void RoomBelow_StacksDownUnderTheMeter()
    {
        ToastStackLayout.Placement p = Place(100, 100, 590, 400);
        Assert.Equal(ToastStackLayout.Direction.Down, p.Direction);
        Assert.Equal(100, p.Left);
        Assert.Equal(400 + ToastStackLayout.Gap, p.Top); // 종전 단일 토스트와 같은 "미터 아래 8px"
    }

    [Fact]
    public void NoRoomBelow_StacksUpAboveTheMeter()
    {
        ToastStackLayout.Placement p = Place(100, 600, 590, 900);
        Assert.Equal(ToastStackLayout.Direction.Up, p.Direction);
        Assert.Equal(600 - ToastStackLayout.Gap - H, p.Top);
    }

    [Fact]
    public void MeterMidScreen_ShrinksInsteadOfCoveringTheMeter()
    {
        // 미터가 화면 세로 중앙(300~700): 아래 332, 위 292 — 예약 높이(376)는 어느 쪽에도 안 들어간다.
        // 종전에는 창을 작업 영역 안으로 끌어와 미터 맨 아래 행을 덮었다(3.5.0 회귀). 이제 창을 줄여 미터에 붙인다.
        ToastStackLayout.Placement p = Place(100, 300, 590, 700);
        Assert.Equal(ToastStackLayout.Direction.Down, p.Direction);
        Assert.Equal(700 + ToastStackLayout.Gap, p.Top);
        Assert.Equal(WaB - (700 + ToastStackLayout.Gap), p.Height);
        Assert.True(p.Top >= 700, "스택 창이 미터와 겹친다");
        Assert.True(p.Top + p.Height <= WaB);
    }

    [Fact]
    public void MeterMidScreen_MoreRoomAbove_ShrinksUpward()
    {
        // 미터 350~760: 아래 272, 위 342 → 위로, 창 아랫변이 미터 위 8px 에 붙는다.
        ToastStackLayout.Placement p = Place(100, 350, 590, 760);
        Assert.Equal(ToastStackLayout.Direction.Up, p.Direction);
        Assert.Equal(350 - ToastStackLayout.Gap, p.Top + p.Height);
        Assert.Equal(WaT, p.Top);
    }

    [Fact]
    public void FullRoom_KeepsReservedHeight()
    {
        Assert.Equal(H, Place(100, 100, 590, 400).Height);
        Assert.Equal(H, Place(100, 600, 590, 900).Height);
    }

    [Theory]
    [InlineData(0, 0, 490, 300)]
    [InlineData(100, 300, 590, 700)]
    [InlineData(100, 350, 590, 760)]
    [InlineData(100, 600, 590, 1040)]
    [InlineData(100, 0, 590, 900)]
    [InlineData(100, 120, 590, 1040)]
    public void WheneverACardFits_TheStackNeverOverlapsTheMeter(double l, double t, double r, double b)
    {
        ToastStackLayout.Placement p = Place(l, t, r, b);
        bool overlaps = p.Top < b && p.Top + p.Height > t;
        Assert.False(overlaps, $"top={p.Top} height={p.Height} 가 미터 {t}~{b} 와 겹친다");
        Assert.InRange(p.Top, WaT, WaB - p.Height);
        Assert.InRange(p.Height, ToastStackLayout.MinRoom, H);
    }

    [Fact]
    public void NoRoomEitherSide_PicksLargerSideAndStaysOnScreen()
    {
        // 미터가 화면 거의 전체를 덮는다 — 위 100, 아래 60 남는다.
        ToastStackLayout.Placement p = Place(0, 100, 490, 980);
        Assert.Equal(ToastStackLayout.Direction.Up, p.Direction);
        Assert.InRange(p.Top, WaT, WaB - H);
    }

    [Theory]
    [InlineData(1800, 100)]   // 오른쪽 끝 — 폭이 넘치면 왼쪽으로 끌어온다
    [InlineData(-500, 100)]   // 왼쪽 밖
    [InlineData(100, -800)]   // 위 밖
    [InlineData(100, 5000)]   // 아래 밖
    public void NeverOffScreen(double left, double top)
    {
        ToastStackLayout.Placement p = Place(left, top, left + 490, top + 300);
        Assert.InRange(p.Left, WaL, WaR - W);
        Assert.InRange(p.Top, WaT, WaB - H);
    }

    [Fact]
    public void PreferredDirection_IsKeptWhileCardsAreUp()
    {
        // 아래 공간이 충분해도, 이미 위로 쌓던 중이면 방향을 뒤집지 않는다(떠 있던 카드가 순간이동한다).
        ToastStackLayout.Placement p = Place(100, 500, 590, 520, ToastStackLayout.Direction.Up);
        Assert.Equal(ToastStackLayout.Direction.Up, p.Direction);
        Assert.Equal(500 - ToastStackLayout.Gap - H, p.Top);
    }

    [Fact]
    public void PreferredDirection_IsStillClamped()
    {
        ToastStackLayout.Placement p = Place(100, 50, 590, 300, ToastStackLayout.Direction.Up);
        Assert.Equal(WaT, p.Top);
    }

    [Fact]
    public void ZeroSizeAnchor_WorksAsAPoint()
    {
        ToastStackLayout.Placement p = Place(40, 40, 40, 40);
        Assert.Equal(ToastStackLayout.Direction.Down, p.Direction);
        Assert.Equal(48, p.Top);
    }

    [Fact]
    public void Queue_AdmitsUpToCapThenQueuesInOrder()
    {
        var q = new ToastQueue<int>(maxVisible: 2);
        Assert.True(q.TryAdmit(1));
        Assert.True(q.TryAdmit(2));
        Assert.False(q.TryAdmit(3));
        Assert.False(q.TryAdmit(4));
        Assert.Equal(2, q.Visible);
        Assert.Equal(2, q.Pending);

        Assert.True(q.Release(out int next));
        Assert.Equal(3, next); // 먼저 온 알림이 먼저 들어온다
        Assert.Equal(2, q.Visible);

        Assert.True(q.Release(out next));
        Assert.Equal(4, next);
        Assert.False(q.Release(out _));
        Assert.False(q.Release(out _));
        Assert.Equal(0, q.Visible);
        Assert.Equal(0, q.Pending);
    }

    [Fact]
    public void Queue_ReleaseOnEmptyDoesNotGoNegative()
    {
        var q = new ToastQueue<string>();
        Assert.False(q.Release(out _));
        Assert.Equal(0, q.Visible);
        Assert.True(q.TryAdmit("a"));
        Assert.Equal(1, q.Visible);
    }
}
