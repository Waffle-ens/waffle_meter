using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 오버레이 배치 화면. 모든 모니터를 덮는 창 하나가 입력을 다 받고, 그 안에서 견본 그림만 움직인다. 실제 창은 이
/// 화면이 떠 있는 동안 숨어 있고, 적용할 때 App 이 한 번에 옮긴다.
/// <para>방향키와 Esc 를 받아야 해서 이 창은 활성화된다(다른 오버레이와 다른 점). 그동안 게임은 배경이 되므로 닫을 때
/// 원래 앞에 있던 창으로 돌려보낸다.</para>
/// </summary>
public partial class OverlayLayoutWindow : Window
{
    private sealed class Piece
    {
        public required OverlayLayoutItem Item;
        public required FrameworkElement Body;
        public required Rectangle Outline;
        public required Border Tag;
        public required TextBlock TagText;
        public bool? Selected; // 지금 그려 둔 모습. null = 아직 안 그렸다
    }

    // 테두리는 스킨과 상관없이 언제나 어두운 막 위에 그려진다. 스킨 색을 쓰면 밝은 스킨에서 묻힌다.
    private static readonly Brush SelectedStroke = Frozen(Color.FromRgb(0x2D, 0xD4, 0xBF));
    private static readonly Brush IdleStroke = Frozen(Color.FromArgb(0x99, 0xE5, 0xE9, 0xF0));
    private static readonly DoubleCollection Dashes = [4, 3];

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private readonly IntPtr _cameFrom = GetForegroundWindow();
    private readonly TopmostReasserter _reasserter = new();
    private readonly DispatcherTimer _topmost = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly List<Piece> _pieces = [];
    private IntPtr _handle;
    private Point? _grab;       // 끄는 중이면 커서가 견본 왼쪽 위에서 떨어진 거리
    private bool _closing;
    private bool _barAtBottom;

    public OverlayLayoutWindow()
    {
        InitializeComponent();
        _topmost.Tick += (_, _) => _reasserter.ReassertIfBuried(_handle);
    }

    public OverlayLayout? Layout { get; private set; }

    /// <summary>"적용"으로 닫혔는가.</summary>
    public bool Applied { get; private set; }

    public LayoutSpace Space { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
    }

    /// <summary>모든 모니터를 덮게 띄운다. 배율은 HWND 가 자리를 잡아야 정해지므로 견본은 이 뒤에 만든다.</summary>
    public void Cover(System.Drawing.Rectangle desktop)
    {
        Left = desktop.Left;
        Top = desktop.Top;
        Width = Height = 200;
        Show();
        SetWindowPos(_handle, HwndTopMost, desktop.Left, desktop.Top, desktop.Width, desktop.Height, 0);
        Space = new LayoutSpace(desktop.Left, desktop.Top, VisualTreeHelper.GetDpi(this).DpiScaleX);
        _topmost.Start();
    }

