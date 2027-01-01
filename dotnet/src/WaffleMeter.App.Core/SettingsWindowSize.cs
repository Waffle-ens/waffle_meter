namespace WaffleMeter.App.Core;

/// <summary>설정 창을 열 때의 크기.</summary>
public static class SettingsWindowSize
{
    public const double DefaultWidth = 1200;
    public const double DefaultHeight = 900;

    /// <summary>크기를 저장하는 키. 종전 <c>settingsWidth</c>·<c>settingsHeight</c> 는 읽지 않는다 — 구성이 다른 옛 창에서
    /// 정한 크기라, 바뀐 창은 모두 기본 크기로 한 번 열고 그 뒤에 직접 정한 크기만 남긴다.</summary>
    public const string WidthKey = "settingsWindowWidth";
    public const string HeightKey = "settingsWindowHeight";

    /// <summary>창을 이보다 좁히면 왼쪽 탐색이 아이콘만 남는다.</summary>
    public const double NarrowBelow = 760;

    /// <param name="saved">저장된 크기. 없거나 읽지 못했으면 <c>null</c>.</param>
    /// <param name="work">창이 뜰 모니터의 작업 영역. 기본 크기만 여기에 맞춘다. 직접 정한 크기는 그대로 둔다.</param>
    public static (double Width, double Height) Resolve(
        (double Width, double Height)? saved, (double Width, double Height) min, (double Width, double Height) work)
    {
        if (saved is { } s && s.Width >= min.Width && s.Height >= min.Height)
        {
            return s;
        }

        return (Math.Clamp(DefaultWidth, min.Width, Math.Max(min.Width, work.Width)),
            Math.Clamp(DefaultHeight, min.Height, Math.Max(min.Height, work.Height)));
    }
}
