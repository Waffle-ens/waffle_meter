using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Services;
using WinForms = System.Windows.Forms;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>
/// 창 동작 검사(전투 중에만 표시·자동 투명화·헤더 버튼·가장자리 붙이기). <c>WAFFLE_PREVIEW_ONLY=windows</c>.
/// 커서를 움직이지 않는다 — 붙이기는 창에 WM_MOVING 을 직접 보내서 본다.
/// </summary>
internal static class WindowBehaviorPreview
{
    public static void Run(ResourceDictionary palette, string outDir, MeterColorTheme theme)
    {
        Console.WriteLine("=== window behavior ===");
        string tmp = Path.Combine(Path.GetTempPath(), "waffle_window_behavior");
        if (Directory.Exists(tmp))
        {
            Directory.Delete(tmp, recursive: true); // 앞 실행이 저장한 설정이 기본값 검사를 흐린다
        }

        Directory.CreateDirectory(tmp);
        var props = new PropertyHandler(tmp);
        var settings = new MeterSettings(props);
        int pass = 0, fail = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine($"  [{(ok ? "ok  " : "FAIL")}] {name}");
            if (ok) { pass++; } else { fail++; }
        }

        var vm = new OverlayViewModel("1.0.0", settings, theme);
        var window = new OverlayWindow { DataContext = vm, Left = -10000, Top = -10000 };
        window.Resources.MergedDictionaries.Insert(0, palette);
        window.Show();
        var controller = new OverlayController(window, props);
        Poll(controller);

        // 전투 조건은 포그라운드·직접 숨김과 AND 다.
        bool allowed = true;
        int shownByUser = 0;
        controller.MeterGate = () => allowed;
        controller.ShownByUser += () => { shownByUser++; allowed = true; };
        Poll(controller);
        Check("조건이 허락하면 떠 있다", !window.DiagParked && controller.MeterWanted);
        allowed = false;
        Poll(controller);
        Check("전투가 끝나 지연이 지나면 내려간다", window.DiagParked && !controller.MeterWanted && window.IsVisible);
        Check("오버레이 유지가 꺼져 있으면 보조 오버레이도 내려간다", !controller.CompanionBaseShown);
        controller.SetAutoHide(false);
        controller.SetKeepOverlayWhenHidden(true);
        Check("오버레이 유지가 켜져 있으면 보조 오버레이는 남는다", controller.CompanionBaseShown);
        allowed = true;
        controller.WakeIfGated();
        Check("전투가 시작되면 폴을 기다리지 않고 뜬다", !window.DiagParked && controller.MeterWanted);

        controller.HideToTray();
        controller.WakeIfGated();
        Poll(controller);
        Check("직접 숨긴 미터는 전투가 시작돼도 안 뜬다", window.DiagParked);

        controller.ToggleVisibility();
        Check("단축키로 다시 띄운다", !window.DiagParked && shownByUser == 1);
        allowed = false;
        Poll(controller);
        controller.ToggleVisibility();
        Poll(controller);
        Check("자동으로 숨은 미터도 단축키 한 번에 뜨고 그대로 있다", !window.DiagParked && shownByUser == 2);
        controller.Stop();

        // 겉모습
        Pump(window.Dispatcher, 50);
        double height = window.ActualHeight;
        Save(window, Path.Combine(outDir, "window_header_shown_Dark.png"));
        vm.SetIdleLook(1.0, headerButtons: false);
        Pump(window.Dispatcher, 350);
        Save(window, Path.Combine(outDir, "window_header_hidden_Dark.png"));
        vm.SetClickThroughIndicator(true);
        Pump(window.Dispatcher, 50);
        Save(window, Path.Combine(outDir, "window_header_hidden_locked_Dark.png"));
        vm.SetClickThroughIndicator(false);
        Check($"헤더 버튼을 숨겨도 높이가 그대로다 ({height:0} → {window.ActualHeight:0})", Math.Abs(window.ActualHeight - height) < 0.5);
        var root = (FrameworkElement)window.Content;
        vm.SetIdleLook(0.5, headerButtons: true);
        Pump(window.Dispatcher, 350);
        Check($"자동 투명화는 껍데기만 흐린다 (껍데기 {root.Opacity:0.00}, 창 {window.Opacity:0.00})",
            Math.Abs(root.Opacity - 0.5) < 0.01 && window.Opacity == 1.0);
        vm.SetIdleLook(1.0, headerButtons: true);
        Pump(window.Dispatcher, 350);
        Check("되돌아온다", Math.Abs(root.Opacity - 1.0) < 0.01);

