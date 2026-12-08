using System.Windows;
using System.Windows.Media.Animation;

namespace WaffleMeter.App.Wpf;

/// <summary>The auto-update toast (bottom-right). Reuses <see cref="OverlayPanelWindow"/> windowing +
/// its ✕ close (CloseRequested); adds a 지금 재시작 action. Enters/leaves with the same motion as the alarm stack
/// (<see cref="ToastMotion"/>) so the two toasts feel like one family.</summary>
public partial class UpdateToast : OverlayPanelWindow
{
    private bool _leaving;

    /// <summary>Raised when the user clicks 지금 재시작 (App calls UpdateService.ApplyAndRestart).</summary>
    public event Action? RestartRequested;

    public UpdateToast()
    {
        InitializeComponent();
    }

    /// <summary>Slide up from just below its spot (it lives at the bottom of the screen) and fade in.</summary>
    protected override void OnPresented()
    {
        _leaving = false;
        ToastMotion.PlayEnter(Card, CardShift, ToastMotion.EnterOffset);
    }

    /// <summary>Fade out, then park. A second ✕ while fading is ignored; a Present during the fade wins (the
    /// enter animation replaces the fade and the pending park is dropped).</summary>
    public void DismissAnimated()
    {
        if (_leaving || DiagParked)
        {
            return;
        }

        _leaving = true;
        var fade = new DoubleAnimation(Card.Opacity, 0, ToastMotion.Exit) { EasingFunction = ToastMotion.EaseOut };
        fade.Completed += (_, _) =>
        {
            if (_leaving)
            {
                _leaving = false;
                Park();
            }
        };
        Card.BeginAnimation(OpacityProperty, fade);
    }

    private void OnRestart(object sender, RoutedEventArgs e) => RestartRequested?.Invoke();
}
