using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Services;
using WinForms = System.Windows.Forms;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 오버레이 배치의 배선. 여는 동안 실제 창을 숨기고(<see cref="OverlayController.LayoutEditing"/>) 견본만 움직이며,
/// 적용하면 바뀐 창만 옮겨 저장한다. 취소하면 아무것도 바뀌지 않는다 — 실제 창을 건드린 적이 없다.
/// </summary>
public partial class App
{
    /// <summary>배치 화면의 한 칸과 그것이 가리키는 실제 창.</summary>
    private sealed record LayoutTarget(OverlayLayoutItem Item, Window Window, ImageSource? Picture, Action<double, double> Place, Action? Forget);

    private OverlayLayoutWindow? _layoutWindow;

    private void OpenOverlayLayout(MeterServices services, OverlayWindow meter)
    {
        if (_layoutWindow is not null)
        {
            _layoutWindow.Activate();
            return;
        }

        if (_settings is not { } settings || _controller is not { } controller || _buffOverlay is null || _cooldownOverlay is null
            || _directionPanel is null || _memoPanel is null || _schedulePanel is null)
        {
            return; // 기동이 끝나기 전
        }

        System.Drawing.Rectangle desktop = WinForms.SystemInformation.VirtualScreen;
        var cover = new OverlayLayoutWindow();
        _layoutWindow = cover;
        SettingsWindow? settingsWindow = _settingsWindow;
        List<LayoutTarget> targets = [];
        cover.Closing += (_, _) =>
        {
            // 배치 중에 트레이 메뉴로 닫혔을 수 있다. 닫힌 창에 Show 를 부르면 던진다.
            if (settingsWindow is not null && ReferenceEquals(_settingsWindow, settingsWindow))
            {
                settingsWindow.Show();
            }
        };
        cover.Closed += (_, _) =>
        {
            _layoutWindow = null;
            if (cover.Applied)
            {
                ApplyOverlayLayout(cover, targets);
            }

            _hotkeys?.Start();
            controller.SetLayoutEditing(false);
        };

        controller.SetLayoutEditing(true);
        cover.Cover(desktop);
        cover.Activate();
        settingsWindow?.Hide();
        _hotkeys?.Stop(); // 방향키·Esc 를 고르는 동안 Ctrl+H 같은 조합이 숨긴 창을 건드리지 않게
        _directionPreviewUntil = 0;
        foreach (OverlayPanelWindow panel in new OverlayPanelWindow[] { _buffOverlay, _cooldownOverlay, _directionPanel, _memoPanel, _schedulePanel })
        {
            panel.Fade(); // 각자의 틱을 기다리면 막 아래에 잠깐 남는다
        }

        // 자리를 정한 적 없는 두 창은 '다시 나타날 때' 미터 옆으로 간다. 틱보다 먼저 적용해도 새 자리를 따라가게.
        _memoPanelShown = _directionShown = false;

        try
        {
            targets.AddRange(CollectLayoutTargets(cover, services, meter, settings));
            List<LayoutRect> screens = WinForms.Screen.AllScreens.Select(s =>
                cover.Space.FromPixels(s.Bounds.Left, s.Bounds.Top, s.Bounds.Width, s.Bounds.Height)).ToList();
            cover.Begin(
                new OverlayLayout(targets.Select(t => t.Item).ToList(), screens),
                item => targets.First(t => t.Item == item).Picture);
        }
        catch
        {
            cover.Finish(apply: false); // 막만 남아 화면이 잠기면 안 된다
            throw;
        }
    }