    public void Begin(OverlayLayout layout, Func<OverlayLayoutItem, ImageSource?> picture)
    {
        Layout = layout;
        foreach (OverlayLayoutItem item in layout.Items)
        {
            var outline = new Rectangle { RadiusX = 8, RadiusY = 8, Margin = new Thickness(-4) };
            var body = new Grid
            {
                Width = item.Rect.W, Height = item.Rect.H, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
                Children = { new Image { Source = picture(item), Stretch = Stretch.Fill, Opacity = item.On ? 1 : 0.5 }, outline },
            };
            var text = new TextBlock { Text = item.On ? item.Name : $"{item.Name} · 꺼짐", FontWeight = FontWeights.SemiBold };
            var tag = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 2, 8, 3), Child = text, IsHitTestVisible = false };
            Stage.Children.Add(body);
            Tags.Children.Add(tag);
            _pieces.Add(new Piece { Item = item, Body = body, Outline = outline, Tag = tag, TagText = text });
            body.MouseLeftButtonDown += (_, e) => Grab(item, e);
        }

        UpdateLayout();
        Render();
    }

    private void Grab(OverlayLayoutItem item, MouseButtonEventArgs e)
    {
        if (Confirming)
        {
            return;
        }

        Layout!.Select(item);
        Point at = e.GetPosition(Stage);
        _grab = new Point(at.X - item.Rect.X, at.Y - item.Rect.Y);
        Stage.CaptureMouse();
        e.Handled = true;
        Render();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grab is { } grab && Layout is { Selected: { } item } layout)
        {
            Point at = e.GetPosition(Stage);
            bool snap = SnapSwitch.IsChecked == true && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            DragTo(item, at.X - grab.X, at.Y - grab.Y, snap);
        }
    }

    /// <summary>끄는 한 걸음. 견본과 안내선을 함께 옮긴다.</summary>
    public void DragTo(OverlayLayoutItem item, double x, double y, bool snap)
    {
        OverlaySnap.Result r = Layout!.Drag(item, x, y, snap);
        LayoutRect screen = Layout.ScreenOf(item.Rect);
        Guide(GuideV, r.GuideX, screen, vertical: true);
        Guide(GuideH, r.GuideY, screen, vertical: false);
        Render();
    }

    private static void Guide(Rectangle line, double? at, LayoutRect screen, bool vertical)
    {
        line.Visibility = at is null ? Visibility.Collapsed : Visibility.Visible;
        if (at is not { } v)
        {
            return;
        }

        Canvas.SetLeft(line, vertical ? v - 0.75 : screen.X);
        Canvas.SetTop(line, vertical ? screen.Y : v - 0.75);
        if (vertical)
        {
            line.Height = screen.H;
        }
        else
        {
            line.Width = screen.W;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    private void EndDrag()
    {
        _grab = null;
        GuideV.Visibility = GuideH.Visibility = Visibility.Collapsed;
        Stage.ReleaseMouseCapture();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Layout is null)
        {
            return;
        }

        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        bool handled = true;
        switch (e.Key)
        {
            case Key.Escape when Confirming: Confirming = false; break;
            case Key.Escape: RequestCancel(); break;
            case Key.Enter: Finish(apply: true); return;
            case var _ when Confirming: handled = false; break;
            case Key.Left: Layout.Nudge(-step, 0); break;
            case Key.Right: Layout.Nudge(step, 0); break;
            case Key.Up: Layout.Nudge(0, -step); break;
            case Key.Down: Layout.Nudge(0, step); break;
            case Key.Tab: Layout.SelectNext(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
            default: handled = false; break;
        }

        e.Handled = handled;
        Render();
    }

    private void OnResetOne(object sender, RoutedEventArgs e)
    {
        if (Layout?.Selected is { } item)
        {
            Layout.ResetToDefault(item);
            Render();
        }
    }

    // ---------------------------------------------------------------- 끝내기

    public bool Confirming
    {
        get => Confirm.Visibility == Visibility.Visible;
        private set
        {
            EndDrag();
            // 도구를 Hidden 으로 두어 막대 폭이 그대로다.
            Tools.Visibility = value ? Visibility.Hidden : Visibility.Visible;
            Confirm.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void RequestCancel()
    {
        if (Layout is { Changed: true })
        {
            Confirming = true;
            return;
        }

        Finish(apply: false);
    }

    /// <summary>묻지 않고 닫는다. 모니터 구성이 바뀌면 견본 자리가 더는 맞지 않아 App 이 부른다.</summary>
    public void Finish(bool apply)
    {
        Applied = apply;
        _closing = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => RequestCancel();

    private void OnApply(object sender, RoutedEventArgs e) => Finish(apply: true);

    private void OnKeepEditing(object sender, RoutedEventArgs e) => Confirming = false;

    private void OnDiscard(object sender, RoutedEventArgs e) => Finish(apply: false);

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closing && Layout is { Changed: true } && !Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true; // Alt+F4 도 Esc 와 같다
            Confirming = true;
            return;
        }

        base.OnClosing(e); // 여기서 App 이 숨겨 둔 설정창을 되살린다
        // 닫힌 뒤에는 윈도우가 앞에 올 창을 아무거나 고른다. 이 창이 앞에 있는 지금만 우리가 고를 권한이 있다.
        if (_cameFrom != IntPtr.Zero)
        {
            SetForegroundWindow(_cameFrom);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _topmost.Stop();
        base.OnClosed(e);
    }

    // ---------------------------------------------------------------- 그리기

    public void Render()
    {
        if (Layout is not { } layout)
        {
            return;
        }

        LayoutRect home = layout.ScreenOf(layout.Items[0].Rect);
        LayoutRect bar = PlaceBar(home, layout.Selected?.Rect);
        var placed = new List<LayoutRect> { bar };
        // 고른 것의 이름표와 좌표가 먼저 자리를 잡는다.
        foreach (Piece p in _pieces.OrderByDescending(p => p.Item == layout.Selected))
        {
            LayoutRect r = p.Item.Rect;
            bool selected = p.Item == layout.Selected;
            Canvas.SetLeft(p.Body, r.X);
            Canvas.SetTop(p.Body, r.Y);
            Panel.SetZIndex(p.Body, selected ? 1 : 0);
            if (p.Selected != selected)
            {
                p.Selected = selected;
                p.Outline.StrokeThickness = selected ? 2 : 1;
                p.Outline.StrokeDashArray = selected ? null : Dashes;
                p.Outline.Stroke = selected ? SelectedStroke : IdleStroke;
                p.Tag.SetResourceReference(Border.BackgroundProperty, selected ? "Skin.Accent" : "Skin.WindowBg");
                p.TagText.SetResourceReference(TextBlock.ForegroundProperty, selected ? "Skin.WindowBg" : "Skin.Fg");
            }


            List<LayoutRect> avoid = [.. placed, .. layout.Items.Where(i => i != p.Item).Select(i => i.Rect)];
            LayoutRect screen = layout.ScreenOf(r);
            LayoutRect tag = Put(p.Tag, r, avoid, screen, below: false);
            placed.Add(tag);
            if (selected)
            {
                (double left, double top) = Space.ToWindow(r, Space.Scale);
                InfoText.Text = $"{left:0}, {top:0}";
                Info.Visibility = Visibility.Visible;
                placed.Add(Put(Info, r, [.. avoid, tag], screen, below: true));
            }
        }

        if (layout.Selected is null)
        {
            Info.Visibility = Visibility.Collapsed;
        }
    }

    private static LayoutRect Put(FrameworkElement tag, LayoutRect item, IReadOnlyList<LayoutRect> avoid, LayoutRect screen, bool below)
    {
        tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        LayoutRect at = OverlayTag.Place(item, tag.DesiredSize.Width, tag.DesiredSize.Height, avoid, screen, below);
        Canvas.SetLeft(tag, at.X);
        Canvas.SetTop(tag, at.Y);
        return at;
    }

    /// <summary>막대는 위쪽 가운데. 고른 견본이 그 자리에 오면 아래로 비킨다.</summary>
    private LayoutRect PlaceBar(LayoutRect screen, LayoutRect? selected)
    {
        Bar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = Bar.DesiredSize.Width, h = Bar.DesiredSize.Height, x = screen.CenterX - (w / 2);
        var top = new LayoutRect(x, screen.Y + 24, w, h);
        var bottom = new LayoutRect(x, screen.Bottom - h - 24, w, h);
        if (selected is { } s && (_barAtBottom ? bottom : top).Intersects(s) && !(_barAtBottom ? top : bottom).Intersects(s))
        {
            _barAtBottom = !_barAtBottom;
        }

        LayoutRect at = _barAtBottom ? bottom : top;
        Canvas.SetLeft(Bar, at.X);
        Canvas.SetTop(Bar, at.Y);
        return at;
    }

    private static readonly IntPtr HwndTopMost = new(-1);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
