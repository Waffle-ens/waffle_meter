using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Data;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>
/// UI 폴리싱(알림 스택·행 요약 카드·버프/쿨 링 보간) 전용 캡처. <c>WAFFLE_PREVIEW_ONLY=uipolish</c> 로 이것만 돌릴 수
/// 있다 — 전체 하네스는 수 분이 걸리고, 모션은 프레임 단위로 여러 장을 찍어야 해서 따로 돌리는 편이 낫다.
/// 창은 전부 화면 밖(-10000)에 띄우고 RenderTargetBitmap 으로 찍는다.
/// </summary>
internal static class UiPolishPreview
{
    public static void Run(ResourceDictionary palette, string outDir, MeterSettings settings, MeterColorTheme theme)
    {
        Console.WriteLine("=== ui polish ===");
        CaptureAlarmStack(palette, outDir);
        CaptureRowHoverCard(palette, outDir, settings, theme);
        CaptureRingStrip(palette, outDir);
        MeasureRingCpu(palette);
    }

    /// <summary>
    /// 버프 링 보간 필름스트립: 데이터 틱(500ms) 하나 사이를 50ms 간격으로 찍는다. 보간 전에는 이 10장이 전부 같은
    /// 그림이었다(링이 틱에서만 움직였다).
    /// </summary>
    private static void CaptureRingStrip(ResourceDictionary palette, string outDir)
    {
        var vm = new BuffOverlayViewModel();
        vm.Update(new List<OwnerBuffView>
        {
            new(15210000, "원소 강화", 2_400, 4_000, 0, false, true, false, false),
            new(15390000, "강화: 잔불", 6_000, 10_000, 0, false, true, false, false),
        }, grayOnCooldown: false);
        var panel = new BuffOverlayPanel(vm);
        panel.Resources.MergedDictionaries.Insert(0, palette);
        panel.Left = -10000;
        panel.Top = -10000;
        panel.Show();
        panel.Present(true);
        var frames = new List<BitmapSource>();
        for (int i = 0; i < 10; i++)
        {
            Pump(panel.Dispatcher, 50);
            frames.Add(Snap(panel));
        }

        SaveStrip(frames, Path.Combine(outDir, "buff_ring_interp_strip_Dark.png"));
        panel.Close();
    }

    /// <summary>
    /// 링 보간 CPU 실측(합성). 실제 패널을 화면 밖에 띄우고 앱과 같은 데이터 틱(버프 500ms·쿨 250ms)을 돌리며, 보간을
    /// 끈 상태(패널을 Present 하지 않아 구동기가 안 켜진다 — 데이터 틱만)와 켠 상태의 프로세스 CPU 시간을 비교한다.
    /// 앱과 같이 SoftwareOnly 렌더. 레이어드 창 업로드 이후 DWM 합성 비용은 이 프로세스에 안 잡히므로 바닥값이다.
    /// </summary>
    private static void MeasureRingCpu(ResourceDictionary palette)
    {
        Console.WriteLine("=== ring interpolation cpu (synthetic, SoftwareOnly) ===");
        System.Windows.Interop.RenderMode saved = RenderOptions.ProcessRenderMode;
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        try
        {
            const int Seconds = 6;
            RunBuff(palette, interp: false, 2); // JIT·첫 렌더 워밍업 — 측정에서 뺀다
            // 끔/켬을 번갈아 3회씩 돌려 중앙값: 한쪽만 먼저 돌면 워밍업·백그라운드 잡음이 한쪽에 몰린다.
            static double Median(List<double> v) { v.Sort(); return v[v.Count / 2]; }
            foreach ((string label, Func<bool, (double, double)> run) in new (string, Func<bool, (double, double)>)[]
            {
                ("버프 8칸 ", interp => RunBuff(palette, interp, Seconds)),
                ("쿨 16칸  ", interp => RunCooldown(palette, interp, Seconds)),
            })
            {
                var cpu = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
                var rep = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
                for (int r = 0; r < 3; r++)
                {
                    foreach (bool interp in new[] { false, true })
                    {
                        (double c, double p) = run(interp);
                        cpu[interp].Add(c);
                        rep[interp].Add(p);
                    }
                }

                foreach (bool interp in new[] { false, true })
                {
                    Console.WriteLine($"  {label} 보간 {(interp ? "켬" : "끔")}: 코어 {Median(cpu[interp]):F2}% (3회 {string.Join("/", cpu[interp].Select(x => x.ToString("F1")))})  기하 갱신 {Median(rep[interp]):F1}/s");
                }
            }

            (double idle, _) = RunCooldown(palette, interp: true, Seconds, allReady: true);
            Console.WriteLine($"  쿨 16칸 전부 준비(구독 없음): 코어 {idle:F2}%  구동기 {OverlayRingAnimatorRunning()}개");
        }
        finally
        {
            RenderOptions.ProcessRenderMode = saved;
        }
    }

