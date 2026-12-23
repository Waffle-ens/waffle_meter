using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WaffleMeter.App.Wpf.Controls;

/// <summary>이름을 한 줄로 측정하고, 넘치는 거리만큼 글자만 왕복한다.</summary>
public sealed class NicknameMarquee : Decorator
{
    private const double Speed = 24; // DIP/s
    private const double Pause = 1.5;
    private string? _name;
    private double _distance;
    private double _viewport;
    private TranslateTransform? _offset;
    private TranslateTransform? _fade;

    public static readonly DependencyProperty ScrollEnabledProperty = DependencyProperty.Register(
        nameof(ScrollEnabled), typeof(bool), typeof(NicknameMarquee),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public bool ScrollEnabled
    {
        get => (bool)GetValue(ScrollEnabledProperty);
        set => SetValue(ScrollEnabledProperty, value);
    }

    public NicknameMarquee()
    {
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) InvalidateArrange();
            else Stop();
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null) return default;
        Child.Measure(ScrollEnabled ? new Size(double.PositiveInfinity, availableSize.Height) : availableSize);
        return new Size(Math.Min(availableSize.Width, Child.DesiredSize.Width), Child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is not TextBlock text) return finalSize;
        double width = Math.Max(text.DesiredSize.Width, finalSize.Width);
        text.Arrange(new Rect(0, 0, width, finalSize.Height));

        double distance = width - finalSize.Width;
        if (!IsVisible || !ScrollEnabled || finalSize.Width <= 0 || distance < 0.5)
        {
            Stop();
        }
        else if (_name != text.Text || _viewport != finalSize.Width || Math.Abs(distance - _distance) >= 0.5)
        {
            // 전투 갱신마다 RowViewModel이 바뀌어도 이름과 실제 폭이 같으면 계속 움직인다.
            _name = text.Text;
            _distance = distance;
            _viewport = finalSize.Width;
            _offset ??= new TranslateTransform();
            text.RenderTransform = _offset;
            double travel = Math.Max(0.6, distance / Speed);
            _offset.BeginAnimation(TranslateTransform.XProperty, Slide(-distance, travel));

            // 가려진 쪽 끝만 부드럽게 처리한다. 양 끝에서 멈췄을 때 첫 글자와 끝 글자는 선명하게 남는다.
            const double edge = 8;
            double stop = edge / (finalSize.Width + edge);
            _fade ??= new TranslateTransform();
            OpacityMask = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(-edge, 0),
                EndPoint = new Point(finalSize.Width, 0),
                GradientStops =
                {
                    new GradientStop(Colors.Transparent, 0),
                    new GradientStop(Colors.Black, stop),
                    new GradientStop(Colors.Black, 1 - stop),
                    new GradientStop(Colors.Transparent, 1),
                },
                Transform = _fade,
            };
            _fade.BeginAnimation(TranslateTransform.XProperty, Slide(edge, travel));
        }
        return finalSize;
    }

    private static DoubleAnimationUsingKeyFrames Slide(double to, double travel)
    {
        var slide = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever,
            KeyFrames =
            {
                Frame(0, 0),
                Frame(0, Pause),
                Frame(to, Pause + travel),
                Frame(to, 2 * Pause + travel),
                Frame(0, 2 * (Pause + travel)),
            },
        };
        Timeline.SetDesiredFrameRate(slide, 24);
        slide.Freeze();
        return slide;
    }

    private static LinearDoubleKeyFrame Frame(double x, double seconds) =>
        new(x, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)));

    private void Stop()
    {
        if (_name is null) return;
        _offset?.BeginAnimation(TranslateTransform.XProperty, null);
        _fade?.BeginAnimation(TranslateTransform.XProperty, null);
        OpacityMask = null;
        _name = null;
    }
}
