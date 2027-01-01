using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WaffleMeter.App.Wpf;

/// <summary>돋보기와 지우기 단추가 달린 검색칸.</summary>
public partial class SearchField : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(SearchField),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((SearchField)d).Mark()));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint), typeof(string), typeof(SearchField), new PropertyMetadata(string.Empty));

    public SearchField()
    {
        InitializeComponent();
        // 한글을 조합하는 도중에는 글자가 확정될 때까지 바인딩이 안 움직일 수 있다. 조합 갱신도 직접 듣는다.
        TextCompositionManager.AddPreviewTextInputUpdateHandler(Box, (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input,
            () => Box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource()));
        Box.TextChanged += (_, _) => Mark();
        Mark();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>비었을 때 보일 말. 화면 낭독기도 이 이름으로 읽는다.</summary>
    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public void Clear() => Box.Clear();

    private void Mark()
    {
        bool empty = Box.Text.Length == 0;
        HintText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnClear(object sender, RoutedEventArgs e) => Clear();
}