    private IEnumerable<LayoutTarget> CollectLayoutTargets(OverlayLayoutWindow cover, MeterServices services, OverlayWindow meter, MeterSettings settings)
    {
        OverlayViewModel sample = LayoutPreviewSample.CreateViewModel(services, settings, _theme!, () => _skin!.IsLight);
        try
        {
            if (settings.SplitUiMode && _splitBoss is { } boss && _splitRows is { } rows)
            {
                OverlaySamples.Shot bossShot = OverlaySamples.Take(new SplitBossWindow { DataContext = sample, Width = boss.ActualWidth });
                yield return Fixed("boss", "보스칸", true, boss, bossShot, 40, 40);
                yield return Fixed("rows", "미터 행", true, rows,
                    OverlaySamples.Take(new SplitRowsWindow { DataContext = sample, Width = rows.ActualWidth }), 40, 40 + bossShot.Size.Height + 8);
            }
            else
            {
                yield return Make("meter", "미터", true, meter,
                    OverlaySamples.Take(new OverlayWindow { DataContext = sample, Width = meter.ActualWidth }), 40, 40, null, false,
                    (left, top) =>
                    {
                        meter.Left = left;
                        meter.Top = top;
                        SavePosition(services.Props, left, top);
                    },
                    null);
            }
        }
        finally
        {
            sample.Detach();
        }

        yield return Fixed("buff", "버프 오버레이", settings.ShowBuffUi, _buffOverlay!,
            OverlaySamples.Buffs(settings, _buffOverlay!.MaxWidth), BuffOverlayDefault.X, BuffOverlayDefault.Y);
        yield return Fixed("cooldown", "스킬 쿨타임", settings.ShowCooldownUi, _cooldownOverlay!,
            OverlaySamples.Cooldowns(settings, CooldownOverlayWidth(), settings.ShowCooldownUi ? _cooldownOverlayVm?.Slots.Count ?? 0 : 0),
            CooldownOverlayDefault.X, CooldownOverlayDefault.Y);
        PreferredAttackDirection direction = AttackDirectionPolicy.Parse(settings.AttackDirection);
        yield return Make("direction", "공격 방향", direction != PreferredAttackDirection.Off, _directionPanel!, OverlaySamples.Direction(direction),
            0, 0, anchor => (anchor.X, anchor.Bottom + 12), !_directionPositioned, _directionPanel!.MoveTo,
            () =>
            {
                ForgetPosition(services, "directionPanelX", "directionPanelY");
                _directionPositioned = _directionShown = false;
            });
        // 메모는 쓰는 사람이 크기를 정하고 내용도 자기 것이라, 견본 대신 지금 모습을 그대로 찍는다.
        yield return Make("memo", "메모", settings.ShowMemo, _memoPanel!, OverlaySamples.Picture(_memoPanel!),
            0, 0, anchor => (anchor.Right + 8, anchor.Y + 80), !_memoPanelPositioned, _memoPanel!.MoveTo,
            () =>
            {
                ForgetPosition(services, "memoPanelX", "memoPanelY");
                _memoPanelPositioned = _memoPanelShown = false;
            });
        yield return Fixed("schedule", "일정 타이머", settings.ScheduleShow, _schedulePanel!,
            OverlaySamples.Schedule(settings), _scheduleDefault.X, _scheduleDefault.Y);

        LayoutTarget Fixed(string id, string name, bool on, OverlayPanelWindow window, OverlaySamples.Shot shot, double defaultLeft, double defaultTop) =>
            Make(id, name, on, window, shot, defaultLeft, defaultTop, null, false, window.MoveTo, null);

        LayoutTarget Make(string id, string name, bool on, Window window, OverlaySamples.Shot shot, double defaultLeft, double defaultTop,
            Func<LayoutRect, (double X, double Y)>? follow, bool following, Action<double, double> place, Action? forget)
        {
            double dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
            LayoutRect home = cover.Space.FromWindow(defaultLeft, defaultTop, 0, 0, dpi);
            var item = new OverlayLayoutItem
            {
                Id = id, Name = name, On = on, Follow = follow, StartFollowing = following,
                Start = cover.Space.FromWindow(window.Left, window.Top, shot.Size.Width, shot.Size.Height, dpi),
                DefaultX = home.X, DefaultY = home.Y,
            };
            return new LayoutTarget(item, window, shot.Picture, place, forget);
        }
    }

    private static void ApplyOverlayLayout(OverlayLayoutWindow cover, List<LayoutTarget> targets)
    {
        foreach (LayoutTarget t in targets.Where(t => t.Item.Changed))
        {
            if (t.Item.Following)
            {
                t.Forget?.Invoke();
                continue;
            }

            (double left, double top) = cover.Space.ToWindow(t.Item.Rect, VisualTreeHelper.GetDpi(t.Window).DpiScaleX);
            t.Place(left, top);
        }
    }

    private static void ForgetPosition(MeterServices services, string xKey, string yKey)
    {
        services.Props.SetProperty(xKey, string.Empty);
        services.Props.SetProperty(yKey, string.Empty);
    }
}
