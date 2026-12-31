using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

public partial class DetailWindow : Window, IReassertableOverlay
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    // 🔑 WS_EX_APPWINDOW. WPF 는 ShowInTaskbar 기본값(true) 때문에 HWND 를 만들 때 이걸 세우는데,
    // 셸 규칙상 APPWINDOW 가 TOOLWINDOW 를 **이긴다**("Forces a top-level window onto the taskbar when the
    // window is visible"). 그래서 TOOLWINDOW 만 OR 하면 창이 작업표시줄·Alt+Tab 목록에 그대로 남는다 —
    // 실제로 '상세내역' 이 Alt+Tab 에 뜬다는 제보가 이것이었다(2026-09-19). 반드시 같이 지워야 한다.
    private const int WsExAppWindow = 0x00040000;

    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private readonly TopmostReasserter _reasserter = new();
    private IntPtr _handle;
    private bool _dragging;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public DetailWindow()
    {
        InitializeComponent();
        // The DPS graph is hand-drawn on GraphCanvas (software render, no external chart lib — the ReplayWindow
        // map is the approved precedent). Redraw when the canvas is (re)sized — including the first time its tab
        // is selected and it gets a non-zero size — and when the view model publishes a new Graph.
        GraphCanvas.SizeChanged += (_, _) => DrawGraph();
        GraphCanvas.MouseMove += OnGraphMouseMove;
        GraphCanvas.MouseLeave += (_, _) => ClearHover();
        GraphCanvas.MouseLeftButtonDown += OnGraphClick;
        UptimeCanvas.SizeChanged += (_, _) => DrawUptime();
        UptimeCompareCanvas.SizeChanged += (_, _) => DrawUptimeCompare();
        RangeCanvas.SizeChanged += (_, _) => DrawRangeGraph();
        Tabs.SelectionChanged += OnTabChanged;
        DataContextChanged += OnDataContextChanged;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        // ShowInTaskbar stays at its WPF default (true) — must NOT be false in XAML, or WPF attaches a hidden
        // non-topmost OWNER window that pins this window behind a fullscreen game. WS_EX_TOOLWINDOW (below)
        // keeps it off the taskbar instead.
        //
        // ⚠️ 그런데 TOOLWINDOW 를 OR 하는 것만으로는 부족하다 — WPF 가 세워 둔 WS_EX_APPWINDOW 를 **같이
        // 지워야** 한다. 셸에서는 APPWINDOW 가 TOOLWINDOW 를 이기므로, 안 지우면 창이 Alt+Tab 에 남는다.
        // 이 창은 NOACTIVATE 라 Alt+Tab 으로 골라도 포커스를 못 받는 반쪽 항목이 된다. 오버레이·패널은
        // 전부 `& ~APPWINDOW` 를 하고 있었고(OverlayPanelWindow.SyncInputStyle, OverlayWindow) 여기만 빠져 있었다.
        int exStyle = GetWindowLong(_handle, GwlExStyle);
        int next = (exStyle | WsExNoActivate | WsExToolWindow) & ~WsExAppWindow;
        if (next != exStyle)
        {
            SetWindowLong(_handle, GwlExStyle, next);
            // 스타일만 바꾸면 셸이 목록을 다시 평가하지 않는다. 여기선 창이 아직 안 보일 때(OnSourceInitialized)
            // 고치므로 hide+show 까지는 필요 없지만, FRAMECHANGED 로 비-클라이언트 영역 재계산은 시켜 둔다.
            SetWindowPos(_handle, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
    }

    /// <summary>
    /// Re-claim HWND_TOPMOST when a FOREIGN topmost window (borderless-fullscreen AION2 re-asserting its own
    /// topmost on alt-tab return) has climbed above this detail window. Driven by the meter's 300ms poll while
    /// the game is foreground, exactly like the meter and the other panels, so a detail window left open across
    /// an alt-tab no longer stays buried behind the game. A true no-op on the already-on-top path; re-asserts
    /// WITHOUT show/activation only when actually buried (NOACTIVATE — never steals the game's foreground); and
    /// is skipped while hidden/closed or mid-drag. No tooltip guard: our own tooltip/popup is a same-process
    /// topmost HWND the walk skips, so it never triggers a re-assert (see OverlayWindow for the rationale).
    /// </summary>
    public void ReassertTopmostIfBuried()
    {
        if (_handle == IntPtr.Zero || !IsVisible || _dragging)
        {
            return;
        }

        _reasserter.ReassertIfBuried(_handle);
    }

    private void OnDragHandle(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            _dragging = true;
            try
            {
                DragMove();
            }
            finally
            {
                _dragging = false;
            }
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // ── 이미지 복사 ────────────────────────────────────────────────────────────────────────────────────────
    private DispatcherTimer? _toastTimer;
    private bool _copying;

    /// <summary>헤더 카메라 버튼: 창을 이미지로 클립보드에 넣는다. 결과는 버튼 옆에 잠깐 띄운다.</summary>
    private async void OnCopyImage(object sender, RoutedEventArgs e)
    {
        if (_copying)
        {
            return; // 재시도 대기 중의 연타는 무시 — 같은 이미지를 두 번 넣을 이유가 없다
        }

        _copying = true;
        try
        {
            BitmapSource image = RenderSnapshot();
            bool ok = await ClipboardRetry.TryWriteAsync(() => Clipboard.SetImage(image));
            ShowCopyToast(ok ? "복사됨" : "복사 실패 — 다시 눌러 주세요");
        }
        catch (Exception)
        {
            // 렌더 실패(메모리 등)로 창이 죽으면 안 된다 — 이 기능은 편의다.
            ShowCopyToast("복사 실패");
        }
        finally
        {
            _copying = false;
        }
    }

    private void ShowCopyToast(string text)
    {
        CopyToast.Text = text;
        CopyToast.Visibility = Visibility.Visible;
        _toastTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1600), DispatcherPriority.Normal, (_, _) =>
        {
            _toastTimer!.Stop();
            CopyToast.Visibility = Visibility.Collapsed;
        }, Dispatcher);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>
    /// 창 내용을 모니터 DPI 그대로 비트맵으로 찍는다.
    /// <para>🔑 <b>불투명 바탕을 먼저 깐다.</b> 이 창은 <c>AllowsTransparency</c> 라 패널 바탕이 97% 불투명이고 모서리는
    /// 완전 투명이다. 그대로 클립보드에 넣으면 대부분의 붙여넣기 대상이 알파를 버리고 투명 픽셀을 검정으로 채워, 반투명
    /// 위의 글자가 검은 판 위에 뜨거나 이미지 전체가 시커멓게 나온다. 패널 바탕색을 알파 255로 먼저 칠하고 그 위에 창을 얹는다.</para>
    /// <para><b>캡처 순간에만</b> 헤더 버튼·"복사됨" 알림·그래프 호버 십자선을 감춘다. 버튼은 <c>Hidden</c>(자리 유지)이라
    /// 레이아웃이 흔들리지 않는다.</para>
    /// <para>소프트웨어 렌더(<c>RenderMode.SoftwareOnly</c>, 이 앱의 기본값)와 무관하다 — <see cref="RenderTargetBitmap"/>
    /// 은 원래 소프트웨어 래스터라이저로만 그린다. 보이는 화면을 긁는 방식(BitBlt)이 아니므로 다른 창에 가려져 있어도 된다.</para>
    /// </summary>
    public BitmapSource RenderSnapshot()
    {
        var root = (FrameworkElement)Content;
        ClearHover();
        (UIElement El, Visibility Was)[] hidden =
        [
            (CopyButton, CopyButton.Visibility),
            (CloseButton, CloseButton.Visibility),
            (CopyToast, CopyToast.Visibility),
        ];
        foreach ((UIElement el, Visibility was) in hidden)
        {
            if (was == Visibility.Visible)
            {
                el.Visibility = Visibility.Hidden;
            }
        }

        try
        {
            root.UpdateLayout();
            double w = Math.Max(root.ActualWidth, 1);
            double h = Math.Max(root.ActualHeight, 1);
            DpiScale dpi = VisualTreeHelper.GetDpi(this);

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                var bounds = new Rect(0, 0, w, h);
                dc.DrawRectangle(OpaqueBackground(), null, bounds);
                // 뷰박스를 레이아웃 사각형으로 못 박는다 — 기본값(내용 경계)은 넘치는 자식이 있으면 전체가 밀리고 줄어든다.
                dc.DrawRectangle(new VisualBrush(root)
                {
                    Stretch = Stretch.Fill,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = bounds,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = bounds,
                }, null, bounds);
            }

            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY),
                96.0 * dpi.DpiScaleX, 96.0 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            foreach ((UIElement el, Visibility was) in hidden)
            {
                el.Visibility = was;
            }
        }
    }

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }

    /// <summary>스킨의 패널 바탕색을 알파 255로. 스킨을 못 찾으면 다크 스킨 바탕.</summary>
    private Brush OpaqueBackground()
    {
        Color c = TryFindResource("Skin.PanelBg") is SolidColorBrush b ? b.Color : Color.FromRgb(0x07, 0x0C, 0x14);
        return Frozen(new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)));
    }
}
