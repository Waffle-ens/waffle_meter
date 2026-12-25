using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WaffleMeter.App.Wpf.Controls;

/// <summary>전투력과 수치 열을 먼저 확보하고, 긴 닉네임은 남은 폭 안에서만 흐르게 한다.</summary>
public sealed class MeterRowPanel : Panel
{
    private const double PowerGap = 11;
    private const double Gap = 4;
    private const string GuaranteedName = "가나다라마바"; // 한글 여섯 글자까지는 스크롤 없이 보인다.
    private Rect _identity, _power, _tier, _values;
    private double _identityScale;
    private (FontFamily Family, FontWeight Weight, double Size, double Width) _guaranteed;

    // 행 컨테이너는 재사용된다. 앞사람의 좁은 폭으로 제약된 자식은 이름이 길어져도 DesiredSize가 그대로라
    // 부모에 알리지 않는다. 그래서 행이나 레이아웃이 바뀌면 패널이 직접 자연 폭부터 다시 잰다.
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(object), typeof(MeterRowPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, OnContentChanged));

    public static readonly DependencyProperty RowLayoutProperty = DependencyProperty.Register(
        nameof(RowLayout), typeof(object), typeof(MeterRowPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, OnContentChanged));

    public object? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public object? RowLayout
    {
        get => GetValue(RowLayoutProperty);
        set => SetValue(RowLayoutProperty, value);
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // Viewbox는 내용을 늘 무한 폭으로 재므로, 안쪽 묶음을 직접 무효화해야 새 전투력 글자가 반영된다.
        foreach (UIElement child in ((MeterRowPanel)d).InternalChildren)
        {
            if (child is Viewbox { Child: { } content }) content.InvalidateMeasure();
        }
    }

    /// <summary>실제 닉네임 글꼴로 잰 한글 여섯 글자의 폭.</summary>
    private double GuaranteedNameWidth(TextBlock name)
    {
        if (!Equals(_guaranteed.Family, name.FontFamily) || _guaranteed.Weight != name.FontWeight || _guaranteed.Size != name.FontSize)
        {
            var probe = new TextBlock
            {
                Text = GuaranteedName, FontFamily = name.FontFamily, FontWeight = name.FontWeight, FontSize = name.FontSize,
            };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _guaranteed = (name.FontFamily, name.FontWeight, name.FontSize, Math.Ceiling(probe.DesiredSize.Width));
        }
        return _guaranteed.Width;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 4) return default;
        var identity = InternalChildren[0];
        var power = InternalChildren[1];
        var tier = InternalChildren[2];
        var values = InternalChildren[3];

        // 이름의 글자 수 대신 실제 폰트·서버 표시를 포함한 자연 폭을 사용한다.
        var natural = new Size(double.PositiveInfinity, double.PositiveInfinity);
        identity.Measure(natural);
        power.Measure(natural);
        tier.Measure(natural);
        double nameWidth = Math.Ceiling(identity.DesiredSize.Width);
        double powerWidth = Math.Ceiling(power.DesiredSize.Width);
        double badgeWidth = Math.Ceiling(tier.DesiredSize.Width);
        double width = double.IsInfinity(availableSize.Width)
            ? (nameWidth + PowerGap + powerWidth + badgeWidth + Gap * 2) / 0.45
            : Math.Floor(availableSize.Width);

        // DPS가 갱신될 때마다 행이 움직이지 않도록 수치 열의 폭과 배지 중심을 고정한다.
        double valuesWidth = Math.Ceiling(width * 0.37);
        double badgeX = badgeWidth > 0
            ? Math.Min(width - valuesWidth - badgeWidth - Gap, Math.Round(width * 0.515 - badgeWidth / 2))
            : width - valuesWidth;
        // 무대에서는 이름 크기는 고정이지만 서버와 전투력은 행 높이를 따른다.
        // 문자열 길이와 무관하게 서버 옆에 한글 여섯 글자 폭이 있어야 한 줄을 쓴다.
        double fontSize = TextElement.GetFontSize(this);
        double minIdentity = identity is Grid { Children: [NicknameMarquee { Child: TextBlock name }, var server] }
            ? Math.Ceiling(server.DesiredSize.Width) + GuaranteedNameWidth(name)
            : 6 * fontSize;
        double minPowerWidth = Math.Ceiling(powerWidth * 0.9);
        double powerSpace = powerWidth > 0 ? minPowerWidth + Gap : 0;
        _identityScale = 1;
        if (width >= Math.Max(324, 23 * fontSize) && badgeX - Gap - powerSpace >= minIdentity)
        {
            // 간격과 전투력 폭(최대 10%)만 먼저 줄인다. 서버명은 Identity의 Auto 열이라
            // 남은 폭보다 이름이 길어도 닉네임만 스크롤되고 나머지 열은 움직이지 않는다.
            double nameLimit = badgeX - Gap;
            double powerX = 0;
            if (powerWidth > 0)
            {
                powerWidth = Math.Clamp(nameLimit - nameWidth - Gap, minPowerWidth, powerWidth);
                powerX = Math.Min(nameWidth + PowerGap, nameLimit - powerWidth);
                nameLimit = powerX - Gap;
                power.Measure(new Size(powerWidth, double.PositiveInfinity));
            }
            nameWidth = Math.Clamp(nameLimit, 0, nameWidth);
            identity.Measure(new Size(nameWidth, double.PositiveInfinity));
            values.Measure(new Size(valuesWidth, double.PositiveInfinity));
            double height = Math.Max(Math.Max(identity.DesiredSize.Height, power.DesiredSize.Height),
                Math.Max(tier.DesiredSize.Height, values.DesiredSize.Height));
            _identity = new Rect(0, 0, nameWidth, height);
            _power = new Rect(powerX, 0, powerWidth, height);
            _tier = new Rect(badgeX, 0, badgeWidth, height);
            _values = new Rect(width - valuesWidth, 0, valuesWidth, height);
            return new Size(width, height);
        }

        // 좁은 창에서는 첫 줄에 이름·서버와 배지, 다음 줄에 전투력과 수치를 놓는다.
        // 아주 좁을 때는 배지도 다음 줄로 내려 이름에 한 줄 전체 폭을 준다.
        bool extraLine = badgeWidth > 0 && width < Math.Max(180, minIdentity + Gap + badgeWidth);
        double nameSpace = extraLine || badgeWidth == 0 ? width : Math.Max(0, width - badgeWidth - Gap);
        // 최소 폭 분리창 + 최대 배율에서도 여섯 글자가 잘리지 않도록
        // 이 경우만 이름과 서버를 함께 축소한다. 축척은 이름 길이에 의존하지 않는다.
        double identityWidth = Math.Max(nameSpace, minIdentity);
        _identityScale = nameSpace / identityWidth;
        identity.Measure(new Size(identityWidth, double.PositiveInfinity));
        double nameHeight = Math.Ceiling(identity.DesiredSize.Height * _identityScale);
        double first = extraLine ? nameHeight : Math.Max(nameHeight, tier.DesiredSize.Height);
        _identity = new Rect(0, (first - nameHeight) / 2, identityWidth, identity.DesiredSize.Height);

        double second = 0;
        if (extraLine)
        {
            badgeWidth = Math.Min(badgeWidth, powerWidth > 0 ? width * 0.5 : width);
            powerWidth = Math.Min(powerWidth, Math.Max(0, width - badgeWidth - Gap));
            tier.Measure(new Size(badgeWidth, double.PositiveInfinity));
            power.Measure(new Size(powerWidth, double.PositiveInfinity));
            second = Math.Max(power.DesiredSize.Height, tier.DesiredSize.Height);
            _tier = new Rect(width - badgeWidth, first, badgeWidth, second);
            valuesWidth = width;
        }
        else
        {
            _tier = new Rect(width - badgeWidth, 0, badgeWidth, first);
            powerWidth = Math.Min(powerWidth, width * 0.4);
            power.Measure(new Size(powerWidth, double.PositiveInfinity));
            valuesWidth = Math.Min(width - powerWidth - Gap, Math.Max(valuesWidth, 150));
        }
        valuesWidth = Math.Max(0, valuesWidth);
        values.Measure(new Size(valuesWidth, double.PositiveInfinity));
        double last = extraLine ? values.DesiredSize.Height : Math.Max(values.DesiredSize.Height, power.DesiredSize.Height);
        _power = new Rect(0, first, powerWidth, extraLine ? second : last);
        _values = new Rect(width - valuesWidth, first + second, valuesWidth, last);
        return new Size(width, first + second + last);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 4)
        {
            var identity = InternalChildren[0];
            if (identity.RenderTransform.Value.M11 != _identityScale)
            {
                identity.RenderTransform = _identityScale == 1
                    ? Transform.Identity
                    : new ScaleTransform(_identityScale, _identityScale);
            }
            identity.Arrange(_identity);
            InternalChildren[1].Arrange(_power);
            InternalChildren[2].Arrange(_tier);
            InternalChildren[3].Arrange(_values);
        }
        return finalSize;
    }
}
