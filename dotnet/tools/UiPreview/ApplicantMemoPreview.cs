using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Data;
using WaffleMeter.Services;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>신청자 메모(<c>WAFFLE_PREVIEW_ONLY=applicant</c>) — 카드의 띠·입력 상자, 쓰는 동안 카드 유지, 설정의 관리 목록.
/// 창을 활성화하는 길(키보드 포커스)은 사용자의 포그라운드를 뺏으므로 여기서 돌리지 않는다.</summary>
internal static class ApplicantMemoPreview
{
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir, MeterSettings settings, MeterColorTheme theme)
    {
        string dir = Path.Combine(Path.GetTempPath(), "waffle_applicant_preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Behaviour(settings, Path.Combine(dir, "behaviour"));
            foreach (string skin in new[] { "Dark", "Light" })
            {
                Cards(skins[skin], skin, outDir, settings, Path.Combine(dir, "cards_" + skin));
                Manage(skins[skin], skin, outDir, Path.Combine(dir, "manage_" + skin));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Console.WriteLine($"  applicant: {_passed} passed, {_failed} failed");
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static JoinRequestUser User(int id, string name, int server, long ageMs, int power = 500_000) =>
        new() { Requester = id, Nickname = name, Server = server, Job = "마도성", Power = power, ArrivedAt = Now - ageMs };

    private static void Behaviour(MeterSettings settings, string dir)
    {
        Directory.CreateDirectory(dir);
        var store = new CharacterMemoStore(dir);
        var vm = new JoinRequestViewModel(settings, memos: store);
        int ended = 0, present = 0;
        vm.MemoEditEnded += () => ended++;
        vm.RequestPresent += () => present++;

        vm.Reconcile([User(1, "콘팡", 1001, 1_000), User(2, "서버모름", 0, 1_000)]);
        Check("서버를 모르는 신청에는 메모를 못 단다", !vm.Rows[1].CanMemo && !vm.BeginMemo(vm.Rows[1]) && vm.Rows[1].MemoAddVisibility != Visibility.Visible);
        Check("메모가 없으면 추가 버튼만 보인다", vm.Rows[0].MemoAddVisibility == Visibility.Visible && vm.Rows[0].MemoBandVisibility != Visibility.Visible);

        Check("입력 시작", vm.BeginMemo(vm.Rows[0]) && vm.Rows[0].MemoEditVisibility == Visibility.Visible);
        JoinRequestRowViewModel editing = vm.Rows[0];
        editing.MemoDraft = "딜 좋음";
        vm.Reconcile([User(3, "새신청", 1002, 0), User(1, "콘팡", 1001, 1_000, power: 700_000)]);
        Check("쓰는 동안 정보가 갱신돼도 같은 카드다", vm.Rows.Contains(editing) && editing.MemoDraft == "딜 좋음");
        vm.Reconcile([User(3, "새신청", 1002, 0)]);
        Check("쓰는 동안 신청이 끝나도 카드가 남는다", vm.Rows.Contains(editing));
        present = 0;
        vm.CommitMemo();
        Check("저장하면 밀린 사라짐이 처리된다", !vm.Rows.Contains(editing) && vm.Rows.Count == 1 && ended == 1 && vm.CountText == "1건");
        Check("저장이 패널을 다시 열지 않는다", present == 0);
        Check("저장됐다", new CharacterMemoStore(dir).Find(1001, "콘팡") == "딜 좋음");

        vm.Reconcile([User(9, "콘팡", 1001, 0)]);
        Check("다음 신청(다른 id)에 띠가 보인다", vm.Rows[0].Memo == "딜 좋음" && vm.Rows[0].MemoBandVisibility == Visibility.Visible);

        vm.BeginMemo(vm.Rows[0]);
        vm.Rows[0].MemoDraft = "고침";
        vm.Clear();
        Check("파티를 나가 목록이 비워져도 쓰던 글은 저장된다", vm.Rows.Count == 0 && store.Find(1001, "콘팡") == "고침" && ended == 2);

        vm.Reconcile([User(9, "콘팡", 1001, 25_000)]);
        Check("만료된 신청은 그대로 사라진다", vm.Rows.Count == 0);

        vm.Reconcile([User(9, "콘팡", 1001, 0)]);
        store.Set(1001, "콘팡", null);
        Check("관리 화면에서 지우면 떠 있는 카드에서도 사라진다", vm.Rows[0].MemoAddVisibility == Visibility.Visible);

        vm.Reconcile([User(9, "콘팡", 1001, 0), User(10, "쌈", 1001, 0)]);
        vm.BeginMemo(vm.Rows[0]);
        vm.Rows[0].MemoDraft = "첫째";
        vm.BeginMemo(vm.Rows[1]);
        Check("다른 카드로 넘어가면 앞 카드가 저장된다", store.Find(1001, "콘팡") == "첫째" && vm.EditingRow == vm.Rows[1]);
        vm.CommitMemo();
        Check("비워 두고 저장하면 남지 않는다", store.Count == 1);
    }

    private static void Cards(ResourceDictionary palette, string skin, string outDir, MeterSettings settings, string dir)
    {
        Directory.CreateDirectory(dir);
        var store = new CharacterMemoStore(dir);
        store.Set(1001, "쿵해쫑", "지난주 성역 같이 감. 딜 좋고 기믹 다 앎");
        store.Set(1002, "검사왕", "신청하고 자주 나감");
        var vm = new JoinRequestViewModel(settings, memos: store);
        vm.Reconcile(
        [
            new() { Requester = 1, Nickname = "쿵해쫑", Job = "마도성", Server = 1001, Power = 423359, ArrivedAt = Now - 2000,
                Skill = new Dictionary<int, int> { [15210000] = 5, [15740000] = 3, [15360000] = 2 } },
            User(2, "검사왕", 1002, 6_000),
            User(3, "빛의사제", 2001, 12_000),
        ]);
        vm.Rows[0].ApplyTier((1, "챌린저", 0.6));
        vm.BeginMemo(vm.Rows[1]);
        Render(new JoinRequestPanel { DataContext = vm, Height = 420 }, palette, Path.Combine(outDir, $"applicant_{skin}.png"));
        vm.CommitMemo();
        foreach (double width in new double[] { 240, 280, 350, 520 })
        {
            var panel = new JoinRequestPanel { DataContext = vm, Width = width, Height = 460 };
            string seen = string.Empty;
            panel.ContentRendered += (_, _) =>
            {
                TextBlock name = Texts(panel).First(t => t.Text == vm.Rows[0].Nickname), chip = Texts(panel).First(t => t.Text == vm.Rows[0].TierText);
                name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double wanted = name.DesiredSize.Width;
                bool below = chip.TranslatePoint(default, panel).Y > name.TranslatePoint(default, panel).Y + 12;
                seen = $"{name.ActualWidth:0.0}/{wanted:0.0} {(below ? "아래" : "옆")}";
                Check($"폭 {width}: 등급이 있어도 닉네임이 다 보인다 ({seen})", name.ActualWidth >= wanted - 0.5);
                Check($"폭 {width}: 넓으면 등급은 옆에 둔다 ({seen})", below == width < 300);
            };
            Render(panel, palette, Path.Combine(outDir, $"applicant_w{width}_{skin}.png"));
            Check($"폭 {width} 을 쟀다", seen.Length > 0);
        }
    }

    private static void Manage(ResourceDictionary palette, string skin, string outDir, string dir)
    {
        Directory.CreateDirectory(dir);
        var props = new PropertyHandler(dir);
        var ms = new MeterSettings(props);
        var services = new MeterServices(props);
        services.CharacterMemos.Set(1001, "쿵해쫑", "지난주 성역 같이 감. 딜 좋고 기믹 다 앎");
        services.CharacterMemos.Set(1002, "검사왕", "신청하고 자주 나감");
        services.CharacterMemos.Set(2001, "빛의사제", "힐 안정적");
        var svm = new SettingsViewModel(services, ms, new MeterColorTheme(props), new SkinManager(props),
            new OverlayController(new OverlayWindow(), props), new HotkeyHandler(props),
            new BuffPresetManager(ms, _ => { }, _ => { }), new GameOptimizerService()) { SelectedNav = "memo" };
        svm.DeleteCharacterMemo(svm.CharacterMemos.Single(r => r.Memo.Nickname == "검사왕"));
        Check($"삭제하면 목록에서 빠지고 되돌리기가 뜬다 ({skin})", svm.CharacterMemos.Count == 2 && svm.CharacterMemoUndoVisibility == Visibility.Visible);
        var window = new SettingsWindow(svm);
        window.Loaded += (_, _) =>
        {
            window.UpdateLayout();
            ((ScrollViewer)window.FindName("ContentScroll")!).ScrollToEnd();
        };
        Render(window, palette, Path.Combine(outDir, $"applicant_settings_{skin}.png"));
        svm.UndoDeleteCharacterMemo();
        Check($"되돌리면 돌아온다 ({skin})", svm.CharacterMemos.Count == 3 && svm.CharacterMemoUndoVisibility != Visibility.Visible);
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock text)
            {
                yield return text;
            }

            foreach (TextBlock below in Texts(child))
            {
                yield return below;
            }
        }
    }

    private static void Render(Window window, ResourceDictionary palette, string path)
    {
        window.Resources.MergedDictionaries.Add(palette);
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -12000;
        window.Show();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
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
        using (FileStream file = File.Create(path))
        {
            png.Save(file);
        }

        window.Close();
    }
}
