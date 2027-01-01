namespace WaffleMeter.App.Core;

/// <summary>설정 창을 열 때의 크기.</summary>
public static class SettingsWindowSize
{
    public const double DefaultWidth = 1200;
    public const double DefaultHeight = 800;

    /// <summary>종전 기본 크기. 창은 열리기만 해도 크기를 저장하므로, 저장된 값이 정확히 이 크기면 직접 정한 것이 아니다.</summary>
    private const double OldDefaultWidth = 760;
    private const double OldDefaultHeight = 560;

    /// <summary>창을 이보다 좁히면 왼쪽 탐색이 아이콘만 남는다.</summary>
    public const double NarrowBelow = 760;

    /// <param name="saved">저장된 크기. 없거나 읽지 못했으면 <c>null</c>.</param>
    /// <param name="work">창이 뜰 모니터의 작업 영역. 기본 크기만 여기에 맞춘다. 직접 정한 크기는 그대로 둔다.</param>
    public static (double Width, double Height) Resolve(
        (double Width, double Height)? saved, (double Width, double Height) min, (double Width, double Height) work)
    {
        if (saved is { } s && s.Width >= min.Width && s.Height >= min.Height && s != (OldDefaultWidth, OldDefaultHeight))
        {
            return s;
        }

        return (Math.Clamp(DefaultWidth, min.Width, Math.Max(min.Width, work.Width)),
            Math.Clamp(DefaultHeight, min.Height, Math.Max(min.Height, work.Height)));
    }
}
