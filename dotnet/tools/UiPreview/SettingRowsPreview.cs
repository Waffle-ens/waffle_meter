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

/// <summary>설정 줄의 변경 표시와 되돌리기(<c>WAFFLE_PREVIEW_ONLY=rows</c>).</summary>
internal static class SettingRowsPreview
{
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        string dir = Path.Combine(Path.GetTempPath(), "waffle_rows_preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach ((string skin, ResourceDictionary palette) in skins)
            {
                One(palette, skin, outDir, Path.Combine(dir, skin));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Console.WriteLine($"  rows: {_passed} passed, {_failed} failed");
    }

    private static void One(ResourceDictionary palette, string skin, string outDir, string dir)
    {
        Directory.CreateDirectory(dir);
        var props = new PropertyHandler(dir);
        var settings = new MeterSettings(props);
        var services = new MeterServices(props);
        var skinManager = new SkinManager(props);
        var theme = new MeterColorTheme(props);
        var overlay = new OverlayController(new OverlayWindow(), props);
        var hotkeys = new HotkeyHandler(props);
        var presets = new BuffPresetManager(settings, _ => { }, _ => { });
        var svm = new SettingsViewModel(services, settings, theme, skinManager, overlay, hotkeys, presets, new GameOptimizerService());
        svm.BundleApplier = new SettingsBundleApplier(services, settings, theme, skinManager, overlay, hotkeys, presets, new SkillVisibility(props));
        SettingsWindow Open()
        {
            var w = new SettingsWindow(svm) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000 };
            w.Resources.MergedDictionaries.Add(palette);
            w.Show();
            Pump(300);
            return w;
        }

        SettingsWindow window = Open();
        SettingRowMarks marks = window.RowMarks;
        Check($"새로 깐 상태에는 표시가 없다 ({skin}: {marks.ModifiedRowCount})", marks.ModifiedRowCount == 0);
        Check($"되돌릴 수 있는 줄을 거의 다 찾는다 ({marks.RowCount})", marks.RowCount >= 80);

        Search(window, svm, palette, skin, outDir);
        settings.RowHeight = 52;
        settings.PinOwnRowToTop = !settings.PinOwnRowToTop;
        settings.MeterOpacity = 0.55;
        Pump(100);
        Check($"바꾼 줄에만 표시가 뜬다 ({marks.ModifiedRowCount})", marks.ModifiedRowCount == 3);
        svm.SelectedNav = "look";
        Pump(200);
        Check("가로로 넘치지 않는다", window.FindName("ContentScroll") is ScrollViewer { ScrollableWidth: 0 });
        Save(window, palette, Path.Combine(outDir, $"rows_{skin}.png"));
        Buttons(window).First(b => b.IsVisible && Equals(b.Content, "↺")).BringIntoView();
        Pump(200);
        Save(window, palette, Path.Combine(outDir, $"rows_scrolled_{skin}.png"));

        Button undo = Buttons(window).First(b => b.IsVisible && Equals(b.Content, "↺"));
        undo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Pump(100);
        Check($"↺ 는 그 줄만 되돌린다 ({marks.ModifiedRowCount})", marks.ModifiedRowCount == 2);
        Button[] sections = Buttons(window).Where(b => b.IsVisible && b.Content is string s && s.StartsWith("↺ 초기화", StringComparison.Ordinal)).ToArray();
        Check($"섹션 머리에 개수가 붙는다 ({string.Join(" | ", sections.Select(b => b.Content))})", sections.Length == 1 && (string)sections[0].Content == "↺ 초기화 1");
        Check($"쪽 머리가 그 쪽에서 바뀐 것만 센다 ({((TextBlock)window.FindName("PageResetCount")).Text})", ((TextBlock)window.FindName("PageResetCount")).Text == "1" && ((Button)window.FindName("PageReset")).IsEnabled);
        svm.ResetKeys(["rowHeight", "pinOwnRowToTop", "meterOpacity"]);
        Pump(100);
        Check("전부 되돌리면 표시가 사라지고 저장 파일에서도 지워진다", marks.ModifiedRowCount == 0 && !((Button)window.FindName("PageReset")).IsEnabled && props.GetProperty("rowHeight") is null && settings.RowHeight != 52);

        settings.RowHeight = 52;
        settings.MeterOpacity = 0.55;
        settings.MemoOpacity = 0.5;
        svm.ExportFull();
        svm.ResetKeys(["rowHeight", "meterOpacity", "memo.opacity"]);
        svm.ImportText = svm.LastExportedCode;
        svm.PreviewPastedCode();
        svm.ImportGroups[^1].IsSelected = false;
        svm.SelectedNav = "advanced";
        Pump(300);
        Check($"설정 코드가 묶음별로 나뉜다 ({string.Join(" | ", svm.ImportGroups.Select(g => g.Title))})", svm.ImportGroups.Count >= 2);
        Buttons(window).First(b => b.IsVisible && b.Content is string s && s.EndsWith("개 적용", StringComparison.Ordinal)).BringIntoView();
        Pump(200);
        Save(window, palette, Path.Combine(outDir, $"rows_import_{skin}.png"));

        theme.UserBarFrom = "#123456";
        Pump(150);
        Check($"테마 색을 바꾸면 섹션에 표시된다 ({skin})", svm.ModifiedLabels(["theme"]).Count == 1);
        window.GoToSetting(BattleHistoryRetention.Key);
        Pump(300);
        TextBlock keep = Titles(window).First(t => t.IsVisible && t.Text == "보관 개수");
        var page = (FrameworkElement)window.FindName("ContentScroll");
        Point at = keep.TransformToAncestor(window).Transform(default), top = page.TransformToAncestor(window).Transform(default);
        Check("전투 기록의 「변경」이 보관 개수 줄을 연다", keep.IsVisible && at.Y > top.Y && at.Y < top.Y + page.ActualHeight);
        Save(window, palette, Path.Combine(outDir, $"rows_keep_{skin}.png"));
        window.Close();

        var dialog = new ResetDisplayDialog(["행 높이", "내 캐릭터 최상단 고정"], "크기와 글꼴");
        dialog.Resources.MergedDictionaries.Add(palette);
        dialog.ShowInTaskbar = dialog.ShowActivated = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = dialog.Top = -12000;
        dialog.Show();
        Pump(200);
        Save(dialog, palette, Path.Combine(outDir, $"rows_dialog_{skin}.png"));
        dialog.Close();
    }

