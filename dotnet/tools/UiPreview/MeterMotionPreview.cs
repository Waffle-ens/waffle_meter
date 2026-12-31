using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Data;
using WaffleMeter.Capture;
using WaffleMeter.Services;
using WaffleMeter.Stats;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>미터 움직임(<c>WAFFLE_PREVIEW_ONLY=motion</c>) — 이어짐·끝값·재사용 행의 폭, 그리고 꺼짐 대비 CPU.
/// CPU 는 다른 일과 겹치면 틀리므로 이 모드는 혼자 돌린다.</summary>
internal static class MeterMotionPreview
{
    private static int _passed, _failed;
    private static readonly string[] Names = ["콘팡", "쌈", "가나다라마바사아자차", "노까", "빛의사제", "A", "긴닉네임테스트", "호법", "정령왕", "살성이"];

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            Console.WriteLine("  motion: Windows 애니메이션 효과가 꺼져 있어 확인할 수 없음");
            return;
        }

        string dir = Path.Combine(Path.GetTempPath(), "waffle_motion_preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        RenderMode saved = RenderOptions.ProcessRenderMode;
        try
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // 앱과 같다
            foreach (MeterLayout layout in MeterLayout.All)
            {
                Behaviour(skins["Dark"], outDir, layout, Path.Combine(dir, layout.Id));
            }

            Console.WriteLine($"  motion: {_passed} passed, {_failed} failed");
            using (Process self = Process.GetCurrentProcess())
            {
                self.ProcessorAffinity = (nint)0b1100; // 성능이 다른 코어를 오가면 같은 일의 CPU 시간이 몇 배씩 튄다
            }

            Cpu(skins["Dark"], dir, 10, 500, false, motion: true); // 첫 회는 JIT·글꼴 적재가 섞여 버린다
            foreach ((int people, int interval, bool skin) in new[] { (4, 500, false), (10, 500, false), (10, 300, false) })
            {
                // 번갈아 재서 중앙값을 쓴다 — 한 번씩만 재면 회차 차이가 켜짐/꺼짐 차이보다 크다.
                var off = new List<double>();
                var on = new List<double>();
                for (int i = 0; i < 3; i++)
                {
                    off.Add(Cpu(skins["Dark"], dir, people, interval, skin, motion: false));
                    on.Add(Cpu(skins["Dark"], dir, people, interval, skin, motion: true));
                }

                string All(List<double> v) => $"{v.Order().ElementAt(1):F1}% [{string.Join(' ', v.Select(x => x.ToString("F1")))}]";
                Console.WriteLine($"  cpu {people}명 {interval}ms{(skin ? " 게이지 스킨" : "")}: 꺼짐 {All(off)} → 켜짐 {All(on)} (코어 1개 기준)");
            }
        }
        finally
        {
            RenderOptions.ProcessRenderMode = saved;
            Directory.Delete(dir, recursive: true);
        }
    }

    private static DpsReport Report(double[] dps, long hp, long start = 1_000, int boss = 999)
    {
        double sum = dps.Sum();
        return new DpsReport
        {
            BattleStart = start,
            BattleEnd = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Target = new MobInfo(boss, new Mob(2320171, "완성체 베르크", true), remainHp: hp, maxHp: 1_000),
            Contributors = dps.Select((_, i) => new User(i + 1, Names[i], 1001 + i % 3, JobClass.SORCERER, isExecutor: i == 0, power: 500_000 + i * 9_000)).ToList(),
            Information = dps.Select((d, i) => (d, i)).ToDictionary(
                x => x.i + 1, x => new DpsInformation(x.d * 100, x.d, x.d / sum * 100, x.d / sum * 100)),
        };
    }

    private static (OverlayViewModel Vm, OverlayWindow Window, MeterSettings Settings) Open(
        ResourceDictionary palette, string dir, string? layout = null)
    {
        Directory.CreateDirectory(dir);
        var props = new PropertyHandler(dir);
        var settings = new MeterSettings(props);
        if (layout is not null)
        {
            settings.MeterLayoutId = layout;
        }

        var vm = new OverlayViewModel("1.0.0", settings, new MeterColorTheme(props));
        vm.SetLiveFeed(true);
        var window = new OverlayWindow { DataContext = vm, ShowActivated = false, Left = -10000, Top = -10000, Width = 460 };
        window.Resources.MergedDictionaries.Add(palette);
        window.Show();
        return (vm, window, settings);
    }

    private static void Behaviour(ResourceDictionary palette, string outDir, MeterLayout layout, string dir)
    {
        string at = $" ({layout.Id})";
        (OverlayViewModel vm, OverlayWindow window, MeterSettings settings) = Open(palette, dir, layout.Id);
        vm.Update(Report([400_000, 300_000, 100_000], 900));
        Check("첫 갱신은 움직임 없이 놓인다" + at, !vm.MotionRunning && vm.Rows[0].Motion!.BarRatio == 1.0);
        Pump(window, 100);

        var strip = new List<BitmapSource>();
        vm.Update(Report([300_000, 450_000, 250_000], 700));
        RowMotion riser = vm.Rows[0].Motion!, faller = vm.Rows[1].Motion!;
        Check("올라온 행은 옛 자리에서 출발한다" + at, vm.Rows[0].Id == 2 && riser.Offset == 1 && faller.Offset == -1);
        Check("숫자와 게이지는 그 사람의 옛 값에서 출발한다" + at, riser.DamageText == "300,000/s" && riser.BarRatio == 0.75 && faller.BarRatio == 1.0);
        Check("보스 체력이 옛 값에서 줄어든다" + at, vm.TargetHpRatio == 0.9);
        for (int i = 0; i < 6; i++)
        {
            strip.Add(Snap(window, palette));
            Pump(window, 35);
        }

        Pump(window, 400);
        strip.Add(Snap(window, palette));
        if (layout.Id == MeterLayout.All[0].Id)
        {
            SaveStrip(strip, Path.Combine(outDir, "motion_strip_Dark.png"));
        }

        Check("끝나면 집계값 그대로이고 프레임도 멈춘다" + at,
            !vm.MotionRunning && vm.TargetHpRatio == 0.7
            && vm.Rows.All(r => r.Motion!.Offset == 0 && r.Motion.BarRatio == r.BarRatio && r.Motion.DamageText == r.DamageText && r.Motion.PercentText == r.PercentText));

        vm.Update(Report([300_000, 450_000, 250_000], 950));
        Check("보스 체력이 늘면 바로 놓는다" + at, vm.TargetHpRatio == 0.95 && !vm.MotionRunning);
        vm.Update(Report([100_000, 50_000, 25_000], 400, start: 2_000));
        Check("새 전투는 이전 값에서 이어지지 않는다" + at, !vm.MotionRunning && vm.TargetHpRatio == 0.4 && vm.Rows.All(r => r.Motion!.Offset == 0));

        settings.LowSpecMode = true;
        vm.Update(Report([50_000, 100_000, 25_000], 300, start: 2_000));
        Check("저사양 모드에서는 바로 바뀐다" + at, !vm.MotionRunning && vm.Rows[0].Motion!.DamageText == "100,000/s" && settings.MeterMotion);
        settings.LowSpecMode = false;

        // 재사용된 행: 순서를 여러 번 뒤섞은 창과 새로 연 창의 배치가 같아야 한다(앞사람 폭에 갇히면 여기서 갈린다).
        double[][] orders = [[9, 8, 7, 6, 5, 4, 3], [3, 4, 5, 6, 7, 8, 9], [1_234_567, 5, 900_000, 77, 40_000, 3, 1_000_000], [500_000, 90_000, 450_000, 80_000, 700_000, 60_000, 650_000]];
        foreach (double[] order in orders)
        {
            vm.Update(Report(order, 200, start: 2_000));
            Pump(window, 60); // 끝나기 전에 다음 갱신이 오는 경우까지
        }

        Pump(window, 500);
        (OverlayViewModel freshVm, OverlayWindow fresh, _) = Open(palette, dir + "_fresh", layout.Id);
        freshVm.Update(Report(orders[^1], 200, start: 2_000));
        Pump(fresh, 300);
        double[] moved = Widths(window), direct = Widths(fresh);
        if (!moved.SequenceEqual(direct))
        {
            Console.WriteLine("  다른 칸: " + string.Join(" ", moved.Zip(direct).Select((p, i) => (p, i)).Where(x => x.p.First != x.p.Second).Take(12).Select(x => $"[{x.i}] {x.p.First}/{x.p.Second}")));
        }

        Check("뒤섞인 뒤의 배치가 새 창과 같다" + at, moved.Length > 20 && moved.SequenceEqual(direct));
        fresh.Close();
        window.Close();
        vm.Detach();
        Check("떼면 프레임이 멈춘다" + at, !vm.MotionRunning);
    }

    private static double[] Widths(Window window)
    {
        var found = new List<double>();
        void Walk(DependencyObject node)
        {
            if (node is TextBlock { DataContext: RowViewModel, IsVisible: true } text) // 접힌 칸은 옛 자리를 들고 있어도 그려지지 않는다
            {
                found.Add(Math.Round(text.ActualWidth, 2));
                found.Add(Math.Round(text.TranslatePoint(new Point(), window).X, 2));
            }

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                Walk(VisualTreeHelper.GetChild(node, i));
            }
        }

        Walk(window);
        return found.ToArray();
    }

    private static double Cpu(ResourceDictionary palette, string dir, int people, int interval, bool skin, bool motion)
    {
        (OverlayViewModel vm, OverlayWindow window, MeterSettings settings) = Open(palette, Path.Combine(dir, $"cpu{Guid.NewGuid():N}"));
        settings.MeterMotion = motion;
        settings.RefreshIntervalMs = interval;
        settings.NameFxMode = "static"; // 스킨의 색 채움만 — 원래 돌던 스킨 애니메이션이 차이를 덮지 않게
        if (skin)
        {
            string entries = string.Join(',', Enumerable.Range(0, people).Select(i =>
                $"{{\"h\":\"{StatsIdentity.CharacterIdentityHash(1001 + i % 3, Names[i])}\",\"e\":\"syrup\",\"k\":\"both\",\"g\":\"berryglaze\"}}"));
            vm.SetNameFxRoster(NameFxRoster.Parse($"{{\"schemaVersion\":1,\"entries\":[{entries}]}}", 0,
                NameFxPalette.IsKnownNameEffect, NameFxPalette.IsKnownGauge));
        }

        int tick = 0;
        void Next()
        {
            tick++;
            vm.Update(Report(Enumerable.Range(0, people)
                .Select(i => 500_000 - i * 30_000 + 45_000 * Math.Sin(tick * 0.7 + i * 1.9)).ToArray(), Math.Max(1, 1_000 - tick)));
        }

        Next();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(interval) };
        timer.Tick += (_, _) => Next();
        timer.Start();
        Pump(window, 400);
        GC.Collect(); // 앞 회차가 버린 창·비트맵의 수거가 이 회차에 섞이지 않게
        GC.WaitForPendingFinalizers();
        using Process process = Process.GetCurrentProcess();
        TimeSpan before = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        Pump(window, 2_000);
        process.Refresh();
        double percent = (process.TotalProcessorTime - before).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100;
        timer.Stop();
        window.Close();
        vm.Detach();
        return percent;
    }

    private static void Pump(Window window, int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static BitmapSource Snap(Window window, ResourceDictionary palette)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (DrawingContext dc = back.RenderOpen())
        {
            dc.DrawRectangle((Brush)palette["Skin.PanelBg"], null, new Rect(root.RenderSize));
        }

        bitmap.Render(back);
        bitmap.Render(root);
        bitmap.Freeze();
        return bitmap;
    }

    private static void SaveStrip(List<BitmapSource> frames, string path)
    {
        const int gap = 8, columns = 4;
        int w = frames.Max(f => f.PixelWidth) + gap, h = frames.Max(f => f.PixelHeight) + gap;
        var sheet = new DrawingVisual();
        using (DrawingContext dc = sheet.RenderOpen())
        {
            for (int i = 0; i < frames.Count; i++)
            {
                dc.DrawImage(frames[i], new Rect(i % columns * w, i / columns * h, frames[i].PixelWidth, frames[i].PixelHeight));
            }
        }

        var bitmap = new RenderTargetBitmap(w * columns, h * ((frames.Count + columns - 1) / columns), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(sheet);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        png.Save(file);
    }
}
