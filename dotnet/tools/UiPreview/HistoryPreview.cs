using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using WaffleMeter.Services;
using WaffleMeter.Stats;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>전투 기록 패널(<c>WAFFLE_PREVIEW_ONLY=history</c>). 기록도 웹 응답도 지어낸 것이다.</summary>
internal static class HistoryPreview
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
        string dir = Path.Combine(Path.GetTempPath(), "waffle_history_preview", Guid.NewGuid().ToString("N"));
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

        Console.WriteLine($"  history: {_passed} passed, {_failed} failed");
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

    /// <summary>지어낸 기록. 오래된 것이 먼저다.</summary>
    private static List<(int Index, DpsReport Report)> Records(int men = 10)
    {
        (string Name, JobClass Job)[] people =
        [
            ("와플", JobClass.SORCERER), ("달빛궁수", JobClass.RANGER), ("철벽의맹세", JobClass.TEMPLAR), ("은빛칼날", JobClass.ASSASSIN), ("폭풍권", JobClass.FIGHTER),
            ("검은서리", JobClass.GLADIATOR), ("불꽃정령", JobClass.ELEMENTALIST), ("바람노래", JobClass.CHANTER), ("새벽기도", JobClass.CLERIC), ("열두글자나되는아주긴이름", JobClass.TEMPLAR),
            ("열한번째", JobClass.RANGER), ("열두번째", JobClass.CLERIC),
        ];
        var list = new List<(int, DpsReport)>();
        void Add(double hoursAgo, int code, string mob, int seconds, int count, double mine, double above = 0, int remain = 0, bool boss = true, bool dummy = false, bool self = true)
        {
            long start = Now.AddHours(-hoursAgo).ToUnixTimeMilliseconds();
            var info = new Dictionary<int, DpsInformation>();
            for (int i = 0; i < count; i++)
            {
                // 0 번이 나다. above 명은 나보다 세고 나머지는 차례로 약하다.
                double dps = i == 0 ? mine : i <= above ? mine * (1 + (0.09 * (above + 1 - i))) : mine * Math.Max(0.12, 1 - (0.1 * (i - above)));
                info[i + 1] = new DpsInformation(dps * seconds, dps, 0, 0);
            }

            double sum = info.Values.Sum(v => v.Dps);
            foreach (DpsInformation v in info.Values)
            {
                v.Contribution = v.Dps / sum * 100;
            }

            list.Add((list.Count, new DpsReport
            {
                BattleStart = start,
                BattleEnd = start + (seconds * 1000L),
                Target = new MobInfo(list.Count + 1, new Mob(code, mob, boss, dummy), remainHp: remain * 1_000_000L, maxHp: boss ? 100_000_000 : 0),
                Information = info,
                ExecutorId = self ? 1 : 0,
                Contributors = Enumerable.Range(0, count).Select(i => new User(i + 1) { Nickname = people[i].Name, Server = 1001, Job = people[i].Job }).ToList(),
            }));
        }

        Add(51, 900001, "허수아비", 60, 1, 1_790_551, boss: false, dummy: true);
        Add(49.7, 2301143, "델트라스 1페이즈", 200, 10, 2_104_880, above: 1, self: false);
        Add(49.4, 2311403, "나트하라", 74, 5, 755_018, above: 3);
        Add(23.5, 900002, "들판의 늑대", 45, 1, 95_210, boss: false);
        Add(23.3, 900003, "감시자 카이라", 151, 12, 1_204_331, above: 3);
        Add(21.8, 2310507, "관리자 나지움", 47, 5, 1_508_227, above: 1);
        Add(6.2, 2301079, "영겁의 루드라", 363, 1, 977_640);
        Add(3.2, 2321403, "나트하라", 48, 5, 1_511_020, remain: 41);
        Add(3.1, 2321403, "나트하라", 69, 5, 1_842_905);
        Add(1.0, 900001, "허수아비", 180, 1, 1_803_992, boss: false, dummy: true);
        Add(0.5, 900001, "허수아비", 60, 1, 1_921_044, boss: false, dummy: true);
        Add(0.1, 2301113, "델트라스 1페이즈", 292, men, 2_566_173, above: 2);
        return list;
    }

    /// <summary>등급 자료 없이, 사람 번호와 전투 시간으로 지어낸 등급.</summary>
    private static IReadOnlyDictionary<int, RowTier> Tiers(DpsReport report) => (report.BattleEnd - report.BattleStart) switch
    {
        292_000 => new Dictionary<int, RowTier> { [1] = new(1, 0.7) },
        69_000 => new Dictionary<int, RowTier> { [1] = new(3, 6.2) },
        48_000 => new Dictionary<int, RowTier> { [1] = new(5, 32.8) },
        47_000 => new Dictionary<int, RowTier> { [1] = new(4, 17) },
        74_000 => new Dictionary<int, RowTier> { [1] = new(6, 51) },
        _ => new Dictionary<int, RowTier>(),
    };

    private static void One(MeterSettings settings, ResourceDictionary palette, string skin, string outDir)
    {
        string Png(string name) => Path.Combine(outDir, $"history_{name}_{skin}.png");
        var asked = new List<MyBattlesRequest>();
        Func<MyBattlesRequest, MyBattlesResponse> answer = r =>
            r.Cursor is null ? new(true, null, Battles(200), "next") : new(true, null, Battles(230).Skip(200).ToList());
        var service = new MyBattlesService(r => { lock (asked) { asked.Add(r); } return answer(r); });
        WebBattlesCharacter[] mine = [new("a", "와플 · 이스라펠"), new("b", "열두글자나되는긴이름 · 네자칸")];
        IReadOnlyList<WebBattlesCharacter> characters = mine;
        var vm = new WebBattlesViewModel(service, () => characters, () => skin == "Light", () => Now);
        MyBattle? opened = null;
        vm.DetailRequested += b => opened = b;
        int graded = 0;
        var battles = new BattleHistoryViewModel(settings, EncounterCatalog.Load(Path.Combine(AppContext.BaseDirectory, "json", "encounters.json")), () => skin == "Light", () => Now)
        {
            Web = vm,
            HasReplay = r => r.BattleEnd - r.BattleStart > 60_000,
            Tiers = (r => { graded++; return Tiers(r); }, () => settings),
        };
        var window = new HistoryPanel { Left = -12000, Top = -12000, ShowActivated = false, DataContext = battles };
        window.Resources.MergedDictionaries.Add(palette);
        IntPtr foreground = GetForegroundWindow();
        window.Show();
        window.Present(true);

        // ── 전투 · 허수아비 ──
        battles.Open();
        Pump(80);
        Check("기록이 없으면 안내만", battles.IsEmpty && !battles.CanFilter && !battles.HasRows && Find<ComboBox>(window).First().IsVisible == false);
        Save(window, Png("empty"));
        List<(int, DpsReport)> records = Records();
        battles.SetBattles(records);
        battles.SetOnMeter(records[^1].Item2);
        battles.Open();
        window.RevealSelected();
        Pump(120);
        Check($"개수 ({battles.BattleCount}, {battles.DummyCount})", battles.BattleCount == 9 && battles.DummyCount == 3);
        Check("미터에 떠 있는 기록을 고른다", battles.Selected is { IsShown: true } && Find<ListBox>(window).First(l => l.Name == "List").SelectedItem == battles.Selected && battles.Preview is { IsShown: true, HasReplay: true });
        Check("파티 열 명이 스크롤 없이 보인다", Scroll(window).ScrollableHeight < 0.5 && battles.Preview!.Party.Count == 10);
        Check("패널을 여는 것으로 웹을 부르지 않는다", asked.Count == 0);
        Save(window, Png("battle"));

        var list = Find<ListBox>(window).First(l => l.Name == "List");
        int before = graded;
        List<BattleRow> rows = battles.Rows.OfType<BattleRow>().ToList();
        battles.Tab = HistoryTab.Dummy;
        battles.Tab = HistoryTab.Battle;
        Check("탭을 오가도 등급을 다시 매기지 않는다", graded == before);
        rows = battles.Rows.OfType<BattleRow>().ToList();
        Pump(60);
        list.SelectedItem = rows.First(r => r.Item.Outcome == BattleOutcome.Survived);
        Pump(80);
        Check("미처치를 고르면 남은 체력", battles.Preview is { IsWiped: true, RemainText: "41%", CanShow: true, HasReplay: false });
        Save(window, Png("wipe"));

        DpsReport? shown = null;
        battles.ShowRequested += r => { shown = r; battles.SetOnMeter(r); };
        var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(battles.Selected);
        item.Focus();
        Check("줄에 포커스를 줘도 게임의 포그라운드를 뺏지 않는다", GetForegroundWindow() == foreground || GetForegroundWindow() != new WindowInteropHelper(window).Handle);
        item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
        Pump(40);
        Check("두 번 누르면 미터에 띄운다", shown == battles.Selected!.Item.Report && battles.Selected.IsShown && !rows[0].IsShown);
        battles.SetOnMeter(null);
        Check("라이브로 돌아가면 표시가 꺼진다", !battles.Selected.IsShown && battles.Preview!.CanShow);

        Pump(60);
        (DpsReport Report, int Uid)? detail = null;
        battles.DetailRequested += (r, u) => detail = (r, u);
        Button person = Find<Button>(window).First(b => b.DataContext is BattlePartyLine { Row.IsSelf: false });
        person.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check("파티의 남을 누르면 그 사람의 상세", detail?.Uid == ((BattlePartyLine)person.DataContext).Row.Uid && detail?.Report == battles.Selected.Item.Report);
        battles.OpenDetail();
        Check("내 상세", detail?.Uid == 1);

        list.SelectedItem = rows.Single(r => r.Item.SelfUid == 0);
        Pump(80);
        Check("본인을 모르는 기록", battles.Preview is { HasSelf: false, Dps: "–", TierText: "–", Contribution: "–" });
        Save(window, Png("unknown"));
        list.SelectedItem = rows.Single(r => r.Item.Men == 12);
        Pump(80);
        Check("열 명이 넘으면 표 안에서 스크롤한다", battles.Preview!.Party.Count == 12 && Scroll(window).ScrollableHeight > 1);
        Save(window, Png("crowd"));
        Check("날짜 줄은 고를 수 없다", !((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0)).IsEnabled);

        ComboBox bosses = Find<ComboBox>(window).First();
        bosses.SelectedItem = battles.Bosses.Single(b => b.Boss == "나트하라");
        Pump(80);
        rows = battles.Rows.OfType<BattleRow>().ToList();
        Check($"보스를 고르면 그 보스만, 최고는 하나 ({rows.Count})", rows.Count == 3 && rows.Single(r => r.IsBest).DpsText == "1.84M" && battles.FooterRest == " / 9전" && battles.FooterAction == "조건 지우기");
        Save(window, Png("filter"));
        var search = Find<SearchField>(window).First();
        Find<TextBox>(search).Single().Text = "없는 보스";
        Pump(80);
        Check("없으면 지우기를 권한다", battles.IsNoMatch && !battles.HasRows && battles.CanFilter);
        Save(window, Png("nomatch"));
        battles.Close();
        battles.Open();
        Pump(80);
        Check("닫으면 조건이 풀린다", search.Text.Length == 0 && battles.Boss.Boss is null && battles.Rows.Count > 9 && ReferenceEquals(bosses.SelectedItem, battles.Bosses[0]));
        Check("맨 위 기록을 고른다", battles.Selected == battles.Rows[1]);
        bool asksLimit = false;
        battles.LimitRequested += () => asksLimit = true;
        battles.RunFooterAction();
        Check("조건이 없으면 보관 개수로 간다", asksLimit && battles.FooterAction == "변경");

        battles.Tab = HistoryTab.Dummy;
        Pump(80);
        Check("허수아비 탭에는 거르기가 없다", !battles.CanFilter && battles.Rows.OfType<BattleRow>().All(r => r.Tag.EndsWith("초 측정") && r.TierText.Length == 0));
        Save(window, Png("dummy"));
        battles.Tab = HistoryTab.Battle;

        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Pump(100);
        list.SelectedItem = battles.Rows.OfType<BattleRow>().First(r => r.Item.Outcome == BattleOutcome.Survived);
        bosses.SelectedItem = battles.Bosses.Single(b => b.Boss == "나트하라");
        battles.SetOnMeter(battles.Selected!.Item.Report);
        Pump(100);
        Save(window, Png("min"));
        battles.ClearFilter();
        battles.SetOnMeter(null);
        (window.Width, window.Height) = (800, 640);

        // ── 웹 기록 ──
        RadioButton webTab = Find<RadioButton>(window).Single(b => b.Content as string == "웹 기록");
        webTab.IsChecked = true;
        Check("받는 동안 그렇게 말한다", vm.EmptyText == MyBattlesText.Loading && !vm.CanRefresh);
        Pump(400);
        Check($"처음 200개와 더 보기 ({vm.Rows.Count})", vm.Rows.Count == 200 && vm.MoreVisibility == Visibility.Visible && vm.CountText == "전투 200번");
        List<Button> webRows = Rows(window);
        Check($"보이는 줄만 만든다 ({webRows.Count})", webRows.Count is > 5 and < 60);
        Check("머리글과 줄의 열이 맞는다", Aligned(window, webRows[0]));
        Save(window, Png("web"));
        webRows[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check("누른 줄의 전투를 연다", opened?.ReportId == "r1");

        _ = vm.More();
        Pump(200);
        Check($"더 보기 ({vm.Rows.Count})", vm.Rows.Count == 230 && vm.MoreVisibility == Visibility.Collapsed);

        before = asked.Count;
        battles.Tab = HistoryTab.Battle;
        battles.Tab = HistoryTab.Web;
        Pump(80);
        Check("탭을 다시 열어도 부르지 않는다", asked.Count == before && vm.Rows.Count == 230);
        RadioButton[] pills = Find<RadioButton>(window).Where(b => b.GroupName == "WebPeriod").ToArray();
        Check("30일이 눌려 있다", pills.Length == 3 && pills[2].IsChecked == true);
        pills[0].IsChecked = true;
        Pump(80);
        Check($"오늘만 ({vm.Rows.Count})", vm.Rows.Count == 7 && vm.CountText == "전투 230번 가운데 7번");
        pills[1].IsChecked = true;
        var view = Find<WebBattlesView>(window).Single();
        TextBox box = Find<TextBox>(view).Single();
        box.Text = "나트하라 3단계";
        Pump(80);
        Check("찾은 것만 남는다", vm.Rows.Count > 0 && vm.Rows.All(r => r.Text is { Boss: "나트하라", Place: "불의 신전 · 정복 3단계" }));
        box.Text = "없는 보스";
        Pump(80);
        Check("웹도 없으면 지우기를 권한다", vm.EmptyText == MyBattlesText.NoMatch && vm.ClearVisibility == Visibility.Visible);
        Save(window, Png("web-nomatch"));
        vm.ClearFilter();
        Pump(80);
        Check("조건을 지우면 돌아온다", box.Text.Length == 0 && vm.Rows.Count > 40 && Pill(window, 1).IsChecked == true);
        ComboBox[] combos = Find<ComboBox>(view).ToArray();
        combos[1].SelectedItem = "비탄의 설원";
        Pump(80);
        Check("던전으로 거른다", vm.Rows.Count > 0 && vm.Rows.All(r => r.Text.Battle.DungeonName == "비탄의 설원"));
        Check("거르는 동안 웹을 부르지 않는다", asked.Count == before);

        answer = _ => throw new HttpRequestException();
        combos[0].SelectedItem = mine[1];
        Pump(200);
        Check("다른 캐릭터를 고르면 앞 목록이 사라진다", asked[^1].IdentityHash == "b" && vm.Rows.Count == 0 && vm.EmptyText.StartsWith("통계 웹에 연결하지") && vm.Dungeon == "모든 던전" && (string)combos[1].SelectedItem == "모든 던전");
        Save(window, Png("web-offline"));
        combos[0].SelectedItem = mine[0];
        Pump(200);
        Check("받아 둔 목록은 인터넷 없이 보인다", vm.Rows.Count > 40 && vm.Notice.Length == 0);
        answer = _ => throw new StatsApiException("x", 429, "", 1);
        _ = vm.Refresh();
        Pump(200);
        Check("막히면 목록은 두고 새로고침만 잠근다", vm.Rows.Count > 40 && vm.Notice.Contains("1초") && !vm.CanRefresh);
        Save(window, Png("web-limited"));
        Pump(1100);
        Check("시간이 지나면 풀린다", vm.CanRefresh);

        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Pump(80);
        Check("가장 좁아도 열이 맞는다", Aligned(window, Rows(window)[0]));
        Save(window, Png("web-min"));
        (window.Width, window.Height) = (800, 640);
        battles.Close();
        Pump(40);
        Check("닫으면 웹의 조건도 풀린다", vm.Periods.Single(p => p.IsChecked).Days == 30 && vm.Search.Length == 0);
        before = asked.Count;
        battles.Open();
        Check("다시 열면 전투 탭", battles.IsBattleTab && asked.Count == before);
        service.Forget("a");
        characters = [];
        battles.Tab = HistoryTab.Web;
        Pump(80);
        Check("동의한 캐릭터가 없으면 안내만", Pill(window, 2).IsChecked == true && Pill(window, 1).IsChecked == false && vm.Rows.Count == 0 && vm.EmptyText == MyBattlesText.NoCharacter && !vm.CanRefresh);
        Save(window, Png("web-none"));
        window.Close();

        var (heading, body, confirm) = BattleHistoryRetention.Ask((20, 5), 30);
        var ask = new ConfirmDialog(heading, body, confirm) { Left = -12000, Top = -12000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        ask.Resources.MergedDictionaries.Add(palette);
        ask.Show();
        Pump(60);
        Save(ask, Png("ask"));
        ask.Close();
    }

    private static RadioButton Pill(Window window, int index) => Find<RadioButton>(window).Where(b => b.GroupName == "WebPeriod").ElementAt(index);

    private static ScrollViewer Scroll(Window window) => Find<ScrollViewer>(window).Single(s => s.Name == "PartyScroll");

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private static List<Button> Rows(Window window) => Find<Button>(window).Where(b => b.DataContext is WebBattlesRow).ToList();

    /// <summary>「내 DPS」 머리글과 그 아래 값의 오른쪽 끝이 같은가.</summary>
    private static bool Aligned(Window window, Button row)
    {
        double Right(TextBlock t) => t.TransformToAncestor((Visual)VisualTreeHelper.GetChild(window, 0)).Transform(new Point(t.ActualWidth, 0)).X;
        TextBlock head = Find<TextBlock>(Find<WebBattlesView>(window).Single()).Single(t => t.Text == "내 DPS");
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
            dc.DrawRectangle(new VisualBrush(root) { Viewbox = new Rect(0, 0, root.ActualWidth, root.ActualHeight), ViewboxUnits = BrushMappingMode.Absolute }, null, new Rect(pad, pad, root.ActualWidth, root.ActualHeight));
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