        // 붙이기: 커서가 있는 모니터의 바깥쪽 변 하나를 골라, 그 변에서 10 DIP 떨어진 자리를 제안한다.
        bool snap = true;
        WindowEdgeSnapper.Attach(window, () => snap);
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        double scale = GetDpiForWindow(hwnd) / 96.0;
        WinForms.Screen screen = WinForms.Screen.FromPoint(WinForms.Cursor.Position);
        System.Drawing.Rectangle work = screen.WorkingArea;
        int near = (int)(10 * scale), far = (int)(24 * scale);
        var size = new System.Drawing.Size(400, 200);
        Rect At(int left, int top) => new() { Left = left, Top = top, Right = left + size.Width, Bottom = top + size.Height };
        Rect Propose(Rect r)
        {
            IntPtr mem = Marshal.AllocHGlobal(Marshal.SizeOf<Rect>());
            try
            {
                Marshal.StructureToPtr(r, mem, false);
                SendMessage(hwnd, 0x0231, IntPtr.Zero, IntPtr.Zero);
                SendMessage(hwnd, 0x0216, IntPtr.Zero, mem);
                SendMessage(hwnd, 0x0232, IntPtr.Zero, IntPtr.Zero);
                return Marshal.PtrToStructure<Rect>(mem);
            }
            finally
            {
                Marshal.FreeHGlobal(mem);
            }
        }

        // 아래쪽에 다른 모니터가 이어져 있지 않다고 가정할 수 없으므로 실제 배치로 기대값을 정한다.
        int midX = work.Left + (work.Width / 2);
        bool bottomFree = !WinForms.Screen.AllScreens.Any(s => s.DeviceName != screen.DeviceName
            && s.Bounds.Top == screen.Bounds.Bottom && s.Bounds.Left < midX + size.Width && midX < s.Bounds.Right);
        int bottomTop = work.Bottom - size.Height;
        Rect got = Propose(At(midX, bottomTop - near));
        Check($"아래 변(작업표시줄 위)에 붙는다 — 제안 {bottomTop - near}, 결과 {got.Top}, 이어진 모니터 없음={bottomFree}",
            got.Top == (bottomFree ? bottomTop : bottomTop - near) && got.Bottom - got.Top == size.Height && got.Left == midX);
        got = Propose(At(midX, bottomTop - far));
        Check("멀면 제안을 그대로 둔다", got.Top == bottomTop - far);
        snap = false;
        got = Propose(At(midX, bottomTop - near));
        Check("설정을 끄면 안 붙는다", got.Top == bottomTop - near);

        window.Close();
        Console.WriteLine($"=== window behavior: {pass} passed, {fail} failed ===");
    }

    // 폴은 비공개다. 상태를 바꾸지 않는 공개 진입점(작업표시줄 모드 재적용)으로 한 번 돌린다.
    private static void Poll(OverlayController controller) => controller.SetTaskbarMode(controller.TaskbarMode);

    private static void Pump(Dispatcher dispatcher, int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Save(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var visual = new System.Windows.Media.DrawingVisual();
        using (System.Windows.Media.DrawingContext dc = visual.RenderOpen())
        {
            var area = new System.Windows.Rect(0, 0, content.ActualWidth, content.ActualHeight);
            dc.DrawRectangle(System.Windows.Media.Brushes.DimGray, null, area);
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(content), null, area);
        }

        var bmp = new RenderTargetBitmap((int)(content.ActualWidth * 2), (int)(content.ActualHeight * 2), 192, 192,
            System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using FileStream fs = File.Create(path);
        enc.Save(fs);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
