using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// Transient alarm toasts (슈고 페스타 / 필드보스 / 카이라 / 사용자 알람), stacked. Reuses
/// <see cref="OverlayPanelWindow"/> windowing (NOACTIVATE + TOOLWINDOW: never steals the game's foreground, never
/// listed in Alt+Tab).
///
/// <para><b>One window, many cards.</b> The old toast was a single reused card, so two alerts in the same minute
/// overwrote each other. Now every alert is its own card inside ONE fixed-size window: the window moves only when
/// the stack goes from empty to non-empty, and all motion (enter, exit, reflow) is a transform on the card. A window
/// per card would turn every reflow into animated <c>SetWindowPos</c> on layered software-rendered windows, which
/// is exactly the kind of cost/jitter this app has been bitten by before.</para>
///
/// <para><b>Order.</b> The newest card sits at the edge nearest the meter (<see cref="ToastStackLayout"/>): stacking
/// down under the meter, newest on top; stacking up above it, newest at the bottom. At most
/// <see cref="ToastStackLayout.MaxVisible"/> cards are up; the rest queue (<see cref="ToastQueue{T}"/>) and enter as
/// earlier ones leave. Each card keeps the old per-alert lifetime (9 s from when it actually appears).</para>
///
/// <para><b>Motion.</b> Enter = fade + 8px slide from the meter side, 180 ms ease-out. Exit = fade, 160 ms. Reflow =
/// the remaining cards glide to their new slots, 200 ms ease-out (FLIP: measure, change layout, animate the
/// difference back to zero). Animations run only while something moves; an idle stack renders nothing.</para>
/// </summary>
public partial class AlarmToast : OverlayPanelWindow
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(9);

    private readonly ToastQueue<AlarmToastViewModel> _queue = new();
    private readonly List<Card> _cards = new();
    private ToastStackLayout.Direction _direction = ToastStackLayout.Direction.Down;
    private Rect? _lastAnchor;

    private sealed class Card
    {
        public required ContentControl Element { get; init; }
        public required TranslateTransform Shift { get; init; }
        public required DispatcherTimer Timer { get; init; }
        public bool Leaving { get; set; }
    }

    public AlarmToast()
    {
        InitializeComponent();
    }

    /// <summary>Visible cards (leaving ones included) + queued ones. For diagnostics/tests.</summary>
    public int VisibleCount => _queue.Visible;

    public int PendingCount => _queue.Pending;

    /// <summary>
    /// Show an alert. <paramref name="anchor"/> is the meter's rectangle in DIP (null = keep the current spot).
    /// The voice/sound is NOT played here — callers keep their existing trigger, so a queued card does not delay
    /// or duplicate the voice line.
    /// </summary>
    public void Push(AlarmToastViewModel vm, Rect? anchor)
    {
        if (anchor is { } a)
        {
            _lastAnchor = a;
        }

        if (!_queue.TryAdmit(vm))
        {
            return; // queued — enters when a slot frees up (Release)
        }

        bool wasEmpty = _cards.Count == 0;
        PlaceWindow(keepDirection: !wasEmpty);
        if (wasEmpty)
        {
            Present(true);
        }

        AddCard(vm);
    }

    private void PlaceWindow(bool keepDirection)
    {
        Rect anchor = _lastAnchor ?? new Rect(Left, Top, 0, 0);
        Rect wa = WorkAreaDip(new Point(anchor.Left + anchor.Width / 2, anchor.Top + anchor.Height / 2));
        ToastStackLayout.Placement p = ToastStackLayout.Place(
            anchor.Left, anchor.Top, anchor.Right, anchor.Bottom,
            wa.Left, wa.Top, wa.Right, wa.Bottom,
            Width, Height,
            keepDirection ? _direction : null);

        if (p.Direction != _direction)
        {
            // Only reachable while the stack is empty (keepDirection pins it otherwise), so nothing is re-ordered.
            _direction = p.Direction;
            Stack.VerticalAlignment = p.Direction == ToastStackLayout.Direction.Down
                ? VerticalAlignment.Top
                : VerticalAlignment.Bottom;
        }

        if (Math.Abs(Left - p.Left) > 0.5)
        {
            Left = p.Left;
        }

        if (Math.Abs(Top - p.Top) > 0.5)
        {
            Top = p.Top;
        }
    }

    /// <summary>Preview/test seam: replaces the monitor work-area lookup (the offline UiPreview harness renders the
    /// stack off-screen and must not have it clamped back onto the real desktop). Null in the app.</summary>
    public Func<Point, Rect>? WorkAreaOverride { get; set; }

    /// <summary>Work area (taskbar excluded) of the monitor holding <paramref name="pointDip"/>, in DIP.</summary>
    private Rect WorkAreaDip(Point pointDip)
    {
        if (WorkAreaOverride is { } over)
        {
            return over(pointDip);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        System.Drawing.Rectangle wa = System.Windows.Forms.Screen.FromPoint(
            new System.Drawing.Point((int)(pointDip.X * dpi.DpiScaleX), (int)(pointDip.Y * dpi.DpiScaleY))).WorkingArea;
        return new Rect(wa.Left / dpi.DpiScaleX, wa.Top / dpi.DpiScaleY, wa.Width / dpi.DpiScaleX, wa.Height / dpi.DpiScaleY);
    }

    private void AddCard(AlarmToastViewModel vm)
    {
        bool down = _direction == ToastStackLayout.Direction.Down;
        var shift = new TranslateTransform(0, down ? -ToastMotion.EnterOffset : ToastMotion.EnterOffset);
        var element = new ContentControl
        {
            Content = vm,
            ContentTemplate = (DataTemplate)Resources["AlarmCardTemplate"],
            Focusable = false,
            RenderTransform = shift,
            Opacity = 0,
            // The gap sits on the side AWAY from the meter so the newest card is flush with the anchor edge.
            Margin = down ? new Thickness(0, 0, 0, ToastStackLayout.Gap) : new Thickness(0, ToastStackLayout.Gap, 0, 0),
        };

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Lifetime };
        var card = new Card { Element = element, Shift = shift, Timer = timer };
        timer.Tick += (_, _) => Dismiss(card);

        Dictionary<Card, double> before = SnapshotPositions();
        // Newest at the meter edge: index 0 when stacking down, last when stacking up.
        if (down)
        {
            Stack.Children.Insert(0, element);
            _cards.Insert(0, card);
        }
        else
        {
            Stack.Children.Add(element);
            _cards.Add(card);
        }

        Stack.UpdateLayout();
        Reflow(before, except: card);

        ToastMotion.PlayEnter(element, shift, shift.Y);
        timer.Start();
    }

    /// <summary>Fade a card out, then drop it and let the rest glide into place.</summary>
    private void Dismiss(Card card)
    {
        if (card.Leaving)
        {
            return;
        }

        card.Leaving = true;
        card.Timer.Stop();
        card.Element.IsHitTestVisible = false; // a fading card must not eat a click meant for the one behind it

        var fade = new DoubleAnimation(card.Element.Opacity, 0, ToastMotion.Exit) { EasingFunction = ToastMotion.EaseOut };
        fade.Completed += (_, _) => RemoveCard(card);
        card.Element.BeginAnimation(OpacityProperty, fade);
    }

    private void RemoveCard(Card card)
    {
        Dictionary<Card, double> before = SnapshotPositions();
        card.Element.BeginAnimation(OpacityProperty, null);
        card.Shift.BeginAnimation(TranslateTransform.YProperty, null);
        Stack.Children.Remove(card.Element);
        _cards.Remove(card);
        Stack.UpdateLayout();
        Reflow(before, except: null);

        if (_queue.Release(out AlarmToastViewModel next))
        {
            AddCard(next);
            return;
        }

        if (_cards.Count == 0)
        {
            Park();
        }
    }

    /// <summary>Each card's CURRENT on-screen Y inside the stack (layout offset + in-flight translate), so a reflow
    /// that interrupts another starts from where the card actually is rather than snapping.</summary>
    private Dictionary<Card, double> SnapshotPositions()
    {
        var map = new Dictionary<Card, double>(_cards.Count);
        foreach (Card c in _cards)
        {
            map[c] = VisualTreeHelper.GetOffset(c.Element).Y + c.Shift.Y;
        }

        return map;
    }

    /// <summary>FLIP: after the layout changed, offset every surviving card back to where it was and animate the
    /// offset to zero. Cards that did not move are left alone (no animation clock for nothing).</summary>
    private void Reflow(Dictionary<Card, double> before, Card? except)
    {
        foreach (Card c in _cards)
        {
            if (ReferenceEquals(c, except) || !before.TryGetValue(c, out double was))
            {
                continue;
            }

            double now = VisualTreeHelper.GetOffset(c.Element).Y;
            double delta = was - now;
            if (Math.Abs(delta) < 0.5)
            {
                continue;
            }

            ToastMotion.Animate(c.Shift, TranslateTransform.YProperty, delta, 0, ToastMotion.Reflow);
        }
    }

    /// <summary>The ✕ on a card dismisses just that card.</summary>
    private void OnCardClose(object sender, RoutedEventArgs e)
    {
        if (sender is not DependencyObject d)
        {
            return;
        }

        foreach (Card c in _cards)
        {
            if (IsDescendant(c.Element, d))
            {
                Dismiss(c);
                return;
            }
        }
    }

    private static bool IsDescendant(DependencyObject ancestor, DependencyObject node)
    {
        for (DependencyObject? cur = node; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (ReferenceEquals(cur, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
