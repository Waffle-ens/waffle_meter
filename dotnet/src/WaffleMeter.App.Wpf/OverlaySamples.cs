using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 배치 화면에 놓을 견본 그림. 진짜 오버레이 창을 견본 데이터로 화면 밖에 한 번 띄워 찍는다 — 크기와 생김새가 실물과
/// 같다. 뷰모델을 새로 만들어 쓰므로 견본이 실제 창·알림·기록·업로드로 새지 않는다.
/// </summary>
public static class OverlaySamples
{
    /// <param name="Size">창의 크기(그 창의 DIP).</param>
    public readonly record struct Shot(ImageSource? Picture, Size Size);

    // 화면 밖. 모니터를 왼쪽으로 여러 대 이어도 닿지 않는 거리다.
    private const double Away = -30000;

    private static readonly int[] CooldownIcons =
        [15210000, 15220000, 15230000, 15240000, 15250000, 15280000, 15300000, 15310000, 15320000, 15330000, 15340000, 15360000];

    public static Shot Take(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowActivated = false;
        window.Left = Away;
        window.Top = Away;
        window.Show();
        try
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded); // 바인딩과 첫 레이아웃까지
            window.UpdateLayout();
            return Picture(window);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>이미 떠 있는(숨어 있어도 되는) 창을 지금 모습대로 찍는다.</summary>
    public static Shot Picture(Window window)
    {
        var size = new Size(window.ActualWidth, window.ActualHeight);
        if (window.Content is not UIElement content || size.Width < 1 || size.Height < 1)
        {
            return new Shot(null, size);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(size.Width * dpi.DpiScaleX), (int)Math.Ceiling(size.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(content);
        bitmap.Freeze();
        return new Shot(bitmap, size);
    }

    public static Shot Buffs(MeterSettings settings, double maxWidth)
    {
        var vm = new BuffOverlayViewModel { ShowBackground = !settings.BuffUiTransparent };
        vm.SetIconSize(settings.BuffUiIconSize);
        vm.SetTextColor(settings.BuffUiTextColor);
        vm.Update(
        [
            new OwnerBuffView(18290000, "회전격", 12_000, 30_000, 12_000, false, true, false, false),
            new OwnerBuffView(11400000, "축복", 45_000, 60_000, 45_000, true, true, false, false),
            new OwnerBuffView(13050000, "섬광베기", 6_000, 20_000, 6_000, false, true, false, false),
            new OwnerBuffView(19130000, "폭주", 5_400, 6_000, 5_400, false, true, false, false),
            new OwnerBuffView(17410000, "치유", 21_000, 30_000, 21_000, false, true, false, false),
        ], grayOnCooldown: false);
        return Take(new BuffOverlayPanel(vm) { MaxWidth = maxWidth });
    }

    /// <param name="count">지금 실제로 떠 있는 칸 수. 줄 수가 달라지면 견본 크기가 실물과 어긋난다.</param>
    public static Shot Cooldowns(MeterSettings settings, double maxWidth, int count)
    {
        var vm = new CooldownOverlayViewModel { ShowBackground = !settings.CooldownUiTransparent };
        vm.SetIconSize(settings.CooldownUiIconSize);
        vm.SetTextColor(settings.CooldownUiTextColor);
        vm.Update(Enumerable.Range(0, count > 0 ? count : CooldownIcons.Length).Select(i =>
        {
            bool ready = i % 3 == 2;
            return new SkillCooldownView(
                i + 1, CooldownIcons[i % CooldownIcons.Length], "스킬", ready ? 0 : 3_000 + (i * 2_000), 30_000, ready, 15, i);
        }).ToList());
        return Take(new CooldownOverlayPanel(vm) { MaxWidth = maxWidth });
    }

    public static Shot Direction(PreferredAttackDirection preferred)
    {
        var vm = new AttackDirectionViewModel();
        vm.Show(preferred == PreferredAttackDirection.Off ? PreferredAttackDirection.Back : preferred, DirectionCue.Mismatch, 1, preview: false);
        return Take(new AttackDirectionPanel(vm));
    }

    public static Shot Schedule(MeterSettings settings)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        ScheduleRow Row(ScheduleKind kind, string title, int minutes) => new(kind, title, now.AddMinutes(minutes).ToUnixTimeMilliseconds());
        var vm = new ScheduleTimerViewModel(settings);
        vm.Update([Row(ScheduleKind.Shugo, "슈고 페스타", 4), Row(ScheduleKind.FieldBoss, "정령왕 아그로", 24), Row(ScheduleKind.Kaira, "감시자 카이라", 58)], now);
        return Take(new ScheduleTimerPanel(vm));
    }
}
