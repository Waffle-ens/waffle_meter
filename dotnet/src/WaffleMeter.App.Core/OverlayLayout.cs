namespace WaffleMeter.App.Core;

/// <summary>배치 화면의 사각형(배치 화면 좌표, DIP).</summary>
public readonly record struct LayoutRect(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + (W / 2);
    public double CenterY => Y + (H / 2);

    public bool Intersects(LayoutRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

    public bool Contains(LayoutRect o) => o.X >= X && o.Y >= Y && o.Right <= Right && o.Bottom <= Bottom;
}

/// <summary>배치 화면 좌표와 실제 창 좌표(그 창의 DIP) 사이의 변환. 모니터마다 배율이 다르면 두 DIP 의 크기가 다르다.</summary>
/// <param name="OriginX">배치 화면 왼쪽 위의 화면 좌표(물리 픽셀). 주 모니터 왼쪽에 모니터가 있으면 음수다.</param>
/// <param name="Scale">배치 화면의 배율.</param>
public readonly record struct LayoutSpace(int OriginX, int OriginY, double Scale)
{
    public LayoutRect FromWindow(double left, double top, double width, double height, double windowScale) => new(
        ((left * windowScale) - OriginX) / Scale, ((top * windowScale) - OriginY) / Scale,
        width * windowScale / Scale, height * windowScale / Scale);

    public LayoutRect FromPixels(int left, int top, int width, int height) =>
        new((left - OriginX) / Scale, (top - OriginY) / Scale, width / Scale, height / Scale);

    /// <summary>창의 Left/Top. 저장이 정수라 정수로 낸다.</summary>
    public (double Left, double Top) ToWindow(LayoutRect r, double windowScale) => (
        Math.Round(((r.X * Scale) + OriginX) / windowScale), Math.Round(((r.Y * Scale) + OriginY) / windowScale));
}

/// <summary>끄는 사각형을 다른 사각형의 가장자리·중앙에 붙인다. 가장자리는 가장자리에만, 중앙은 중앙에만 맞춘다.</summary>
public static class OverlaySnap
{
    public const double Threshold = 8;

    /// <param name="GuideX">세로 안내선의 X. 가로로 붙지 않았으면 null.</param>
    /// <param name="GuideY">가로 안내선의 Y. 세로로 붙지 않았으면 null.</param>
    public readonly record struct Result(double X, double Y, double? GuideX, double? GuideY);

    public static Result Resolve(LayoutRect free, IReadOnlyList<LayoutRect> targets, double threshold = Threshold)
    {
        (double dx, double? gx) = Axis(free.X, free.W, targets, t => (t.X, t.W), threshold);
        (double dy, double? gy) = Axis(free.Y, free.H, targets, t => (t.Y, t.H), threshold);
        return new Result(free.X + dx, free.Y + dy, gx, gy);
    }

    private static (double Offset, double? Guide) Axis(
        double start, double size, IReadOnlyList<LayoutRect> targets, Func<LayoutRect, (double Start, double Size)> of, double threshold)
    {
        double best = double.MaxValue;
        double? guide = null;
        void Try(double mine, double theirs)
        {
            double d = theirs - mine;
            if (Math.Abs(d) <= threshold && Math.Abs(d) < Math.Abs(best))
            {
                (best, guide) = (d, theirs);
            }
        }

        foreach (LayoutRect target in targets)
        {
            (double s, double n) = of(target);
            Try(start, s);
            Try(start, s + n);
            Try(start + size, s);
            Try(start + size, s + n);
            Try(start + (size / 2), s + (n / 2));
        }

        return guide is null ? (0, null) : (best, guide);
    }
}

/// <summary>배치 화면의 한 칸. 실제 창이 아니라 그 창의 견본 자리다.</summary>
public sealed class OverlayLayoutItem
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>지금 켜져 있는 기능인가. 꺼져 있어도 자리는 옮길 수 있다.</summary>
    public bool On { get; init; } = true;

    public required LayoutRect Start { get; init; }

    public double DefaultX { get; init; }

    public double DefaultY { get; init; }

    /// <summary>자리를 정한 적이 없으면 미터를 따라다니는 창(메모·공격 방향)의 자리. null 이면 고정 기본 위치다.</summary>
    public Func<LayoutRect, (double X, double Y)>? Follow { get; init; }

    public bool StartFollowing { get; init; }

    public LayoutRect Rect { get; internal set; }

    /// <summary>적용하면 저장된 자리를 지우고 다시 미터를 따라다니게 한다.</summary>
    public bool Following { get; internal set; }

    /// <summary>적용할 것이 있나. 따라다니는 창은 미터가 움직여 함께 움직인 것을 바뀐 것으로 치지 않는다.</summary>
    public bool Changed =>
        Following != StartFollowing
        || (!Following && (Math.Abs(Rect.X - Start.X) > 0.5 || Math.Abs(Rect.Y - Start.Y) > 0.5));
}

/// <summary>
/// 오버레이 배치 한 번. 진입할 때의 자리에서 시작해 견본만 움직이고, 실제 창과 저장값은 적용할 때까지 그대로다.
/// 첫 항목이 미터(분리모드면 보스칸)여야 한다 — 따라다니는 창이 그것을 기준으로 놓인다.
/// </summary>
public sealed class OverlayLayout
{
    private readonly IReadOnlyList<LayoutRect> _screens;

