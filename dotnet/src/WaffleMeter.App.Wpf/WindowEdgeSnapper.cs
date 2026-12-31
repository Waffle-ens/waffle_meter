using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WaffleMeter.App.Core;
using WinForms = System.Windows.Forms;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 창을 끄는 동안 모니터 작업 영역 가장자리에 붙인다. 판정은 <see cref="WindowEdgeSnap"/> 이 하고, 여기는
/// WM_MOVING 이 제안한 사각형을 고쳐 쓰기만 한다. 크기 조절(WM_SIZING)은 건드리지 않는다.
/// </summary>
public static class WindowEdgeSnapper
{
    private const int WmMoving = 0x0216, WmEnterSizeMove = 0x0231, WmExitSizeMove = 0x0232;

    /// <summary>창이 뜬 뒤에(HWND 가 있을 때) 부른다.</summary>
    public static void Attach(Window window, Func<bool> enabled)
    {
        if (PresentationSource.FromVisual(window) is HwndSource source)
        {
            source.AddHook(new Hook(enabled).WndProc);
        }
    }

    private sealed class Hook(Func<bool> enabled)
    {
        private WindowEdgeSnap? _snap;  // null = 이번 드래그의 첫 이동 전
        private NativePoint _grab;      // 커서가 창 좌상단에서 떨어진 거리
        private uint _dpi;
        private bool _rewriting;

        public IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg is WmEnterSizeMove or WmExitSizeMove)
            {
                _snap = null;
                _rewriting = false;
            }
            else if (msg == WmMoving && enabled() && GetCursorPos(out NativePoint cursor) && Move(hwnd, cursor, lParam))
            {
                handled = true;
                return (IntPtr)1;
            }

            return IntPtr.Zero;
        }

        private bool Move(IntPtr hwnd, NativePoint cursor, IntPtr rectPointer)
        {
            NativeRect proposed = Marshal.PtrToStructure<NativeRect>(rectPointer);
            uint dpi = GetDpiForWindow(hwnd) is var d and > 0 ? d : 96;
            if (_snap is null || dpi != _dpi)
            {
                // 배율이 다른 모니터로 넘어가면 창 크기와 잡은 지점이 함께 바뀐다 — 새로 잡은 것으로 친다.
                _dpi = dpi;
                _snap = new WindowEdgeSnap(ToPixels(WindowEdgeSnap.AttachDip, dpi), ToPixels(WindowEdgeSnap.ReleaseDip, dpi));
                _grab = new NativePoint { X = cursor.X - proposed.Left, Y = cursor.Y - proposed.Top };
                _rewriting = false;
            }

            // 붙이지 않았을 때의 자리는 커서로 다시 잰다. 앞서 고쳐 쓴 사각형이 다음 제안에 섞여 들어올 수 있다.
            int left = cursor.X - _grab.X, top = cursor.Y - _grab.Y;
            var free = new PixelRect(left, top, left + proposed.Right - proposed.Left, top + proposed.Bottom - proposed.Top);

            WinForms.Screen screen = WinForms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y));
            PixelRect monitor = Convert(screen.Bounds);
            SnapEdges edges = SnapEdges.Free(
                monitor, free,
                WinForms.Screen.AllScreens.Where(s => s.DeviceName != screen.DeviceName).Select(s => Convert(s.Bounds)));
            PixelRect target = _snap.Resolve(free, Convert(screen.WorkingArea), edges);

            // 한 번도 붙지 않은 드래그는 시스템이 제안한 그대로 둔다.
            _rewriting |= target != free;
            if (!_rewriting)
            {
                return false;
            }

            Marshal.StructureToPtr(
                new NativeRect { Left = target.Left, Top = target.Top, Right = target.Right, Bottom = target.Bottom },
                rectPointer, fDeleteOld: false);
            return true;
        }

        private static int ToPixels(double dip, uint dpi) => (int)Math.Round(dip * dpi / 96.0);

        private static PixelRect Convert(System.Drawing.Rectangle r) => new(r.Left, r.Top, r.Right, r.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
