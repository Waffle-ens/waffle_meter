using System.Windows;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 「표시·색상 초기화」와 섹션 초기화의 확인 단계. 바로 적용·저장되는 동작이라, 무엇이 바뀌고 무엇이 남는지를 먼저 보여 준다.
/// 바뀔 것이 없으면 확인 버튼 없이 그 사실만 알린다.
/// </summary>
public partial class ResetDisplayDialog : Window
{
    /// <param name="section">섹션 하나만 되돌릴 때 그 이름.</param>
    public ResetDisplayDialog(IReadOnlyList<string> changes, string? section = null)
    {
        InitializeComponent();
        bool any = changes.Count > 0;
        KeptPanel.Visibility = section is null ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = section is not null ? $"'{section}' 설정을 기본값으로 되돌릴까요?"
            : any
            ? "미터의 표시 형식·크기·색을 기본값으로 되돌릴까요?"
            : "표시 형식·크기·색이 이미 모두 기본값입니다.";
        Changes.ItemsSource = changes;
        ChangesPanel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.Content = $"{changes.Count}개 되돌리기";
        ConfirmButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = any ? "취소" : "닫기";
        Loaded += (_, _) => CancelButton.Focus(); // Enter 연타로 초기화되지 않게
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
