using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 토스트(알림 스택·업데이트 토스트) 공용 모션 값. 두 토스트가 같은 리듬으로 들고 나게 한 곳에 둔다.
/// <para>등장 180ms ease-out(페이드 + 8px 미끄럼), 퇴장 160ms(페이드), 자리 이동 200ms ease-out. 퇴장이 등장보다
/// 짧은 건 의도다 — 사라지는 것은 시선을 붙잡을 이유가 없다.</para>
/// <para>⚠️ 창 자체의 <c>Opacity</c> 는 애니메이션하지 않는다. <see cref="OverlayPanelWindow.Present"/>/<c>Park</c> 가
/// 그 값을 직접 쓰는데, 애니메이션이 HoldEnd 로 값을 쥐고 있으면 Park 의 0 이 가려져 숨겨야 할 창이 남는다.
/// 그래서 항상 창 안의 내용 요소를 움직인다.</para>
/// </summary>
internal static class ToastMotion
{
    public static readonly Duration Enter = new(TimeSpan.FromMilliseconds(180));
    public static readonly Duration Exit = new(TimeSpan.FromMilliseconds(160));
    public static readonly Duration Reflow = new(TimeSpan.FromMilliseconds(200));
    public const double EnterOffset = 8;

    public static readonly IEasingFunction EaseOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>요소 하나를 <paramref name="from"/> → <paramref name="to"/> 로. 끝난 클럭은 끝값을 쥔 채 프레임을
    /// 더 요청하지 않으므로 일부러 걷어 내지 않는다 — Completed 에서 걷으면 그 사이 새로 건 애니메이션까지
    /// 함께 끊긴다(리플로가 리플로를 끊는 경우).</summary>
    public static void Animate(IAnimatable target, DependencyProperty property, double from, double to, Duration duration)
    {
        // 바탕값을 시작값으로 먼저 깐다. 새 클럭은 첫 틱 전까지 바탕값을 보이므로, 이게 없으면 리플로 첫 프레임에
        // 카드가 새 자리로 한 번 튀었다가 옛 자리로 돌아와 미끄러진다.
        ((DependencyObject)target).SetValue(property, from);
        var anim = new DoubleAnimation(from, to, duration) { EasingFunction = EaseOut };
        target.BeginAnimation(property, anim);
    }

    /// <summary>등장: 투명 + <paramref name="offsetY"/> 만큼 비켜난 자리에서 제자리로.</summary>
    public static void PlayEnter(UIElement element, TranslateTransform shift, double offsetY)
    {
        Animate(element, UIElement.OpacityProperty, 0, 1, Enter);
        Animate(shift, TranslateTransform.YProperty, offsetY, 0, Enter);
    }

    private static IEasingFunction Frozen(EasingFunctionBase e)
    {
        e.Freeze();
        return e;
    }
}
