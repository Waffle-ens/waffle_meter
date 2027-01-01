using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf.Controls;

/// <summary>A labelled color swatch that opens a <see cref="ColorPickerControl"/> popup; two-way bindable
/// <see cref="Color"/> string (hex or rgba()).</summary>
public partial class ColorSwatchButton : UserControl
{
    public ColorSwatchButton()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateChip();
    }

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(string), typeof(ColorSwatchButton),
        new FrameworkPropertyMetadata("#ffffff", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnColorChanged));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ColorSwatchButton), new PropertyMetadata(null, OnColorChanged));

    private static readonly DependencyPropertyKey CaptionKey = DependencyProperty.RegisterReadOnly(
        nameof(Caption), typeof(string), typeof(ColorSwatchButton), new PropertyMetadata(string.Empty));

    private static readonly DependencyPropertyKey ChipBrushKey = DependencyProperty.RegisterReadOnly(
        nameof(ChipBrush), typeof(Brush), typeof(ColorSwatchButton), new PropertyMetadata(Brushes.White));

    public string Color
    {
        get => (string)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>색 칸 옆에 쓸 이름. 정하지 않으면 지금 색의 값(#RRGGBB)을 쓰고, 빈 글이면 색 칸만 그린다.</summary>
    public string? Label
    {
        get => (string?)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Caption => (string)GetValue(CaptionKey.DependencyProperty);

    public Brush ChipBrush => (Brush)GetValue(ChipBrushKey.DependencyProperty);

    private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ColorSwatchButton)d).UpdateChip();

    private void OnSwatchClick(object sender, RoutedEventArgs e) =>
        PickerPopup.IsOpen = !PickerPopup.IsOpen;

    private void UpdateChip()
    {
        Color color = ColorString.TryParse(Color, out ColorRgba c)
            ? System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B)
            : Colors.White;
        string hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        SetValue(ChipBrushKey, new SolidColorBrush(color));
        SetValue(CaptionKey, Label ?? hex);
        string name = AutomationProperties.GetName(this);
        AutomationProperties.SetName(SwatchButton, string.Join(' ', new[] { name, string.IsNullOrEmpty(Label) ? null : Label, hex }.Where(s => !string.IsNullOrEmpty(s))));
    }
}
