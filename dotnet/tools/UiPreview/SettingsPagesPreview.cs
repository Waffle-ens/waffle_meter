using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Services;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>설정 창의 모든 쪽을 네 스킨과 최소 크기로 찍고, 넘침·탐색·쪽 머리를 검사한다(<c>WAFFLE_PREVIEW_ONLY=pages</c>).</summary>
internal static class SettingsPagesPreview
{
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        string dir = Path.Combine(Path.GetTempPath(), "waffle_pages_preview", Guid.NewGuid().ToString("N"));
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

        Console.WriteLine($"  pages: {_passed} passed, {_failed} failed");
    }

    private static void One(ResourceDictionary palette, string skin, string outDir, string dir)
    {
        Directory.CreateDirectory(dir);
        var props = new PropertyHandler(dir);
        props.SetProperty("skin", skin.ToLowerInvariant());
        var settings = new MeterSettings(props);
        var services = new MeterServices(props);
        var theme = new MeterColorTheme(props);
        var skinManager = new SkinManager(props);
        var overlay = new OverlayController(new OverlayWindow(), props);
        var hotkeys = new HotkeyHandler(props);
        var presets = new BuffPresetManager(settings, _ => { }, _ => { });
        var svm = new SettingsViewModel(services, settings, theme, skinManager, overlay, hotkeys, presets, new GameOptimizerService())
        {
            BundleApplier = new SettingsBundleApplier(services, settings, theme, skinManager, overlay, hotkeys, presets, new SkillVisibility(props)),
        };
        settings.DisplayMode = "amount_percent";
        settings.CombatOnly = true;

        var clock = Stopwatch.StartNew();
        var window = new SettingsWindow(svm) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000 };
        window.Resources.MergedDictionaries.Add(palette);
        window.Show();
        window.UpdateLayout();
        long opened = clock.ElapsedMilliseconds;
        Pump(300);
        Console.WriteLine($"  {skin}: 여는 데 {opened}ms");
        var nav = (ListBox)window.FindName("NavRail");
        var scroll = (ScrollViewer)window.FindName("ContentScroll");
        var pages = (Grid)window.FindName("Pages");

        Check($"탐색이 쪽 목록 그대로다 ({nav.Items.Count})", nav.Items.OfType<SettingsNavItem>().Select(i => i.Key).SequenceEqual(SettingsPages.All.Select(p => p.Key)));
        foreach ((double width, double height, string size) in new[] { (1200d, 800d, ""), (640d, 440d, "_min") })
        {
            window.Width = width;
            window.Height = height;
            Pump(150);
            Check($"{size} 좁은 모양 ({window.IsNarrow})", window.IsNarrow == width < 760);
            foreach (SettingsPage page in SettingsPages.All)
            {
                clock.Restart();
                svm.SelectedNav = page.Key;
                window.UpdateLayout();
                long took = clock.ElapsedMilliseconds;
                Pump(60);
                scroll.ScrollToTop();
                Pump(30);
                Check($"{page.Key}{size}: 패널 하나만 보인다", pages.Children.OfType<UIElement>().Count(c => c.IsVisible) == 1);
                Check($"{page.Key}{size}: 탐색이 따라온다", nav.SelectedItem is SettingsNavItem item && item.Key == page.Key);
                Check($"{page.Key}{size}: 가로로 넘치지 않는다 ({scroll.ExtentWidth:0} / {scroll.ViewportWidth:0})", scroll.ScrollableWidth == 0);
                foreach (string cut in Overflowing(pages))
                {
                    Check($"{page.Key}{size}: 칸을 넘는 것 — {cut}", false);
                }

                if (took > 400)
                {
                    Console.WriteLine($"  {skin} {page.Key}{size}: {took}ms");
                }

                Save(window, palette, Path.Combine(outDir, $"page_{page.Key}{size}_{skin}.png"));
                if (skin is "Dark" or "Light")
                {
                    SaveWhole((FrameworkElement)window.FindName("PageHost"), palette, Path.Combine(outDir, $"whole_{page.Key}{size}_{skin}.png"));
                }
            }
        }

        window.Width = 1200;
        window.Height = 800;
        svm.SelectedNav = "alarms";
        Pump(200);
        var jumps = (ItemsControl)window.FindName("JumpBar");
        Check($"구역 바로 가기가 구역마다 있다 ({jumps.Items.Count})", jumps.Items.Count == 7);
        foreach (SettingsJumpItem jump in jumps.Items)
        {
            Descendants(jumps).OfType<Button>().Single(b => b.DataContext == jump).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump(60);
            double y = jump.Heading.TranslatePoint(default, scroll).Y;
            Check($"{jump.Title} 로 간다 ({y:0})", y >= 0 && y < scroll.ViewportHeight - 30 && jumps.Items.OfType<SettingsJumpItem>().Single(j => j.IsCurrent) == jump);
        }

        scroll.ScrollToTop();
        Pump(60);
        Check("맨 위로 올리면 첫 구역이 켜진다", ((SettingsJumpItem)jumps.Items[0]!).IsCurrent);
        if (skin == "Dark")
        {
            Keyboard(window, svm);
            Actions(window, svm, settings, palette, outDir);
        }

        if (skin is "Dark" or "Light")
        {
            Filled(svm, services, settings, palette, skin, outDir);
        }

        window.Close();
    }

    // 비어 있으면 안 보이는 목록들을 채워서 찍는다.
    private static void Filled(SettingsViewModel svm, MeterServices services, MeterSettings settings, ResourceDictionary palette, string skin, string outDir)
    {
        foreach ((string label, string sub, bool current) in new[] { ("와플장인 [지그하르트]", "궁성 · 공개", true), ("와터기 [카이시넬]", "치유성 · 비공개 (익명 집계)", false) })
        {
            svm.ConsentCharacters.Add(new ConsentCharacterRow
            {
                Label = label, SubLabel = sub, IsPublic = current, CanSetPublic = true, CanRevoke = true, AetherText = "840(+120)", AetherVisibility = Visibility.Visible,
                CurrentBadgeVisibility = current ? Visibility.Visible : Visibility.Collapsed,
            });
        }

        foreach (string job in new[] { "검성", "치유성" })
        {
            var group = new BuffJobGroup(job);
            foreach ((string name, int mode) in new[] { ("분노 폭발", 0), ("지켈의 축복", 1), ("불패의 진언", 2), ("이름이 아주 길어서 칸을 넘길 수도 있는 버프", 3) })
            {
                group.Items.Add(new BuffPickerItem(1, name, mode, (_, _) => { }, null));
            }

            svm.BuffPicker.Groups.Add(group);
        }

        var content = new AetherPanelViewModel(settings);
        content.SetRows(Program.SampleContentRows(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _));
        Program.Capture(() => new AetherPanel { DataContext = content }, palette, Path.Combine(outDir, $"filled_content_{skin}.png"));

        svm.NewAlarmTitle = "주간 초기화 전 성역 가기";
        svm.AddCustomAlarm();
        services.Data.PlayerStats.SetOwner(1, false);
        services.Data.SaveStatSheet(1, [.. Enumerable.Range(1, 330).Select(i => (i, i * 37))], true);
        svm.NotifyStatSheetChanged();
        foreach (double width in new[] { 1200d, 640d })
        {
            var window = new SettingsWindow(svm) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000, Width = width };
            window.Resources.MergedDictionaries.Add(palette);
            window.Show();
            foreach (string page in new[] { "stats", "buffs", "alarms", "mystats" })
            {
                svm.SelectedNav = page;
                Pump(150);
                Check($"채운 {page} 이 가로로 넘치지 않는다 ({width})", ((ScrollViewer)window.FindName("ContentScroll")).ScrollableWidth == 0);
                SaveWhole((FrameworkElement)window.FindName("PageHost"), palette, Path.Combine(outDir, $"filled_{page}_{width}_{skin}.png"));
            }

            window.Close();
        }
    }

    private static void Click(ButtonBase button)
    {
        if (button is ToggleButton toggle)
        {
            toggle.IsChecked = toggle.IsChecked != true;
        }

        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(80);
    }

    private static void Actions(SettingsWindow window, SettingsViewModel svm, MeterSettings settings, ResourceDictionary palette, string outDir)
    {
        // 프리셋 이름 바꾸기: 펼치면 바로 쓸 수 있고, Enter 로 확정하며 접힌다.
        svm.SelectedNav = "buffs";
        Pump(100);
        var box = (TextBox)window.FindName("BuffPresetRenameBox");
        Check("프리셋 이름칸은 접혀 있다", !box.IsVisible);
        Click((ButtonBase)window.FindName("BuffPresetRename"));
        Check("펼치면 이름칸에 커서가 간다", box.IsVisible && box.IsKeyboardFocused);
        box.Text = "보스전";
        Save(window, palette, Path.Combine(outDir, "page_buffs_rename_Dark.png"));
        box.RaiseEvent(new KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
        Pump(80);
        Check($"Enter 로 이름이 바뀌고 접힌다 ({svm.ActivePresetName})", svm.ActivePresetName == "보스전" && !box.IsVisible);

        // 부모 스위치를 꺼도 미리보기·위치 버튼은 흐려지지 않는다.
        settings.InvulnEdge = false;
        svm.SelectedNav = "assist";
        Pump(100);
        Button preview = Descendants(window).OfType<Button>().Single(b => b.IsVisible && Equals(b.Content, "미리보기"));
        Check("꺼진 카드의 미리보기 버튼은 그대로 눌린다", preview.IsEnabled && preview.Opacity == 1 && ((FrameworkElement)preview.Parent).Opacity == 1);

        // 긴 설명은 접혀 있다가 펴진다.
        svm.SelectedNav = "look";
        Pump(100);
        Button more = Descendants(window).OfType<Button>().First(b => b.IsVisible && Equals(b.Content, "더 보기"));
        var desc = (TextBlock)((StackPanel)more.Parent).Children[1];
        double folded = desc.ActualHeight;
        Click(more);
        Check($"더 보기 로 전부 보인다 ({folded:0} → {desc.ActualHeight:0})", desc.ActualHeight > folded && Equals(more.Content, "접기"));

        // 좁은 창의 검색: 아이콘만 있다가 누르면 펴진다.
        window.Width = 640;
        window.Height = 440;
        ((UIElement)window.FindName("PageReset")).Focus();
        Pump(150);
        var search = (TextBox)window.FindName("SearchBox");
        Check($"좁으면 검색이 아이콘만 남는다 ({search.ActualWidth:0})", search.IsKeyboardFocused || search.ActualWidth < 40);
        search.Focus();
        Pump(80);
        search.Text = "투명";
        Pump(150);
        Check($"쓰는 동안 펴진다 ({search.ActualWidth:0})", search.ActualWidth > 250 && window.IsSearchOpen);
        Save(window, palette, Path.Combine(outDir, "page_search_min_Dark.png"));
        search.Clear();

        // 되돌리고 닫기.
        int before = settings.RowHeight;
        svm.RowHeight = before + 7;
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        Click(Descendants(window).OfType<Button>().Single(b => b.IsVisible && Equals(b.Content, "되돌리고 닫기")));
        Check($"되돌리고 닫기 가 값을 되돌리고 닫는다 ({closed}, {before} → {settings.RowHeight})", closed && settings.RowHeight == before);
    }

    // Tab 으로 도는 순서: 검색 → 탐색 → 아래 링크 → 쪽 내용 → 하단 버튼.
    private static void Keyboard(SettingsWindow window, SettingsViewModel svm)
    {
        svm.SelectedNav = "system";
        window.Activate();
        Pump(150);
        ((UIElement)window.FindName("SearchBox")).Focus();
        Pump(60);
        var order = new List<string>();
        for (int i = 0; i < 24 && System.Windows.Input.Keyboard.FocusedElement is FrameworkElement at; i++)
        {
            order.Add(at switch
            {
                ListBoxItem { DataContext: SettingsNavItem n } => "탐색:" + n.Key,
                _ when at.Name.Length > 0 => at.Name,
                ContentControl { Content: string s } => s,
                _ => System.Windows.Automation.AutomationProperties.GetName(at) is { Length: > 0 } n ? n
                    : (System.Windows.Automation.AutomationProperties.GetLabeledBy(at) as TextBlock)?.Text ?? "이름 없음:" + at.GetType().Name,
            });
            at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Pump(10);
            if (i > 0 && System.Windows.Input.Keyboard.FocusedElement is FrameworkElement { Name: "SearchBox" })
            {
                break;
            }
        }

        Console.WriteLine("  Tab 순서: " + string.Join(" → ", order));
        Check("Tab 이 검색에서 시작해 탐색을 한 번만 거치고 닫기로 끝난다",
            order.Count > 5 && order[0] == "SearchBox" && order[1] == "탐색:system" && order.Count(o => o.StartsWith("탐색", StringComparison.Ordinal)) == 1 && order[^1] == "닫기");
        Check("Tab 으로 닿는 조작에는 모두 이름이 있다", !order.Any(o => o.StartsWith("이름 없음", StringComparison.Ordinal)));
    }

    // 부모가 준 칸보다 넓어서 잘리는 글과 조작.
    private static IEnumerable<string> Overflowing(DependencyObject root)
    {
        foreach (FrameworkElement e in Descendants(root).OfType<FrameworkElement>())
        {
            if (e.IsVisible && e is SettingRowPanel row)
            {
                foreach (FrameworkElement child in row.Children.OfType<FrameworkElement>().Where(c => c.IsVisible))
                {
                    double right = child.TranslatePoint(new Point(child.ActualWidth, 0), row).X;
                    if (right > row.ActualWidth - 15 || child.DesiredSize.Width > child.ActualWidth + child.Margin.Left + child.Margin.Right + 1)
                    {
                        yield return $"{Descendants(row).OfType<TextBlock>().First().Text} ({right:0} / {row.ActualWidth:0})";
                    }
                }
            }
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (DependencyObject below in Descendants(child))
            {
                yield return below;
            }
        }
    }

    private static void Save(Window window, ResourceDictionary palette, string path) =>
        Write((FrameworkElement)VisualTreeHelper.GetChild(window, 0), palette, path);

    private static void SaveWhole(FrameworkElement content, ResourceDictionary palette, string path) => Write(content, palette, path);

    private static void Write(FrameworkElement root, ResourceDictionary palette, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth + 48), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var sheet = new DrawingVisual();
        using (DrawingContext dc = sheet.RenderOpen())
        {
            dc.DrawRectangle((Brush)palette["Skin.WindowBg"], null, new Rect(0, 0, root.ActualWidth + 48, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(root.RenderSize));
        }

        bitmap.Render(sheet);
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
