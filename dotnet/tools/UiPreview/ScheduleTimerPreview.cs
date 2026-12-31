using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Services;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>일정 타이머 창(<c>WAFFLE_PREVIEW_ONLY=schedule</c>).</summary>
internal static class ScheduleTimerPreview
{
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        string dir = Path.Combine(Path.GetTempPath(), "waffle_schedule_preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach ((string skin, ResourceDictionary palette) in skins)
            {
                One(new MeterSettings(new PropertyHandler(dir)), palette, skin, outDir);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Console.WriteLine($"  schedule: {_passed} passed, {_failed} failed");
    }

    private static void One(MeterSettings settings, ResourceDictionary palette, string skin, string outDir)
    {
        var now = new DateTimeOffset(2027, 1, 1, 19, 59, 18, TimeSpan.FromHours(9));
        ScheduleRow Row(ScheduleKind kind, string title, double minutes) => new(kind, title, now.ToUnixTimeMilliseconds() + (long)(minutes * 60_000));
        ScheduleRow[] five =
        [
            Row(ScheduleKind.Shugo, "슈고 페스타", 0.7), Row(ScheduleKind.FieldBoss, "환몽의 카시아", 4.7), Row(ScheduleKind.FieldBoss, "검은 촉수 라와", 8.7),
            Row(ScheduleKind.Custom, "이름이 아주 긴 길드 레이드 알람입니다", 30.7), Row(ScheduleKind.Kaira, "감시자 카이라", 72.7),
        ];
        var vm = new ScheduleTimerViewModel(settings);
        var window = new ScheduleTimerPanel(vm) { Left = -12000, Top = -12000 };
        window.Resources.MergedDictionaries.Add(palette);
        window.Show();
        vm.Update(five, now);
        window.Present(true);
        Pump(150);
        double full = window.ActualHeight;
        Check($"다섯 줄이 다 들어간다 ({full:0})", vm.Rest.Count == 4 && full is > 120 and < 190 && Math.Abs(window.ActualWidth - 226) < 2);
        Check("단계가 줄마다 다르다", vm.Head.Stage == ScheduleStage.Within1 && vm.Rest[0].Stage == ScheduleStage.Within5 && vm.Rest[1].Stage == ScheduleStage.Within10 && vm.Rest[2].Stage == ScheduleStage.Far);
        Check("시각을 말로 붙인다", vm.Head.When == "20:00 시작" && vm.Rest[0].When == "20:04 출현" && vm.Rest[2].When == "20:30 알람");
        Save(window, Path.Combine(outDir, $"schedule_five_{skin}.png"));

        ScheduleRowViewModel kept = vm.Rest[0];
        int changes = 0;
        vm.Head.PropertyChanged += (_, _) => changes++;
        vm.Update(five, now.AddMilliseconds(100));
        vm.Update(five, now.AddMilliseconds(1100));
        Check($"글자가 바뀔 때만 다시 그린다 ({changes})", changes == 1 && ReferenceEquals(kept, vm.Rest[0]) && vm.Head.Remaining == "0:41");

        vm.Update([Row(ScheduleKind.Custom, "이름이 아주 긴 길드 레이드 알람입니다", 72.7)], now);
        Pump(150);
        Check($"한 줄이면 창이 줄어든다 ({window.ActualHeight:0})", vm.RestVisibility == Visibility.Collapsed && window.ActualHeight < full - 60);
        Save(window, Path.Combine(outDir, $"schedule_one_{skin}.png"));
        vm.Update([Row(ScheduleKind.Kaira, "감시자 카이라", -0.2)], now);
        Pump(100);
        Check("시각이 되면 지금이라고 말한다", vm.Head.Remaining == "지금" && vm.Head.Stage == ScheduleStage.Now);
        window.Fade();
        Check("숨은 창은 투명하다", window.Opacity == 0);
        window.Present(true);
        Check("다시 나온다", window.Opacity == 1);
        window.Close();
    }

    private static void Save(Window window, string path)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        const double pad = 16;
        var back = new DrawingVisual();
        double w = root.ActualWidth + (pad * 2), h = root.ActualHeight + (pad * 2);
        using (DrawingContext dc = back.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(92, 122, 142), Color.FromRgb(58, 74, 52), 75), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(pad, pad, root.ActualWidth, root.ActualHeight));
        }

        var bitmap = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(back);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        png.Save(file);
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