    public OverlayLayout(IReadOnlyList<OverlayLayoutItem> items, IReadOnlyList<LayoutRect> screens)
    {
        Items = items;
        _screens = screens;
        foreach (OverlayLayoutItem item in items)
        {
            item.Rect = item.Start;
            item.Following = item.StartFollowing;
        }

        PlaceFollowers();
    }

    public IReadOnlyList<OverlayLayoutItem> Items { get; }

    public OverlayLayoutItem? Selected { get; private set; }

    public bool Changed => Items.Any(i => i.Changed);

    public void Select(OverlayLayoutItem? item) => Selected = item;

    /// <summary>겹쳐서 누를 수 없는 창도 고를 수 있게 차례로 넘긴다.</summary>
    public void SelectNext(bool back)
    {
        int at = Selected is null ? (back ? 0 : -1) : Items.ToList().IndexOf(Selected);
        Selected = Items[(at + (back ? -1 : 1) + Items.Count) % Items.Count];
    }

    /// <param name="x">붙이지 않았을 때의 자리(커서 − 잡은 지점). 이미 붙인 자리를 넣으면 영영 안 떨어진다.</param>
    /// <returns>실제로 놓인 자리와 안내선.</returns>
    public OverlaySnap.Result Drag(OverlayLayoutItem item, double x, double y, bool snap)
    {
        LayoutRect free = item.Rect with { X = x, Y = y };
        LayoutRect screen = ScreenOf(free);
        OverlaySnap.Result r = snap
            ? OverlaySnap.Resolve(free, [screen, .. Items.Where(i => i != item && !(item == Items[0] && i.Following)).Select(i => i.Rect)])
            : new OverlaySnap.Result(x, y, null, null);
        Put(item, r.X, r.Y, screen);
        return new OverlaySnap.Result(
            item.Rect.X, item.Rect.Y,
            Math.Abs(item.Rect.X - r.X) < 0.01 ? r.GuideX : null,
            Math.Abs(item.Rect.Y - r.Y) < 0.01 ? r.GuideY : null);
    }

    public void Nudge(double dx, double dy)
    {
        if (Selected is { } item)
        {
            LayoutRect moved = item.Rect with { X = Math.Round(item.Rect.X + dx), Y = Math.Round(item.Rect.Y + dy) };
            Put(item, moved.X, moved.Y, ScreenOf(moved));
        }
    }

    public void ResetToDefault(OverlayLayoutItem item)
    {
        if (item.Follow is null)
        {
            LayoutRect home = item.Rect with { X = item.DefaultX, Y = item.DefaultY };
            Put(item, home.X, home.Y, ScreenOf(home));
            return;
        }

        item.Following = true;
        PlaceFollowers();
    }

    private void Put(OverlayLayoutItem item, double x, double y, LayoutRect screen)
    {
        item.Following = false;
        item.Rect = Clamp(item.Rect with { X = x, Y = y }, screen);
        if (item == Items[0])
        {
            PlaceFollowers();
        }
    }

    private void PlaceFollowers()
    {
        foreach (OverlayLayoutItem item in Items.Where(i => i.Following && i.Follow is not null))
        {
            (double x, double y) = item.Follow!(Items[0].Rect);
            LayoutRect wanted = item.Rect with { X = x, Y = y };
            item.Rect = Clamp(wanted, ScreenOf(Items[0].Rect));
        }
    }

    /// <summary>중심이 들어 있는 모니터. 어디에도 없으면 가장 가까운 모니터.</summary>
    public LayoutRect ScreenOf(LayoutRect r) => _screens.MinBy(s =>
    {
        double dx = Math.Max(0, Math.Max(s.X - r.CenterX, r.CenterX - s.Right));
        double dy = Math.Max(0, Math.Max(s.Y - r.CenterY, r.CenterY - s.Bottom));
        return (dx * dx) + (dy * dy);
    });

    private static LayoutRect Clamp(LayoutRect r, LayoutRect screen) => r with
    {
        X = Math.Clamp(r.X, screen.X, Math.Max(screen.X, screen.Right - r.W)),
        Y = Math.Clamp(r.Y, screen.Y, Math.Max(screen.Y, screen.Bottom - r.H)),
    };
}

/// <summary>이름표 자리. 다른 견본이나 먼저 놓인 이름표를 가리지 않는 쪽을 고른다.</summary>
public static class OverlayTag
{
    public const double Gap = 6;

    /// <param name="avoid">가리면 안 되는 사각형(다른 견본, 이미 놓은 이름표).</param>
    /// <param name="belowFirst">아래쪽부터 본다(고른 견본의 좌표 칸).</param>
    public static LayoutRect Place(LayoutRect item, double w, double h, IReadOnlyList<LayoutRect> avoid, LayoutRect screen, bool belowFirst = false)
    {
        var above = new LayoutRect(item.X, item.Y - h - Gap, w, h);
        var below = new LayoutRect(item.X, item.Bottom + Gap, w, h);
        LayoutRect[] order =
        [
            belowFirst ? below : above,
            belowFirst ? above : below,
            new(item.Right + Gap, item.Y, w, h),
            new(item.X - w - Gap, item.Y, w, h),
        ];
        foreach (LayoutRect at in order)
        {
            if (screen.Contains(at) && !avoid.Any(at.Intersects))
            {
                return at;
            }
        }

        // 자리가 없으면 자기 견본 안에 둔다 — 남의 견본을 가리는 것보다 낫다.
        return new LayoutRect(item.X, belowFirst ? Math.Max(item.Y, item.Bottom - h) : item.Y, w, h);
    }
}