    private static int OverlayRingAnimatorRunning() =>
        (int)(typeof(BuffOverlayPanel).Assembly.GetType("WaffleMeter.App.Wpf.OverlayRingAnimator")!
            .GetProperty("Running")!.GetValue(null)!);

    private static (double CpuPct, double RepaintsPerSec) RunBuff(ResourceDictionary palette, bool interp, int seconds)
    {
        long[] durations = { 10_000, 15_000, 20_000, 30_000, 45_000, 60_000, 90_000, 120_000 };
        var start = System.Diagnostics.Stopwatch.StartNew();
        List<OwnerBuffView> Snapshot()
        {
            long t = start.ElapsedMilliseconds;
            return durations.Select((d, i) => new OwnerBuffView(
                15210000 + i * 10_000, "버프" + i, d - ((t + i * 1_700) % d), d, 0, false, true, false, false)).ToList();
        }

        var vm = new BuffOverlayViewModel();
        vm.Update(Snapshot(), grayOnCooldown: false);
        var panel = new BuffOverlayPanel(vm);
        return Measure(panel, palette, interp, seconds, 500, () => vm.Update(Snapshot(), grayOnCooldown: false),
            () => vm.Slots, "Ring");
    }

    private static (double CpuPct, double RepaintsPerSec) RunCooldown(ResourceDictionary palette, bool interp, int seconds,
        bool allReady = false)
    {
        var start = System.Diagnostics.Stopwatch.StartNew();
        List<SkillCooldownView> Snapshot()
        {
            long t = start.ElapsedMilliseconds;
            return Enumerable.Range(0, 16).Select(i =>
            {
                long total = 5_000 + i * 2_300; // 5s..39.5s
                long rem = allReady ? 0 : total - ((t + i * 900) % total);
                return new SkillCooldownView(i + 1, 15210000 + i * 10_000, "스킬" + i, rem, total, allReady, 15, i);
            }).ToList();
        }

        var vm = new CooldownOverlayViewModel();
        vm.Update(Snapshot());
        var panel = new CooldownOverlayPanel(vm);
        return Measure(panel, palette, interp, seconds, 250, () => vm.Update(Snapshot()), () => vm.Slots, "Wipe");
    }

