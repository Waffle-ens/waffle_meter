using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Services;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>시스템 안내 화면(<c>WAFFLE_PREVIEW_ONLY=guidance</c>) — 안내 카드·업데이트 토스트·대기 문구·설정의 진단 줄.</summary>
internal static class GuidancePreview
{
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir, MeterSettings settings, MeterColorTheme theme)
    {
        foreach (string skin in new[] { "Dark", "Light" })
        {
            Toasts(skins[skin], skin, outDir);
            Update(skins[skin], skin, outDir);
            Settings(skins[skin], skin, outDir);
        }

        var vm = new OverlayViewModel("1.7.8", settings, theme, preview: true);
        string idle = vm.WaitTitle;
        int raised = 0;
        vm.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(OverlayViewModel.WaitTitle) ? 1 : 0;
        vm.SetReceiving(true);
        vm.SetReceiving(true);
        Check("대기 문구가 두 상태로 갈리고 바뀔 때만 알린다", idle != vm.WaitTitle && raised == 1);
        vm.Detach();
        Console.WriteLine($"  guidance: {_passed} passed, {_failed} failed");
    }

    private static void Toasts(ResourceDictionary palette, string skin, string outDir)
    {
        var toast = new AlarmToast { WorkAreaOverride = _ => new Rect(-12000, -12000, 1920, 1040) };
        toast.Resources.MergedDictionaries.Add(palette);
        toast.Left = -11500;
        toast.Top = -11500;
        toast.Show();
        try
        {
            int pressed = 0;
            AlarmToastViewModel Guide(CaptureGuideKind kind, bool sticky)
            {
                CaptureGuideText t = CaptureGuideText.For(kind, "windivert");
                var g = new AlarmToastViewModel();
                g.SetGuide(t.Title, t.Body, sticky);
                return g;
            }

            AlarmToastViewModel blocked = Guide(CaptureGuideKind.NoGameTraffic, true);
            AlarmToastViewModel unknown = Guide(CaptureGuideKind.NotRecognized, false);
            unknown.SetAction("다시 보지 않기", () => pressed++);
            var anchor = new Rect(-11500, -11500, 400, 100);
            toast.Push(blocked, anchor);
            toast.Push(unknown, anchor);
            var alarm = new AlarmToastViewModel();
            alarm.SetShugo(5);
            toast.Push(alarm, anchor);
            Wait(400);
            Shoot(toast, Path.Combine(outDir, $"guide_toast_{skin}.png"));

            Check($"{skin}: 계속 떠 있는 안내는 수명이 없다", blocked.Lifetime is null && unknown.Lifetime is not null);
            var cards = Descend(toast).OfType<ContentControl>().Where(c => c is not Button && c.Content is AlarmToastViewModel).ToList();
            double bottom = cards.Max(c => c.TranslatePoint(new Point(0, c.ActualHeight), toast).Y);
            Check($"{skin}: 카드 3장이 창 안에 다 들어간다({bottom:0} ≤ {toast.ActualHeight:0})", cards.Count == 3 && bottom <= toast.ActualHeight + 0.5);
            List<Button> links = Descend(toast).OfType<Button>().Where(b => b.IsVisible && Equals(b.Content, "다시 보지 않기")).ToList();
            Check($"{skin}: 글자 버튼은 그 카드에만 있다", links.Count == 1);
            links[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            toast.Dismiss(blocked);
            Wait(500);
            Check($"{skin}: 버튼은 한 번 실행되고 그 카드가 닫히며, 상황이 풀린 카드도 닫힌다", pressed == 1 && toast.VisibleCount == 1);
        }
        finally
        {
            toast.Close();
        }
    }

    private static void Update(ResourceDictionary palette, string skin, string outDir)
    {
        var vm = new UpdateToastViewModel();
        vm.SetReady("3.6.3", "3.7.0");
        var toast = new UpdateToast { DataContext = vm };
        toast.Resources.MergedDictionaries.Add(palette);
        toast.Left = -11500;
        toast.Top = -11500;
        toast.Show();
        try
        {
            Wait(400);
            Shoot(toast, Path.Combine(outDir, $"update_toast_{skin}.png"));
            Check($"{skin}: 현재 → 최신 버전과 「나중에」",
                vm.Description.Contains("v3.6.3 → v3.7.0") && Descend(toast).OfType<Button>().Any(b => b.IsVisible && Equals(b.Content, "나중에")));
        }
        finally
        {
            toast.Close();
        }
    }

    private static void Settings(ResourceDictionary palette, string skin, string outDir)
    {
        string dir = Path.Combine(Path.GetTempPath(), "waffle_guidance_preview");
        Directory.CreateDirectory(dir);
        var props = new PropertyHandler(dir);
        var ms = new MeterSettings(props);
        var svm = new SettingsViewModel(new MeterServices(props), ms, new MeterColorTheme(props), new SkinManager(props),
            new OverlayController(new OverlayWindow(), props), new HotkeyHandler(props),
            new BuffPresetManager(ms, _ => { }, _ => { }), new GameOptimizerService())
        {
            LastUpdateFailure = () => new UpdateFailureRecord(DateTimeOffset.Now, "3.6.3", UpdateFailureKind.RateLimited, "HttpRequestException(403): rate limit"),
        };
        UpdateFailure failure = UpdateFailureAdvice.Describe(new UnauthorizedAccessException("Access denied"));

        void Shot(string nav, string name)
        {
            svm.SelectedNav = nav;
            var w = new SettingsWindow(svm) { Left = -11500, Top = -11500 };
            w.Resources.MergedDictionaries.Add(palette);
            w.Show();
            Wait(150);
            if (w.FindName("ContentScroll") is ScrollViewer scroll)
            {
                scroll.ScrollToBottom();
            }

            Wait(100);
            Shoot(w, Path.Combine(outDir, $"guide_settings_{name}_{skin}.png"));
            int copy = Descend(w).OfType<Button>().Count(b => b.IsVisible && Equals(b.Content, "진단 정보 복사"));
            Check($"{skin}/{name}: 진단 정보 복사 버튼 수 {copy}", copy == (name == "last" ? 0 : 1));
            w.Close();
        }

        svm.ApplyUpdateStatus(new UpdateService.CheckStatus(UpdateService.CheckState.Idle, string.Empty));
        Check($"{skin}: 재시작 뒤 지난 실패가 보인다", svm.LastUpdateFailureText.Contains("네트워크 N3"));
        Shot("display", "last");
        svm.ApplyUpdateStatus(new UpdateService.CheckStatus(UpdateService.CheckState.Failed, failure.Summary, failure));
        Check($"{skin}: 지금 실패에는 분류 코드가 붙고 지난 실패 줄은 비운다",
            svm.UpdateStatusDetail.StartsWith("디스크·권한 D1") && svm.LastUpdateFailureText.Length == 0);
        Shot("display", "failed");
        Shot("advanced", "advanced");
    }

    private static IEnumerable<DependencyObject> Descend(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(root, i);
            yield return c;
            foreach (DependencyObject d in Descend(c))
            {
                yield return d;
            }
        }
    }

    private static void Shoot(Window w, string path)
    {
        w.UpdateLayout();
        var content = (FrameworkElement)w.Content;
        var visual = new DrawingVisual();
        double width = Math.Max(1, w.ActualWidth), height = Math.Max(1, w.ActualHeight);
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x55, 0x60, 0x6B)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, width, height) }, null, new Rect(0, 0, width, height));
        }

        var bmp = new RenderTargetBitmap((int)(width * 1.5), (int)(height * 1.5), 144, 144, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using FileStream fs = File.Create(path);
        png.Save(fs);
    }

    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
