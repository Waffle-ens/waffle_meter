using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// The party join-request overlay panel. Reuses the <see cref="OverlayPanelWindow"/> windowing and adds
/// a 250ms timer (running only while presented) that drives the per-row countdown via
/// <see cref="JoinRequestViewModel.Tick"/>.
/// </summary>
public partial class JoinRequestPanel : OverlayPanelWindow
{
    private readonly DispatcherTimer _ticker;
    private JoinRequestViewModel? _vm;
    private IntPtr _foregroundBeforeMemo;
    private bool _memoFocusHeld;
    private bool _hotkeysSuspended;

    /// <summary>Raised when the ⚙ button is clicked (App opens the skill-settings flyout).</summary>
    public event Action? SettingsRequested;

    /// <summary>Each 250ms beat, before the rows repaint. The App uses it to let <c>JoinRequestStore</c> apply
    /// a 0x9709 whose matching admit never showed up — the store has no clock of its own and this timer is
    /// already running whenever a card can be on screen.</summary>
    public event Action? Heartbeat;

    public JoinRequestPanel()
    {
        InitializeComponent();
        _ticker = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _ticker.Tick += (_, _) =>
        {
            Heartbeat?.Invoke();
            (DataContext as JoinRequestViewModel)?.Tick();
        };
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.MemoEditEnded -= OnMemoEditEnded;
            }

            _vm = DataContext as JoinRequestViewModel;
            if (_vm is not null)
            {
                _vm.MemoEditEnded += OnMemoEditEnded;
            }
        };
        // 바깥을 클릭했다 = 입력 끝. 포그라운드는 사용자가 방금 고른 곳이니 되돌리지 않는다.
        Deactivated += (_, _) =>
        {
            _foregroundBeforeMemo = IntPtr.Zero;
            _vm?.CommitMemo();
        };
    }

    protected override void OnPresented() => _ticker.Start();

    protected override void OnParked()
    {
        _ticker.Stop();
        _vm?.CommitMemo();
    }

    // ---- 신청자 메모 입력 ----
    // 이 창은 NOACTIVATE 라 평소에는 글자를 못 받는다. 메모를 쓰는 동안만 풀고(MemoOverlayPanel 과 같은 방식),
    // 끝나면 게임에 포그라운드를 돌려준다. 저장과 카드 유지는 뷰모델이 한다.

    /// <summary>입력 중인 메모를 지금 저장한다. 종료·업데이트 재시작 직전에 App 이 부른다.</summary>
    public void CommitPendingMemo() => _vm?.CommitMemo();

    private void OnMemoButton(object sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm || (sender as FrameworkElement)?.DataContext is not JoinRequestRowViewModel row)
        {
            return;
        }

        IntPtr foreground = GetForegroundWindow();
        IntPtr own = new WindowInteropHelper(this).Handle;
        if (!vm.BeginMemo(row))
        {
            return;
        }

        if (foreground != own)
        {
            _foregroundBeforeMemo = foreground;
        }

        _memoFocusHeld = true;
        SetActivatable(true);
        if (!Activate())
        {
            vm.CommitMemo(); // 키보드를 못 받으면 바깥 클릭으로도 끝나지 않는 입력 상자가 남는다
        }
    }

    private void OnMemoEditEnded()
    {
        ResumeHotkeys();
        if (!_memoFocusHeld)
        {
            return;
        }

        _memoFocusHeld = false;
        IntPtr previous = _foregroundBeforeMemo;
        _foregroundBeforeMemo = IntPtr.Zero;
        bool ownForeground = GetForegroundWindow() == new WindowInteropHelper(this).Handle;
        Keyboard.ClearFocus();
        SetActivatable(false);
        if (ownForeground && previous != IntPtr.Zero && IsWindow(previous))
        {
            SetForegroundWindow(previous);
        }
    }

    // 상자가 보이게 될 때와 카드 순서가 바뀌어 다시 붙을 때 모두 포커스를 준다.
    private void OnMemoBoxShown(object sender, DependencyPropertyChangedEventArgs e) => FocusMemoBox(sender as TextBox);

    private void OnMemoBoxLoaded(object sender, RoutedEventArgs e) => FocusMemoBox(sender as TextBox);

    private void FocusMemoBox(TextBox? box)
    {
        if (box is null || !box.IsVisible)
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (!box.IsVisible || box.IsKeyboardFocusWithin)
            {
                return;
            }

            box.Focus();
            Keyboard.Focus(box);
            box.CaretIndex = box.Text.Length;
            box.BringIntoView();
        }, DispatcherPriority.Input);
    }

    // Enter·Esc 모두 저장이다 — 메모 창의 Esc 가 저장이라, 여기서만 취소면 적던 글이 사라진다.
    private void OnMemoKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            _vm?.CommitMemo();
            e.Handled = true;
        }
    }

    private void OnMemoGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_hotkeysSuspended)
        {
            _hotkeysSuspended = true;
            HotkeyCaptureBox.SuspendGlobalHotkeys?.Invoke(true);
        }
    }

    private void OnMemoLostFocus(object sender, KeyboardFocusChangedEventArgs e) => ResumeHotkeys();

    private void ResumeHotkeys()
    {
        if (_hotkeysSuspended)
        {
            _hotkeysSuspended = false;
            HotkeyCaptureBox.SuspendGlobalHotkeys?.Invoke(false);
        }
    }

    /// <summary>입력 중에는 Alt+F4 가 게임이 아니라 이 창으로 온다. 닫히면 이 세션 내내 신청 패널이 사라지므로
    /// 입력만 끝낸다. 앱 종료 경로의 닫기는 WPF 가 취소를 무시한다.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm?.EditingRow is not null)
        {
            e.Cancel = true;
            _vm.CommitMemo();
        }

        base.OnClosing(e);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    private void OnSettingsButton(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
}