    private static (double CpuPct, double RepaintsPerSec) Measure(
        Window panel, ResourceDictionary palette, bool interp, int seconds, int tickMs, Action tick,
        Func<System.Collections.IEnumerable> slots, string geometryProperty)
    {
        panel.Resources.MergedDictionaries.Insert(0, palette);
        panel.Left = -10000;
        panel.Top = -10000;
        panel.Show();
        if (interp)
        {
            ((OverlayPanelWindow)panel).Present(true); // OnPresented → 구동기 켜짐(흘러가는 타이머가 있을 때)
        }

        int repaints = 0;
        void Hook()
        {
            foreach (System.ComponentModel.INotifyPropertyChanged s in slots())
            {
                s.PropertyChanged -= OnChanged;
                s.PropertyChanged += OnChanged;
            }
        }

        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == geometryProperty)
            {
                repaints++;
            }
        }

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(tickMs) };
        timer.Tick += (_, _) =>
        {
            tick();
            Hook();
        };
        Hook();
        timer.Start();
        Pump(panel.Dispatcher, 1000); // 워밍업
        repaints = 0;
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        proc.Refresh();
        TimeSpan cpu0 = proc.TotalProcessorTime;
        var wall = System.Diagnostics.Stopwatch.StartNew();
        Pump(panel.Dispatcher, seconds * 1000);
        proc.Refresh();
        double cpuMs = (proc.TotalProcessorTime - cpu0).TotalMilliseconds;
        double wallMs = wall.Elapsed.TotalMilliseconds;
        timer.Stop();
        panel.Close();
        return (cpuMs / wallMs * 100.0, repaints / (wallMs / 1000.0));
    }

    /// <summary>
    /// 미터 행 hover 요약 카드: 실제 미터 창 옆에 실제 카드 템플릿(MeterRowsView 리소스)을 붙여 찍는다. 숫자는 손으로
    /// 만든 스킬/버프 집계를 <see cref="DetailModel.Compute"/> → <see cref="RowHoverSummary.From"/> 로 흘린 것 — 앱과
    /// 같은 경로다. 「전투 강화 주문서」는 가동률이 낮아도 맨 위에 고정돼야 한다.
    /// </summary>
    private static void CaptureRowHoverCard(ResourceDictionary palette, string outDir, MeterSettings settings, MeterColorTheme theme)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var report = new DpsReport
        {
            BattleStart = now - 145_300,
            BattleEnd = now,
            Contributors = new List<User>
            {
                new(1, "콘팡", 1001, JobClass.RANGER, isExecutor: true, power: 656_000),
                new(2, "쌈", 1001, JobClass.GLADIATOR, power: 663_400),
                new(3, "노까", 1002, JobClass.CLERIC, power: 591_700),
            },
            Information = new Dictionary<int, DpsInformation>
            {
                [1] = new DpsInformation(15_000_000, 103_234, 45.1, 45.1),
                [2] = new DpsInformation(11_200_000, 77_081, 33.7, 33.7),
                [3] = new DpsInformation(7_050_000, 48_520, 21.2, 21.2),
            },
        };

        var meterVm = new OverlayViewModel("preview", settings, theme) { Status = "캡처 중" };
        meterVm.Update(report);
        RowViewModel row = meterVm.Rows[0];

        AnalyzedSkill S(int code, string name, int dmg, int hits, int crit, int strong, int perfect, int back, int front) => new()
        {
            SkillCode = code, Name = name, RawSkillCode = code, DamageAmount = dmg, Times = hits, CritTimes = crit,
            DoubleTimes = strong, PerfectTimes = perfect, BackTimes = back, FrontTimes = front, FlaggedTimes = hits,
        };
        var skills = new Dictionary<string, AnalyzedSkill>
        {
            ["15210000"] = S(15210000, "그리폰 화살", 3_900_000, 26, 22, 14, 19, 13, 11),
            ["15220000"] = S(15220000, "속사", 3_100_000, 56, 41, 32, 27, 28, 24),
            ["15230000"] = S(15230000, "송곳 화살", 2_600_000, 11, 8, 9, 9, 6, 4),
            ["15240000"] = S(15240000, "광풍 화살", 2_000_000, 6, 6, 2, 5, 3, 2),
            ["15250000"] = S(15250000, "폭발 화살", 1_900_000, 2, 2, 2, 1, 1, 1),
            ["15260000"] = S(15260000, "지원 사격", 1_500_000, 26, 26, 14, 18, 13, 11),
        };
        var buffs = new List<OperatingData>
        {
            new(152100461, "원소 강화", null, "공격력 증가", 93.2, 1, 15210000, 15),
            new(153900471, "강화: 잔불", null, "불 속성 피해 증가", 40.6, 1, 15390000, 15),
            new(150500301, "냉기의 로브", null, "받는 피해 감소", 20.5, 1, 15050000, 15),
            new(22101051, "용기의 주문서", null, "공격력 증가", 100.0, 1, 22101051),
            new(22104021, "가호의 주문서", null, "방어력 증가", 98.0, 1, 22104021),
            new(RowHoverSummary.PinnedBuffCode, "전투 강화 주문서", null, "피해 증폭", 62.4, 1, RowHoverSummary.PinnedBuffCode),
            new(181900411, "불패의 진언", null, "PVE 피해 증폭 증가", 100.0, 4, 18190000, 18), // 남이 준 버프 — 카드에선 빠진다
        };
        DetailModel model = DetailModel.Compute(skills, buffs, Array.Empty<OperatingData>(), 1, JobClass.RANGER,
            45.1, report.BattleEnd - report.BattleStart);
        RowHoverSummary summary = RowHoverSummary.From(model);
        Console.WriteLine($"  hover buffs: {string.Join(" / ", summary.Buffs.Select(b => (b.Pinned ? "*" : "") + b.Name))}");
        var card = new RowHoverCardViewModel(row, JobClass.RANGER, summary);

        // 실제 미터 창
        var meter = new OverlayWindow { DataContext = meterVm };
        meter.Resources.MergedDictionaries.Insert(0, palette);
        meter.Left = -10000;
        meter.Top = -10000;
        meter.Show();
        Pump(meter.Dispatcher, 300);
        BitmapSource meterBmp = Snap(meter);

        // 카드: MeterRowsView 가 들고 있는 바로 그 템플릿
        var rowsView = new WaffleMeter.App.Wpf.Controls.MeterRowsView();
        var host = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            SizeToContent = SizeToContent.WidthAndHeight, ShowActivated = false, ShowInTaskbar = false,
            Left = -10000, Top = -9000,
            Content = new System.Windows.Controls.ContentControl
            {
                Content = card,
                ContentTemplate = (DataTemplate)rowsView.Resources["RowHoverCardTemplate"],
            },
        };
        host.Resources.MergedDictionaries.Insert(0, palette);
        host.Show();
        Pump(host.Dispatcher, 200);
        BitmapSource cardBmp = Snap(host);
        Save(cardBmp, Path.Combine(outDir, "row_hover_card_Dark.png"));

        // 미터 + 카드 나란히(앱에서는 행 목록 오른쪽 8px, 그 행 윗변에 맞춘다)
        const int Gap = 8;
        int w = meterBmp.PixelWidth + Gap + cardBmp.PixelWidth;
        int h = Math.Max(meterBmp.PixelHeight, cardBmp.PixelHeight + 60);
        var dv = new DrawingVisual();
        using (DrawingContext dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x30, 0x38)), null, new Rect(0, 0, w, h));
            dc.DrawImage(meterBmp, new Rect(0, 0, meterBmp.PixelWidth, meterBmp.PixelHeight));
            dc.DrawImage(cardBmp, new Rect(meterBmp.PixelWidth + Gap, 60, cardBmp.PixelWidth, cardBmp.PixelHeight));
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        Save(rtb, Path.Combine(outDir, "row_hover_meter_Dark.png"));
        meter.Close();
        host.Close();
    }

    /// <summary>
    /// 알림 스택: 정지 상태(아래로 3장 / 위로 3장) + 4번째 카드가 들어오는 순간의 필름스트립(0~240ms, 40ms 간격) +
    /// 가운데 카드가 빠질 때의 리플로 스트립. 실제 <see cref="AlarmToast"/> 를 그대로 쓴다.
    /// </summary>
    private static void CaptureAlarmStack(ResourceDictionary palette, string outDir)
    {
        // 화면 밖 가상 작업 영역 1920x1040. 미터(490x300)를 (-9900,-9900)에 둔 것처럼 기준을 준다.
        var wa = new Rect(-10000, -10000, 1920, 1040);
        var meterTop = new Rect(-9900, -9900, 490, 300);           // 위쪽 → 아래로 쌓인다
        var meterBottom = new Rect(-9900, -10000 + 700, 490, 300);  // 아래쪽 → 위로 쌓인다

        RenderStack(palette, outDir, "alarm_stack_down_Dark.png", wa, meterTop, 3);
        RenderStack(palette, outDir, "alarm_stack_up_Dark.png", wa, meterBottom, 3);

        // 등장 필름스트립: 3장이 떠 있는 상태에서 4번째가 들어온다(기존 3장은 아래로 미끄러진다).
        AlarmToast toast = NewToast(palette, wa);
        for (int i = 0; i < 3; i++)
        {
            toast.Push(Sample(i), meterTop);
        }

        Pump(toast.Dispatcher, 400);
        var frames = new List<BitmapSource>();
        toast.Push(Sample(3), meterTop);
        // 오프라인 스냅샷은 렌더 틱 없이 찍히므로, 첫 장 전에 한 틱을 돌려야 앱의 첫 프레임과 같아진다
        // (앱에서는 MediaContext 가 애니메이션 클럭을 먼저 틱한 뒤 그린다).
        Pump(toast.Dispatcher, 16);
        for (int t = 16; t <= 256; t += 40)
        {
            frames.Add(Snap(toast));
            Pump(toast.Dispatcher, 40);
        }

        SaveStrip(frames, Path.Combine(outDir, "alarm_stack_enter_strip_Dark.png"));
        Console.WriteLine($"  visible={toast.VisibleCount} pending={toast.PendingCount} (4 visible, 0 queued expected)");

        // 대기열: 5번째는 줄을 선다.
        toast.Push(Sample(4), meterTop);
        Console.WriteLine($"  after 5th push: visible={toast.VisibleCount} pending={toast.PendingCount} (4/1 expected)");
        toast.Close();
    }

    private static void RenderStack(ResourceDictionary palette, string outDir, string name, Rect wa, Rect anchor, int count)
    {
        AlarmToast toast = NewToast(palette, wa);
        for (int i = 0; i < count; i++)
        {
            toast.Push(Sample(i), anchor);
            Pump(toast.Dispatcher, 60);
        }

        Pump(toast.Dispatcher, 400);
        Save(Snap(toast), Path.Combine(outDir, name));
        toast.Close();
    }

    private static AlarmToast NewToast(ResourceDictionary palette, Rect wa)
    {
        var toast = new AlarmToast { WorkAreaOverride = _ => wa };
        toast.Resources.MergedDictionaries.Insert(0, palette);
        toast.Left = -10000;
        toast.Top = -10000;
        toast.Show();
        toast.Park();
        return toast;
    }

    private static AlarmToastViewModel Sample(int i)
    {
        var vm = new AlarmToastViewModel();
        switch (i % 5)
        {
            case 0: vm.SetShugo(5); break;
            case 1: vm.SetFieldBoss("라그타", 10, DateTime.Today.AddHours(21).AddMinutes(30)); break;
            case 2: vm.SetCustom("길드 레이드 집합"); break;
            case 3: vm.SetShugo(0); break;
            default: vm.SetCustom("다섯 번째 알림"); break;
        }

        return vm;
    }

    /// <summary>Run the dispatcher (animations included) for roughly <paramref name="ms"/>.</summary>
    internal static void Pump(Dispatcher dispatcher, int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static BitmapSource Snap(Window window)
    {
        int w = Math.Max(1, (int)Math.Ceiling(window.ActualWidth));
        int h = Math.Max(1, (int)Math.Ceiling(window.ActualHeight));
        var layer = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        layer.Render(window);
        // 창 배경이 투명이라 PNG 에서 카드 그림자가 안 보인다 — 어두운 바탕을 깔아 게임 화면 위처럼 읽히게 한다.
        var dv = new DrawingVisual();
        using (DrawingContext dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x30, 0x38)), null, new Rect(0, 0, w, h));
            dc.DrawImage(layer, new Rect(0, 0, w, h));
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    internal static void SaveStrip(IReadOnlyList<BitmapSource> frames, string path)
    {
        int w = frames.Max(f => f.PixelWidth);
        int h = frames.Max(f => f.PixelHeight);
        const int Pad = 6;
        var dv = new DrawingVisual();
        using (DrawingContext dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, frames.Count * (w + Pad), h));
            for (int i = 0; i < frames.Count; i++)
            {
                dc.DrawImage(frames[i], new Rect(i * (w + Pad), 0, frames[i].PixelWidth, frames[i].PixelHeight));
            }
        }

        var rtb = new RenderTargetBitmap(frames.Count * (w + Pad), h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        Save(rtb, path);
    }

    internal static void Save(BitmapSource bmp, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using FileStream fs = File.Create(path);
        encoder.Save(fs);
        Console.WriteLine($"  [ok]   {Path.GetFileName(path)} {bmp.PixelWidth}x{bmp.PixelHeight}");
    }
}
