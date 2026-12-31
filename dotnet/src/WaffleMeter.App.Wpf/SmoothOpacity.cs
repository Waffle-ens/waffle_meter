using System.Windows;
using System.Windows.Media.Animation;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 투명도를 값이 바뀔 때마다 짧게 이어 그린다. <c>UIElement.Opacity</c> 에 직접 묶으면 툭 바뀐다.
/// <para>창(<c>Window.Opacity</c>)에는 쓰지 마라 — 그 값의 주인은 자동 숨김(Present/Fade)이다.</para>
/// </summary>
public static class SmoothOpacity
{
    private static readonly Duration Span = TimeSpan.FromMilliseconds(180);

    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(double), typeof(SmoothOpacity), new PropertyMetadata(1.0, OnTargetChanged));

    public static double GetTarget(DependencyObject o) => (double)o.GetValue(TargetProperty);

    public static void SetTarget(DependencyObject o, double value) => o.SetValue(TargetProperty, value);

    private static void OnTargetChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement element)
        {
            return;
        }

        double to = (double)e.NewValue;
        if (!element.IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = to;
            return;
        }

        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, Span)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });
    }
}
