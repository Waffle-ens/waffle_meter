using System.Windows;
using System.Windows.Controls;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf.Controls;

/// <summary>
/// 신청 카드의 첫 줄. 자식은 순서대로 아이콘, 닉네임, 등급 칩, 전투력 칩이다. 자리가 모자라면 등급 칩이 닉네임
/// 아래 줄로 내려간다 — 칩 둘이 폭을 다 가져가면 닉네임 자리가 0 이 된다.
/// </summary>
public sealed class ApplicantNamePanel : Panel
{
    private const double LineGap = 4;
    private bool _below;

    protected override Size MeasureOverride(Size available)
    {
        if (InternalChildren.Count != 4)
        {
            return default;
        }

        (UIElement icon, UIElement name, UIElement tier, UIElement power) = Parts();
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(free);
        }

        double wanted = name.DesiredSize.Width;
        _below = ApplicantNameRow.TierBelow(available.Width, icon.DesiredSize.Width, wanted, tier.DesiredSize.Width, power.DesiredSize.Width);
        double beside = icon.DesiredSize.Width + power.DesiredSize.Width + (_below ? 0 : tier.DesiredSize.Width);
        name.Measure(new Size(Math.Max(0, available.Width - beside), double.PositiveInfinity));
        double line = Math.Max(Math.Max(icon.DesiredSize.Height, name.DesiredSize.Height), power.DesiredSize.Height);
        double height = _below ? line + LineGap + tier.DesiredSize.Height : Math.Max(line, tier.DesiredSize.Height);
        return new Size(double.IsInfinity(available.Width) ? beside + wanted : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count != 4)
        {
            return final;
        }

        (UIElement icon, UIElement name, UIElement tier, UIElement power) = Parts();
        double line = Math.Max(Math.Max(icon.DesiredSize.Height, name.DesiredSize.Height), power.DesiredSize.Height);
        double first = _below ? line : final.Height;
        double left = icon.DesiredSize.Width, right = final.Width - power.DesiredSize.Width;
        icon.Arrange(new Rect(0, 0, left, first));
        power.Arrange(new Rect(Math.Max(left, right), 0, power.DesiredSize.Width, first));
        if (_below)
        {
            // 칩의 왼쪽 여백(옆 칸과의 간격)은 줄 첫머리에서 필요 없다.
            double margin = (tier as FrameworkElement)?.Margin.Left ?? 0;
            tier.Arrange(new Rect(left - margin, line + LineGap, tier.DesiredSize.Width, tier.DesiredSize.Height));
        }
        else
        {
            right -= tier.DesiredSize.Width;
            tier.Arrange(new Rect(Math.Max(left, right), 0, tier.DesiredSize.Width, first));
        }

        name.Arrange(new Rect(left, 0, Math.Max(0, right - left), first));
        return final;
    }

    private (UIElement Icon, UIElement Name, UIElement Tier, UIElement Power) Parts() =>
        (InternalChildren[0], InternalChildren[1], InternalChildren[2], InternalChildren[3]);
}
