using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Services;
using WaffleMeter.Stats;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>웹 전투 기록 창(<c>WAFFLE_PREVIEW_ONLY=web</c>). 웹 대신 지어낸 응답을 쓴다.</summary>
internal static class WebBattlesPreview
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 21, 30, 0, TimeSpan.FromHours(9));
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string dir = Path.Combine(Path.GetTempPath(), "waffle_web_preview", Guid.NewGuid().ToString("N"));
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

        Console.WriteLine($"  web: {_passed} passed, {_failed} failed");
    }

    private static List<MyBattle> Battles(int count)
    {
        (string Boss, string? Dungeon, string? Stage, int Men, bool Solo, int Sec, int Dps, double Share, MyBattleTier? Tier)[] kinds =
        [
            ("비탄의 군주 델트라스", "비탄의 설원", "어려움", 10, false, 292, 2_566_173, 11.8, new(1, "챌린저", 0.7)),
            ("나트하라", "불의 신전", "정복 3단계", 5, false, 69, 1_842_905, 38.4, new(3, "다이아", 6.2)),
            ("이름이 아주 긴 보스라서 칸에 다 안 들어가는 경우", "이름이 아주 긴 던전", "시련 24단계", 10, false, 1151, 12_204_331, 9.1, new(2, "마스터", 2.1)),
            ("영겁의 루드라", "루드라 챌린지", null, 1, true, 363, 977_640, 104.2, null),
            ("관리자 나지움", "바크론 공중섬", "보통", 5, false, 47, 1_508_227, 31.5, new(4, "플래티넘", 17)),
            ("카이라", null, null, 10, false, 151, 1_204_331, 9.1, new(5, "골드", 32.8)),
            ("나트하라", "불의 신전", "정복 1단계", 5, false, 74, 755_018, 16, new(6, "실버", 51)),
            ("나트하라", "불의 신전", "정복 2단계", 5, false, 75, 655_018, 14, new(7, "브론즈", 78.3)),
            ("나트하라", "불의 신전", "정복 2단계", 5, false, 76, 355_018, 9, new(8, "아이언", 96.4)),
        ];
        return Enumerable.Range(0, count).Select(i =>
        {
            var k = kinds[i % kinds.Length];
            return new MyBattle($"r{i}", $"p{i}", Now.AddHours(-3.1 * i).ToUniversalTime(), k.Boss, k.Dungeon, k.Stage, k.Men, k.Solo, k.Sec * 1000, k.Dps, k.Share, k.Tier);
        }).ToList();
    }

    private static void One(MeterSettings settings, ResourceDictionary palette, string skin, string outDir)
    {
        var asked = new List<MyBattlesRequest>();
        Func<MyBattlesRequest, MyBattlesResponse> answer = r =>
            r.Cursor is null ? new(true, null, Battles(200), "next") : new(true, null, Battles(230).Skip(200).ToList());
        var service = new MyBattlesService(r => { lock (asked) { asked.Add(r); } return answer(r); });
        WebBattlesCharacter[] mine = [new("a", "와플 · 이스라펠"), new("b", "열두글자나되는긴이름 · 네자칸")];
        IReadOnlyList<WebBattlesCharacter> characters = mine;
        var vm = new WebBattlesViewModel(service, () => characters, settings, skin == "Light", () => Now);
        var window = new WebBattlesWindow(vm) { Left = -12000, Top = -12000, ShowActivated = false };
        window.Resources.MergedDictionaries.Add(palette);
        MyBattle? opened = null;
        window.OpenRequested += b => opened = b;
        window.Show();
        _ = vm.Reload();
        Check("받는 동안 그렇게 말한다", vm.EmptyText == MyBattlesText.Loading && !vm.CanRefresh);
        Pump(400);
        Check($"처음 200개와 더 보기 ({vm.Rows.Count})", vm.Rows.Count == 200 && vm.MoreVisibility == Visibility.Visible && vm.CountText == "전투 200번");
        List<Button> rows = Rows(window);
        Check($"보이는 줄만 만든다 ({rows.Count})", rows.Count is > 5 and < 60);
        Check("머리글과 줄의 열이 맞는다", Aligned(window, rows[0]));
        Save(window, Path.Combine(outDir, $"web_list_{skin}.png"));
        rows[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check("누른 줄의 전투를 연다", opened?.ReportId == "r1");

        _ = vm.More();
        Pump(200);
        Check($"더 보기 ({vm.Rows.Count})", vm.Rows.Count == 230 && vm.MoreVisibility == Visibility.Collapsed);

        int before = asked.Count;
        RadioButton[] pills = Find<RadioButton>(window).ToArray();
        Check("30일이 눌려 있다", pills.Length == 3 && pills[2].IsChecked == true);
        pills[0].IsChecked = true;
        Pump(80);
        Check($"오늘만 ({vm.Rows.Count})", vm.Rows.Count == 7 && vm.CountText == "전투 230번 가운데 7번");
        pills[1].IsChecked = true;
        TextBox box = Find<TextBox>(window).Single();
        box.Text = "나트하라 3단계";
        Pump(80);
        Check("찾은 것만 남는다", vm.Rows.Count > 0 && vm.Rows.All(r => r.Text is { Boss: "나트하라", Place: "불의 신전 · 정복 3단계" }));
        Save(window, Path.Combine(outDir, $"web_search_{skin}.png"));
        box.Text = "없는 보스";
        Pump(80);
        Check("없으면 지우기를 권한다", vm.EmptyText == MyBattlesText.NoMatch && vm.ClearVisibility == Visibility.Visible);
        Save(window, Path.Combine(outDir, $"web_nomatch_{skin}.png"));
        vm.ClearFilter();
        Pump(80);
        Check("조건을 지우면 돌아온다", box.Text.Length == 0 && vm.Rows.Count > 40 && Find<RadioButton>(window).ElementAt(1).IsChecked == true);
        ComboBox[] combos = Find<ComboBox>(window).ToArray();
        combos[1].SelectedItem = "비탄의 설원";
        Pump(80);
        Check("던전으로 거른다", vm.Rows.Count > 0 && vm.Rows.All(r => r.Text.Battle.DungeonName == "비탄의 설원"));
        Check("거르는 동안 웹을 부르지 않는다", asked.Count == before);

        answer = _ => throw new HttpRequestException();
        combos[0].SelectedItem = mine[1];
        Pump(200);
        Check("다른 캐릭터를 고르면 앞 목록이 사라진다", asked[^1].IdentityHash == "b" && vm.Rows.Count == 0 && vm.EmptyText.StartsWith("통계 웹에 연결하지") && vm.Dungeon == "모든 던전" && (string)combos[1].SelectedItem == "모든 던전");
        Save(window, Path.Combine(outDir, $"web_offline_{skin}.png"));
        combos[0].SelectedItem = mine[0];
        Pump(200);
        Check("받아 둔 목록은 인터넷 없이 보인다", vm.Rows.Count > 40 && vm.Notice.Length == 0);
        answer = _ => throw new StatsApiException("x", 429, "", 1);
        _ = vm.Refresh();
        Pump(200);
        Check("막히면 목록은 두고 새로고침만 잠근다", vm.Rows.Count > 40 && vm.Notice.Contains("1초") && !vm.CanRefresh);
        Save(window, Path.Combine(outDir, $"web_limited_{skin}.png"));
        Pump(1100);
        Check("시간이 지나면 풀린다", vm.CanRefresh);

        window.Width = window.MinWidth;
        Pump(80);
        Check("가장 좁아도 열이 맞는다", Aligned(window, Rows(window)[0]));
        Save(window, Path.Combine(outDir, $"web_narrow_{skin}.png"));
        service.Forget("a");
        characters = [];
        _ = vm.Reload();
        Pump(80);
        Check("동의한 캐릭터가 없으면 안내만", vm.Rows.Count == 0 && vm.EmptyText == MyBattlesText.NoCharacter && !vm.CanRefresh);
        Save(window, Path.Combine(outDir, $"web_none_{skin}.png"));
        window.Close();

        var history = new HistoryPanel { Left = -12000, Top = -12000, DataContext = new BattleHistoryViewModel(new MeterColorTheme(new PropertyHandler()), settings) };
        history.Resources.MergedDictionaries.Add(palette);
        int asks = 0;
        history.WebRequested += () => asks++;
        history.Show();
        Pump(80);
        Find<Button>(history).Single(b => b.Content as string == "웹 기록").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check("전투 기록 창에서 연다", asks == 1);
        Save(history, Path.Combine(outDir, $"web_entry_{skin}.png"));
        history.Close();
    }

    private static List<Button> Rows(Window window) => Find<Button>(window).Where(b => b.DataContext is WebBattlesRow).ToList();

    /// <summary>「내 DPS」 머리글과 그 아래 값의 오른쪽 끝이 같은가.</summary>
    private static bool Aligned(Window window, Button row)
    {
        double Right(TextBlock t) => t.TransformToAncestor((Visual)VisualTreeHelper.GetChild(window, 0)).Transform(new Point(t.ActualWidth, 0)).X;
        TextBlock head = Find<TextBlock>(window).Single(t => t.Text == "내 DPS");
        TextBlock cell = Find<TextBlock>(row).Single(t => t.Text == ((WebBattlesRow)row.DataContext).Text.Dps);
        return Math.Abs(Right(head) - Right(cell)) < 1.5;
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                yield return hit;
            }

            foreach (T below in Find<T>(child))
            {
                yield return below;
            }
        }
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
