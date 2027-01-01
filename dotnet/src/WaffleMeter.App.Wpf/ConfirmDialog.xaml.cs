using System.Windows;

namespace WaffleMeter.App.Wpf;

/// <summary>되돌릴 수 없는 일을 하기 전에 묻는 창.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string heading, string body, string confirm)
    {
        InitializeComponent();
        Heading.Text = heading;
        Body.Text = body;
        ConfirmButton.Content = confirm;
        Loaded += (_, _) => CancelButton.Focus(); // Enter 연타로 넘어가지 않게
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
