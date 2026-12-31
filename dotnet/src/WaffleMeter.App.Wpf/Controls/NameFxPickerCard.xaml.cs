using System.Windows;
using System.Windows.Controls;

namespace WaffleMeter.App.Wpf.Controls;

public partial class NameFxPickerCard : UserControl
{
    public NameFxPickerCard() => InitializeComponent();

    private NameFxPickerViewModel? Picker => DataContext as NameFxPickerViewModel;

    private void OnPickEffect(object sender, RoutedEventArgs e) => Picker?.PickEffect(((NameFxChip)((FrameworkElement)sender).DataContext).Id);

    private void OnPickGauge(object sender, RoutedEventArgs e) => Picker?.PickGauge(((NameFxChip)((FrameworkElement)sender).DataContext).Id);

    private void OnRevert(object sender, RoutedEventArgs e) => Picker?.Revert();

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (Picker is { } picker)
        {
            await picker.ApplyAsync();
        }
    }
}