    private static void Search(SettingsWindow window, SettingsViewModel svm, ResourceDictionary palette, string skin, string outDir)
    {
        var box = (TextBox)window.FindName("SearchBox");
        var results = (ListBox)window.FindName("SearchResults");
        var scroll = (ScrollViewer)window.FindName("ContentScroll");
        void Press(System.Windows.Input.Key key)
        {
            box.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, key)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            });
            Pump(60);
        }

        int stolen = 0; // 검색 목록은 검색칸에 포커스가 있을 때만 열린다
        box.LostKeyboardFocus += (_, e) => stolen += e.NewFocus is null ? 1 : 0;
        window.Activate();
        box.Focus();
        Pump(100);
        if (!box.IsKeyboardFocusWithin)
        {
            Console.WriteLine("  검색: 이 PC 에서 창이 포커스를 못 받아 건너뜀");
            _failed++;
            return;
        }

        Check("빈 검색칸은 목록을 펼치지 않는다", !window.IsSearchOpen);
        box.Text = "ㅌㅁㄷ";
        Pump(100);
        Check($"초성으로 펼쳐진다 ({results.Items.Count})", window.IsSearchOpen && results.Items.Count >= 2 && results.SelectedIndex == 0);
        box.Text = "투명";
        Pump(150);
        Save(window, palette, Path.Combine(outDir, $"rows_search_{skin}.png"));
        Press(System.Windows.Input.Key.Up);
        Check("위로 누르면 맨 끝으로 돈다", results.SelectedIndex == results.Items.Count - 1);
        Press(System.Windows.Input.Key.Down);
        Check("아래로 누르면 처음으로 돈다", results.SelectedIndex == 0);
        box.Text = "메모 투명";
        Pump(100);
        Press(System.Windows.Input.Key.Enter);
        Pump(200);
        Check("고르면 그 탭으로 가고 목록이 닫힌다", svm.SelectedNav == "memo" && !window.IsSearchOpen);
        box.Text = "그로기";
        Pump(100);
        var target = (SettingsSearchResult)results.SelectedItem;
        Press(System.Windows.Input.Key.Enter);
        Pump(250);
        double y = target.Hit.Title.TranslatePoint(default, scroll).Y;
        Check($"그 줄이 화면에 보인다 ({y:0})", svm.SelectedNav == "alarms" && y >= 0 && y < scroll.ViewportHeight - 40);
        Save(window, palette, Path.Combine(outDir, $"rows_search_go_{skin}.png"));
        box.Text = "일정 타이머";
        Pump(100);
        Press(System.Windows.Input.Key.Enter);
        Pump(250);
        scroll.ScrollToBottom();
        Pump(100);
        Save(window, palette, Path.Combine(outDir, $"rows_schedule_{skin}.png"));
        box.Text = "없는설정이름";
        Pump(100);
        Check("없으면 없다고 말한다", window.IsSearchOpen && results.Items.Count == 0);
        Save(window, palette, Path.Combine(outDir, $"rows_search_none_{skin}.png"));
        Press(System.Windows.Input.Key.Escape);
        Check("Esc 는 목록만 닫는다", !window.IsSearchOpen && box.Text.Length > 0 && window.IsVisible);
        Press(System.Windows.Input.Key.Escape);
        Check("한 번 더 누르면 글자를 지운다", box.Text.Length == 0);

        // 모든 결과가 실제로 갈 수 있는 자리인지.
        int bad = 0;
        foreach (string word in new[] { "알림", "표시", "단축", "버프", "색", "창", "dps", "통계", "초기화", "캡처" })
        {
            box.Text = word;
            Pump(20);
            foreach (SettingsSearchResult r in results.Items.OfType<SettingsSearchResult>().Take(4).ToArray())
            {
                box.Text = string.Empty;
                box.Text = word;
                Pump(10);
                results.SelectedItem = results.Items.OfType<SettingsSearchResult>().First(x => ReferenceEquals(x.Hit.Title, r.Hit.Title));
                Press(System.Windows.Input.Key.Enter);
                double at = r.Hit.Title.TranslatePoint(default, scroll).Y;
                if (svm.SelectedNav != r.Hit.Entry.Tab || !r.Hit.Title.IsVisible || at < -1 || at > scroll.ViewportHeight) { bad++; Console.WriteLine($"  못 감: {r} y={at:0} 포커스={box.IsKeyboardFocusWithin} 활성={window.IsActive}"); }
            }
        }

        Check($"어느 결과로도 갈 수 있다 (못 간 것 {bad})", bad == 0);
        if (stolen > 0)
        {
            Console.WriteLine($"  ⚠️ 다른 창이 포커스를 {stolen}번 가져갔다 — 위 검색 실패는 혼자 다시 돌려 확인할 것");
        }
        box.Clear();
        svm.SelectedNav = "display";
        Pump(2700); // 테두리가 스스로 사라질 때까지
    }

    private static IEnumerable<Button> Buttons(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if (child is Button b)
            {
                yield return b;
            }

            foreach (Button found in Buttons(child))
            {
                yield return found;
            }
        }
    }

    private static IEnumerable<TextBlock> Titles(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            foreach (TextBlock hit in child is TextBlock t ? [t] : Titles(child))
            {
                yield return hit;
            }
        }
    }

    private static void Save(Window window, ResourceDictionary palette, string path)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (DrawingContext dc = back.RenderOpen())
        {
            dc.DrawRectangle((Brush)palette["Skin.PanelBg"], null, new Rect(root.RenderSize));
        }

        bitmap.Render(back);
        bitmap.Render(root);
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
