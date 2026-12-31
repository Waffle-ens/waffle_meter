using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Services;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>오버레이 배치 화면(<c>WAFFLE_PREVIEW_ONLY=layout</c>). 화면 밖에 2560×1440 으로 띄운다.</summary>
internal static class OverlayLayoutPreview
{
    private const int Away = -14000;
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // 앱의 기본값
        string dir = Path.Combine(Path.GetTempPath(), "waffle_layout_preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach ((string skin, ResourceDictionary palette) in skins)
            {
                Application.Current.Resources.MergedDictionaries.Add(palette);
                try
                {
                    One(dir, skin, outDir);
                }
                finally
                {
                    Application.Current.Resources.MergedDictionaries.Remove(palette);
                }
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Console.WriteLine($"  layout: {_passed} passed, {_failed} failed");
    }

    private static void One(string dir, string skin, string outDir)
    {
        var props = new PropertyHandler(dir);
        var settings = new MeterSettings(props);
        var services = new MeterServices(props);
        string json = Path.Combine(AppContext.BaseDirectory, "json");
        if (Directory.Exists(json))
        {
            services.LoadCatalogs(json);
        }

        var watch = Stopwatch.StartNew();
        OverlayViewModel sample = LayoutPreviewSample.CreateViewModel(services, settings, new MeterColorTheme(props), () => skin == "Light");
        var shots = new Dictionary<string, OverlaySamples.Shot>
        {
            ["meter"] = OverlaySamples.Take(new OverlayWindow { DataContext = sample, Width = 490 }),
            ["buff"] = OverlaySamples.Buffs(settings, 2000),
            ["cooldown"] = OverlaySamples.Cooldowns(settings, 394, 0),
            ["direction"] = OverlaySamples.Direction(PreferredAttackDirection.Off),
            ["schedule"] = OverlaySamples.Schedule(settings),
        };
        sample.Detach();
        Console.WriteLine($"  {skin}: 견본 {watch.ElapsedMilliseconds}ms, " + string.Join(" ", shots.Select(s => $"{s.Key}={s.Value.Size.Width:0}x{s.Value.Size.Height:0}")));
        Check("견본이 모두 그려진다", shots.Values.All(s => s.Picture is not null && s.Size.Width > 40 && s.Size.Height > 30));
        Check("미터 견본에 네 줄이 들어간다", shots["meter"].Size.Height > 280);
        Check("쿨타임 견본이 줄을 바꾼다", shots["cooldown"].Size.Width <= 395 && shots["cooldown"].Size.Height > 90);

        OverlayLayoutItem Item(string id, string name, double x, double y, bool on = true, Func<LayoutRect, (double, double)>? follow = null) => new()
        {
            Id = id, Name = name, On = on, Follow = follow, StartFollowing = follow is not null,
            Start = new LayoutRect(x, y, shots[id].Size.Width, shots[id].Size.Height), DefaultX = 60, DefaultY = 200,
        };
        (OverlayLayoutWindow, OverlayLayout) Open()
        {
            var w = new OverlayLayoutWindow();
            w.Cover(new System.Drawing.Rectangle(Away, 0, 2560, 1440));
            var layout = new OverlayLayout(
            [
                Item("meter", "미터", 90, 260), Item("buff", "버프 오버레이", 1000, 960), Item("cooldown", "스킬 쿨타임", 1000, 1016, on: false),
                Item("direction", "공격 방향", 0, 0, on: false, follow: m => (m.X, m.Bottom + 12)), Item("schedule", "일정 타이머", 1700, 300),
            ], [new LayoutRect(0, 0, 2560, 1440)]);
            w.Begin(layout, i => shots[i.Id].Picture);
            Pump(200);
            return (w, layout);
        }

        (OverlayLayoutWindow window, OverlayLayout layout) = Open();
        Check($"덮개가 화면을 다 덮는다 ({window.ActualWidth:0}x{window.ActualHeight:0})", window.ActualWidth is 2560 && window.ActualHeight is 1440);
        var tags = (Canvas)window.FindName("Tags");
        Check("이름표가 다른 견본을 가리지 않는다", TagsClear(tags, layout));

        OverlayLayoutItem schedule = layout.Items[4];
        layout.Select(schedule);
        window.DragTo(schedule, 1650, 264, snap: true);
        Pump(60);
        Check("윗변이 미터에 붙고 안내선이 뜬다", schedule.Rect.Y == 260 && ((UIElement)window.FindName("GuideH")).IsVisible && !((UIElement)window.FindName("GuideV")).IsVisible);
        Save(window, Path.Combine(outDir, $"layout_edit_{skin}.png"));
        Press(window, Key.Right);
        Check("방향키는 1px", schedule.Rect.X == 1651);
        Press(window, Key.Tab);
        Check("Tab 은 다음 창을 고른다", layout.Selected == layout.Items[0]);

        var bar = (FrameworkElement)window.FindName("Bar");
        double before = Canvas.GetTop(bar);
        window.DragTo(layout.Items[0], 1000, 10, snap: false);
        Pump(60);
        Check("막대가 고른 견본을 비켜 아래로 간다", before < 100 && Canvas.GetTop(bar) > 1200);
        Check("자리를 정한 적 없는 창은 미터를 따라간다", layout.Items[3].Rect.X == 1000 && !layout.Items[3].Changed);

        if (skin == "Dark")
        {
            Drag(window, layout.Items[0]);
        }

        Press(window, Key.Escape);
        Pump(60);
        Check("바꾼 것이 있으면 Esc 가 묻는다", window.Confirming && window.IsVisible);
        Save(window, Path.Combine(outDir, $"layout_confirm_{skin}.png"));
        double x = layout.Items[0].Rect.X;
        Press(window, Key.Left);
        Check("묻는 동안 방향키는 견본을 옮기지 않는다", layout.Items[0].Rect.X == x);
        Press(window, Key.Escape);
        Check("다시 Esc 면 계속 편집한다", !window.Confirming);
        window.Close();
        Check("Alt+F4 도 묻는다", window.Confirming && window.IsVisible);
        Press(window, Key.Enter);
        Check("Enter 는 적용하고 닫는다", window.Applied && !window.IsVisible);

        (window, _) = Open();
        Press(window, Key.Escape);
        Check("바꾼 것이 없으면 Esc 로 바로 닫힌다", !window.IsVisible && !window.Applied);
    }

    private static bool TagsClear(Canvas tags, OverlayLayout layout) =>
        tags.Children.OfType<Border>().Where(t => t.IsVisible).Select(t => new LayoutRect(Canvas.GetLeft(t), Canvas.GetTop(t), t.ActualWidth, t.ActualHeight))
            .All(t => layout.Items.All(i => !i.Rect.Intersects(t)));

    private static void Drag(OverlayLayoutWindow window, OverlayLayoutItem item)
    {
        var clock = Stopwatch.StartNew();
        TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime, last = default;
        int frames = 0;
        void Step(object? s, EventArgs e)
        {
            TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
            if (now != last)
            {
                last = now;
                frames++;
                double t = clock.Elapsed.TotalSeconds;
                window.DragTo(item, 900 + (400 * Math.Sin(t * 3)), 500 + (250 * Math.Cos(t * 2)), snap: true);
            }
        }

        CompositionTarget.Rendering += Step;
        Pump(3000);
        CompositionTarget.Rendering -= Step;
        double secs = clock.Elapsed.TotalSeconds, load = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / secs * 100;
        Console.WriteLine($"  끌기: {frames / secs:0}fps, CPU 코어 하나의 {load:0}%");
        Check("끄는 동안 60fps 이상", frames / secs >= 60);
    }

    private static void Press(Window window, Key key)
    {
        PresentationSource source = PresentationSource.FromVisual(window)!;
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static void Save(Window window, string path)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var back = new DrawingVisual();
        using (DrawingContext dc = back.RenderOpen())
        {
            var all = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(107, 140, 160), Color.FromRgb(63, 80, 56), 75), null, all);
            dc.DrawRectangle(new VisualBrush(root), null, all);
        }

        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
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
