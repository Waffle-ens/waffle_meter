using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 전투 기록 패널. 왼쪽 목록에서 고르면 오른쪽에 그 전투가 보인다. 창 규약은 <see cref="OverlayPanelWindow"/> 그대로라
/// 평소에는 키보드를 받지 않는다 — 검색칸을 누르면 그때만 창을 활성화하고, 바깥을 누르거나 Esc 로 나오면 되돌린다
/// (메모의 오버레이 안 편집과 같은 방식).
/// </summary>
public partial class HistoryPanel : OverlayPanelWindow
{
    private bool _typing;
    private bool _hotkeysSuspended;
    private IntPtr _foregroundBefore;

    public HistoryPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is BattleHistoryViewModel { Web: { } web })
            {
                web.PeriodsReset += () => PeriodPills.Items.Refresh();
            }

            if (e.NewValue is BattleHistoryViewModel vm)
            {
                vm.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName is nameof(vm.Selected) or null)
                    {
                        PartyScroll.ScrollToTop();
                    }
                };
            }
        };
        // 바깥을 눌러 포커스가 넘어갔다. 포그라운드는 이미 사용자가 고른 곳이라 되돌리지 않는다.
        Deactivated += (_, _) => EndTyping(restoreForeground: false, deactivated: true);
    }

    private BattleHistoryViewModel? Vm => DataContext as BattleHistoryViewModel;

    /// <summary>고른 줄이 보이게 한다. 패널을 연 뒤에 부른다.</summary>
    public void RevealSelected() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (List.SelectedItem is { } row)
        {
            List.ScrollIntoView(row);
        }
    });

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e) => Vm?.ShowOnMeter();

    private void OnShow(object sender, RoutedEventArgs e) => Vm?.ShowOnMeter();

    private void OnMyDetail(object sender, RoutedEventArgs e) => Vm?.OpenDetail();

    private void OnReplay(object sender, RoutedEventArgs e) => Vm?.OpenReplay();

    private void OnFooterAction(object sender, RoutedEventArgs e) => Vm?.RunFooterAction();

    private void OnPeriod(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as WebBattlesPeriod)?.Pick();

    private void OnPartyRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BattlePartyLine line })
        {
            Vm?.OpenDetail(line.Row.Uid);
        }
    }

    /// <summary>마지막 줄의 바탕(내 줄)이 카드의 둥근 모서리 밖으로 나가지 않게 자른다. 위쪽은 머리글 밑이라 각지게 둔다.</summary>
    private void OnPartySize(object sender, SizeChangedEventArgs e) =>
        PartyScroll.Clip = new RectangleGeometry(new Rect(0, -20, e.NewSize.Width, e.NewSize.Height + 20), 9, 9);

    // ---- 검색칸 입력 ----

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (Above<TextBox>(e.OriginalSource as DependencyObject) is { } box)
        {
            BeginTyping(box);
        }
    }

    private void BeginTyping(TextBox box)
    {
        if (_typing)
        {
            return;
        }

        _typing = true;
        _foregroundBefore = GetForegroundWindow();
        SetActivatable(true);
        if (!Activate())
        {
            EndTyping(restoreForeground: false); // 활성화를 못 받으면 키보드도 못 받는다
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (_typing && !box.IsKeyboardFocused)
            {
                Keyboard.Focus(box);
            }
        }, DispatcherPriority.Input);
    }

    private void EndTyping(bool restoreForeground, bool deactivated = false)
    {
        if (!_typing)
        {
            return;
        }

        _typing = false;
        Keyboard.ClearFocus();
        SuspendHotkeys(false);
        SetActivatable(false);

        IntPtr previous = _foregroundBefore;
        _foregroundBefore = IntPtr.Zero;
        IntPtr own = new WindowInteropHelper(this).Handle;
        if (MemoOverlayPolicy.ShouldRestoreForeground(
                restoreForeground, deactivated, own != IntPtr.Zero && GetForegroundWindow() == own, previous != IntPtr.Zero && IsWindow(previous)))
        {
            SetForegroundWindow(previous);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape || e.Handled)
        {
            return;
        }

        e.Handled = true;
        if (Above<SearchField>(Keyboard.FocusedElement as DependencyObject) is { Text.Length: > 0 } search)
        {
            search.Clear();
            return;
        }

        EndTyping(restoreForeground: true);
        OnCloseButton(this, e);
    }

    // 글자를 쓰는 동안만 전역 단축키를 내린다. 그러지 않으면 한 글자짜리 단축키를 OS 가 가로채 글자가 안 들어온다.
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        SuspendHotkeys(e.NewFocus is TextBox);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (e.NewFocus is not TextBox)
        {
            SuspendHotkeys(false);
        }
    }

    private void SuspendHotkeys(bool suspend)
    {
        if (_hotkeysSuspended != suspend)
        {
            _hotkeysSuspended = suspend;
            HotkeyCaptureBox.SuspendGlobalHotkeys?.Invoke(suspend);
        }
    }

    protected override void OnParked()
    {
        foreach (ComboBox combo in Below<ComboBox>(this))
        {
            combo.IsDropDownOpen = false; // 목록은 따로 뜨는 창이라 패널이 내려가도 남는다
        }

        EndTyping(restoreForeground: false);
    }

    /// <summary>글자를 쓰는 동안에는 이 창이 활성 창이라 Alt+F4 가 게임이 아니라 여기로 온다. 닫히면 이 세션 내내 다시 열 수
    /// 없으므로 패널만 내린다.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_typing)
        {
            e.Cancel = true;
            EndTyping(restoreForeground: true);
            OnCloseButton(this, new RoutedEventArgs());
        }

        base.OnClosing(e);
    }

    private static T? Above<T>(DependencyObject? at) where T : DependencyObject
    {
        for (; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is T hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static IEnumerable<T> Below<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                yield return hit;
            }

            foreach (T below in Below<T>(child))
            {
                yield return below;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);
}

/// <summary>목록의 날짜 줄인가. 날짜 줄은 고를 수 없게 한다.</summary>
public sealed class IsDayRowConverter : IValueConverter
{
    public static readonly IsDayRowConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is BattleDayRow;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
