using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Services;

namespace WaffleMeter.App.Wpf;

/// <summary>일정 타이머 창의 배선. 켜 둔 동안만 타이머가 돈다. 보이는 조건과 클릭 통과는 버프·쿨타임 오버레이와 같다.</summary>
public partial class App
{
    private ScheduleTimerPanel? _schedulePanel;
    private ScheduleTimerViewModel? _scheduleVm;
    private DispatcherTimer? _scheduleTimer;
    private Point? _scheduleHome;
    private Point _scheduleDefault;

    private void WireScheduleTimer(MeterServices services)
    {
        MeterSettings settings = _settings!;
        _scheduleVm = new ScheduleTimerViewModel(settings);
        _schedulePanel = new ScheduleTimerPanel(_scheduleVm);
        _scheduleDefault = new Point(_schedulePanel.Left, _schedulePanel.Top);
        LoadPanelPosition(services.Props, _schedulePanel, "schedulePanelX", "schedulePanelY");
        _scheduleHome = new Point(_schedulePanel.Left, _schedulePanel.Top);
        ClampWhenLoaded(_schedulePanel);
        // 줄 수에 따라 높이가 바뀌므로 화면 아래쪽에 둔 창이 밀려 나가지 않게 집에서 다시 맞춘다.
        _schedulePanel.SizeChanged += (_, _) => ReflowScheduleTimer();
        _schedulePanel.DpiChanged += (_, _) => ReflowScheduleTimer();
        _schedulePanel.Show();
        _schedulePanel.Park();
        _controller?.RegisterOverlay(_schedulePanel);
        _schedulePanel.PositionChanged += (left, top) =>
        {
            _scheduleHome = new Point(left, top);
            services.Props.SetProperty("schedulePanelX", left.ToString("0", CultureInfo.InvariantCulture));
            services.Props.SetProperty("schedulePanelY", top.ToString("0", CultureInfo.InvariantCulture));
            ReflowScheduleTimer();
        };

        // 초 단위 숫자가 건너뛰어 보이지 않게 초보다 촘촘히 본다. 글자가 바뀔 때만 다시 그린다.
        _scheduleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _scheduleTimer.Tick += (_, _) => RefreshScheduleTimer(services);
        settings.PropertyChanged += (_, e) =>
        {
            // 빈 이름 = 설정 전체를 다시 읽었다(가져오기·되돌리기).
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName.StartsWith("Schedule", StringComparison.Ordinal))
            {
                Dispatcher.BeginInvoke(() => RefreshScheduleTimer(services));
            }
        };
        RefreshScheduleTimer(services);
    }

    private void RefreshScheduleTimer(MeterServices services)
    {
        if (_schedulePanel is null || _scheduleVm is null || _scheduleTimer is null || _settings is not { } settings)
        {
            return;
        }

        _scheduleTimer.IsEnabled = settings.ScheduleShow;
        IReadOnlyList<ScheduleRow> rows = [];
        if (settings.ScheduleShow)
        {
            DateTimeOffset now = DateTimeOffset.Now;
            rows = ScheduleTimers.Build(now, settings.ScheduleOptions,
                DailyFieldBossTimers.Merge(services.Data.CurrentFieldBossTimers, now.ToUnixTimeMilliseconds()), // 필드보스 알림과 같은 표
                settings.FieldBossDisabledCodes, settings.CustomAlarms);
            _scheduleVm.Update(rows, now);
        }

        if (!ScheduleTimers.IsVisible(settings.ScheduleShow, _controller?.CompanionBaseShown ?? true, rows.Count, settings.ScheduleHideInCombat, _combatActive))
        {
            _schedulePanel.Fade();
            return;
        }

        _schedulePanel.SetClickThrough(_controller?.MeterClickThrough ?? false);
        _schedulePanel.Present(true);
        _schedulePanel.ReassertTopmostIfBuried();
    }

    private void ReflowScheduleTimer() => ReflowOverlay(_schedulePanel, _scheduleHome, null);

    private void ResetScheduleTimerPosition(MeterServices services)
    {
        services.Props.SetProperty("schedulePanelX", string.Empty);
        services.Props.SetProperty("schedulePanelY", string.Empty);
        _scheduleHome = _scheduleDefault;
        ReflowScheduleTimer();
    }
}
