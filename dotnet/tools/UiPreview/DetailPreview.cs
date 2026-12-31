using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.Data;
using WaffleMeter.Services;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>
/// 전투 상세창 검사(파티원 전환·겹쳐 보기·공백 탐색). <c>WAFFLE_PREVIEW_ONLY=detail</c>.
/// 창은 화면 밖에 띄우고 커서를 움직이지 않는다 — 누르기는 이벤트를 직접 보내서 본다.
/// </summary>
internal static class DetailPreview
{
    private const int GraphTab = 3, RangeTab = 4, CastTab = 5, UptimeTab = 6;

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir, MeterColorTheme theme, DpsReport solo)
    {
        Console.WriteLine("=== detail window ===");
        string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "waffle_detail_preview");
        if (Directory.Exists(tmp))
        {
            Directory.Delete(tmp, recursive: true); // 앞 실행이 저장한 설정이 기본값 검사를 흐린다
        }

        Directory.CreateDirectory(tmp);
        var settings = new MeterSettings(new PropertyHandler(tmp));
        int pass = 0, fail = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine($"  [{(ok ? "ok  " : "FAIL")}] {name}");
            if (ok) { pass++; } else { fail++; }
        }

        var calc = new DpsCalculator(new DataManager(), () => { });
        DpsReport raid = Raid(solo);
        foreach (string skin in new[] { "Dark", "Light" })
        {
            DetailsViewModel vm = Vm(raid, calc, theme, settings, skin == "Light");
            DetailWindow w = Show(vm, skins[skin], 1140, 640);
            var tabs = (TabControl)w.FindName("Tabs");
            tabs.SelectedIndex = GraphTab;
            Save(w, outDir, $"detail2_graph_{skin}");
            vm.PinAt(64);
            Save(w, outDir, $"detail2_graph_pinned_{skin}");
            tabs.SelectedIndex = RangeTab;
            Save(w, outDir, $"detail2_range_whole_{skin}");
            vm.PickRangePreset(1);
            Save(w, outDir, $"detail2_range_groggy_{skin}");
            vm.PickRangePreset(3);
            Save(w, outDir, $"detail2_range_sum_{skin}");
            vm.DragRange(22, 58);
            Save(w, outDir, $"detail2_range_drag_{skin}");
            tabs.SelectedIndex = UptimeTab;
            Save(w, outDir, $"detail2_uptime_{skin}");
            vm.ZoomToLongestGap();
            Save(w, outDir, $"detail2_uptime_zoom_{skin}");
            w.Close();
        }

        {
            DetailsViewModel vm = Vm(raid, calc, theme, settings, false);
            DetailWindow w = Show(vm, skins["Dark"], 860, 560);
            ((TabControl)w.FindName("Tabs")).SelectedIndex = GraphTab;
            vm.CurveCumulative = true;
            Save(w, outDir, "detail2_graph_min_cumulative");
            vm.CurveBucket = true;
            vm.GraphOverlay = false;
            Save(w, outDir, "detail2_graph_min_alone");
            Check("곡선 종류와 겹쳐 보기를 저장한다", settings.DetailGraphMode == "bucket" && !settings.DetailGraphOverlay);
            Check("겹쳐 보기를 끄면 보고 있는 사람만 남는다", vm.Graph!.Curves is [{ Uid: 1 }]);
            vm.CurveRecent = true;
            vm.GraphOverlay = true;
            w.Close();
        }

        {
            DetailsViewModel vm = Vm(raid, calc, theme, settings, false);
            DetailWindow w = Show(vm, skins["Dark"], 860, 560);
            ((TabControl)w.FindName("Tabs")).SelectedIndex = RangeTab;
            vm.PickRangePreset(2);
            Save(w, outDir, "detail2_range_min");
            w.Height = 360;
            Save(w, outDir, "detail2_range_min_low");
            w.Close();
        }

        Behaviour(raid, calc, theme, settings, skins["Dark"], Check);
        Range(raid, solo, calc, theme, settings, skins["Dark"], outDir, Check);

        DetailsViewModel aloneVm = Vm(solo, calc, theme, settings, false, soloOnly: true);
        DetailWindow alone = Show(aloneVm, skins["Dark"], 1140, 640);
        Check("혼자면 파티원 탭을 접는다", !aloneVm.HasMembers);
        Save(alone, outDir, "detail2_solo");
        alone.Close();
        Console.WriteLine($"=== detail window: {pass} passed, {fail} failed ===");
    }

    private static void Behaviour(
        DpsReport raid, DpsCalculator calc, MeterColorTheme theme, MeterSettings settings, ResourceDictionary palette, Action<string, bool> Check)
    {
        DetailsViewModel vm = Vm(raid, calc, theme, settings, false);
        DetailWindow w = Show(vm, palette, 1140, 520);
        var tabs = (TabControl)w.FindName("Tabs");

        // 파티원 전환
        string open = vm.Title;
        settings.NameDisplay = "hidden";
        vm.Refresh(raid);
        Check($"아이디를 가리면 제목도 가린다 ({vm.Title})", vm.Title != open && vm.Title == vm.Members.Single(m => m.IsSelected).Name + " 상세내역" && vm.Title.Contains("***"));
        settings.NameDisplay = "all";
        vm.Refresh(raid);
        ScrollViewer skillScroll = Find<ScrollViewer>(tabs, s => s.ScrollableHeight > 0)!;
        skillScroll.ScrollToVerticalOffset(60);
        Drain(w);
        double offset = skillScroll.VerticalOffset;
        Button chip = Find<Button>(w, b => b.DataContext is DetailMemberVM { Uid: 2 })!;
        Click(chip);
        Drain(w);
        Check("탭을 누르면 같은 창에서 그 사람으로 바뀐다", vm.Uid == 2 && vm.Title.StartsWith("쌈 ") && vm.Members.Single(m => m.IsSelected).Uid == 2);
        Check($"바꿔도 스크롤이 남는다({offset:0} → {skillScroll.VerticalOffset:0})", offset > 0 && Math.Abs(skillScroll.VerticalOffset - offset) < 1);
        tabs.SelectedIndex = CastTab;
        Drain(w);
        ScrollViewer casts = Find<ScrollViewer>(tabs, s => s.CanContentScroll && s.ScrollableHeight > 0)!;
        casts.ScrollToVerticalOffset(20);
        Drain(w);
        string firstCast = vm.TimelineCasts[0].Name;
        vm.SelectMember(1);
        Drain(w);
        Check("시전 목록도 그 사람 것으로 바뀌고 스크롤이 남는다",
            vm.TimelineCasts[0].Name != firstCast && tabs.SelectedIndex == CastTab && Math.Abs(casts.VerticalOffset - 20) < 1);
        object before = vm.Members[0];
        vm.Refresh(raid);
        Check("틱이 와도 탭 버튼은 그대로다", ReferenceEquals(before, vm.Members[0]));

        // 그래프
        tabs.SelectedIndex = GraphTab;
        Drain(w);
        var graph = (Canvas)w.FindName("GraphCanvas");
        int Lines() => graph.Children.OfType<System.Windows.Shapes.Path>().Count(p => p.Stroke != null);
        Check("열 명의 곡선이 겹친다", Lines() == 10 && vm.Legend.Count == 10);
        Check("색은 여덟 가지, 나머지 둘은 점선이다",
            vm.Graph!.Curves.Select(c => (c.Brush, c.Dashed)).Distinct().Count() == 10 && vm.Graph.Curves.Count(c => c.Dashed) == 2);
        Click(Find<Button>(w, b => b.DataContext is GraphLegendRowVM { Uid: 3 })!);
        Drain(w);
        Check("범례를 누르면 그 곡선이 꺼진다", Lines() == 9 && !vm.Legend.Single(l => l.Uid == 3).IsOn);
        Click(Find<Button>(w, b => b.DataContext is GraphLegendRowVM { Uid: 3 })!);
        Drain(w);
        Button legendRow = Find<Button>(w, b => b.DataContext is GraphLegendRowVM { Uid: 5 })!;
        legendRow.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        Check("범례에 커서를 올리면 그 곡선만 도드라진다",
            graph.Children.OfType<System.Windows.Shapes.Path>().Count(p => p.Stroke != null && p.Opacity > 0.9) == 1
            && graph.Children.OfType<System.Windows.Shapes.Path>().Last(p => p.Stroke != null).Stroke == vm.Graph.Curves.Single(c => c.Uid == 5).Brush);
        legendRow.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });

        int[] unpinned = vm.Legend.Select(l => l.Uid).ToArray();
        vm.PinAt(64);
        double[] values = vm.Legend.Select(l => double.Parse(l.ValueText, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Check("고정하면 그 시점의 DPS 순으로 선다",
            values.SequenceEqual(values.OrderByDescending(v => v)) && !unpinned.SequenceEqual(vm.Legend.Select(l => l.Uid)));
        int pin = vm.PinnedSlot!.Value;
        Key(w, System.Windows.Input.Key.Right);
        Key(w, System.Windows.Input.Key.Right);
        Key(w, System.Windows.Input.Key.Left);
        Check("방향키로 1초씩 옮긴다", vm.PinnedSlot == pin + 1 && tabs.SelectedIndex == GraphTab);
        vm.SelectMember(4);
        Check("사람을 바꿔도 고정한 시점이 남는다", vm.PinnedSlot == pin + 1);
        vm.MovePin(9999);
        Check("전투 끝을 넘지 않는다", vm.PinnedSlot == vm.Graph.Times.Count - 1);
        Key(w, System.Windows.Input.Key.Escape);
        Check("Esc 로 푼다", !vm.HasPin && vm.Legend.Select(l => l.Uid).SequenceEqual(unpinned));
        vm.SelectMember(1);
        Check($"누적 DPS 가 미터의 DPS 와 같다", Math.Abs(vm.Graph.Curves[0].Curve.Average - raid.DpsSeries[1].Sum() / 145.3) < 1);

        // 가동률
        var longest = UptimeGaps.Longest(vm.AttackUptime)[0];
        tabs.SelectedIndex = UptimeTab;
        Drain(w);
        Button longestButton = Find<Button>(w, b => b.Content as string == "최장 공백 보기")!;
        Button wholeButton = Find<Button>(w, b => b.Content as string == "전체 보기")!;
        Check("공백 목록이 긴 순이고 처음엔 전체를 본다",
            vm.Gaps.Count > 1 && vm.Gaps[0].Gap == longest && !wholeButton.IsEnabled && longestButton.IsEnabled);
        Click(longestButton);
        Drain(w);
        Check("최장 공백으로 확대한다", vm.UptimeZoom == UptimeGaps.Zoom(longest, 145_300) && vm.Gaps[0].IsSelected && wholeButton.IsEnabled);
        Click(Find<Button>(w, b => b.DataContext is UptimeGapVM g && g == vm.Gaps[1])!);
        Check("목록의 공백을 누르면 그리로 간다", vm.UptimeZoom == UptimeGaps.Zoom(vm.Gaps[1].Gap, 145_300) && !vm.Gaps[0].IsSelected);
        vm.SelectMember(3);
        Drain(w);
        Check("사람을 바꿔도 확대한 구간이 남는다", vm.IsUptimeZoomed && tabs.SelectedIndex == UptimeTab);
        Click(wholeButton);
        Check("전체 보기로 돌아온다", vm.UptimeZoom is null);

        // 다른 전투로 바뀌면 앞 전투의 시각에 매인 선택은 풀린다.
        vm.PinAt(30);
        vm.ZoomToLongestGap();
        DpsReport next = Raid(raid);
        next.BattleStart += 600_000;
        next.BattleEnd += 600_000;
        vm.SelectMember(2, next);
        Check("다른 전투로 가면 고정과 확대를 푼다", !vm.HasPin && !vm.IsUptimeZoomed && vm.Uid == 2);
        w.Close();
    }

    /// <summary>「구간 분석」 탭.</summary>
    private static void Range(
        DpsReport raid, DpsReport solo, DpsCalculator calc, MeterColorTheme theme, MeterSettings settings,
        ResourceDictionary skin, string outDir, Action<string, bool> check)
    {
        DetailsViewModel vm = Vm(raid, calc, theme, settings, false);
        DetailWindow w = Show(vm, skin, 1140, 640);
        var tabs = (TabControl)w.FindName("Tabs");
        var summary = (FrameworkElement)w.FindName("SummaryArea");
        var canvas = (Canvas)w.FindName("RangeCanvas");
        var picked = (Canvas)w.FindName("RangeSelection");
        void Call(string method, double x) => typeof(DetailWindow)
            .GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w, [x]);
        double X(double sec) => 48 + sec / 145.3 * (canvas.ActualWidth - 40 - 48);
        void Drag(double fromSec, double toSec)
        {
            Call("BeginRangeDrag", X(fromSec));
            for (int i = 1; i <= 10; i++) Call("MoveRangeDrag", X(fromSec + (toSec - fromSec) * i / 10));
            Call("EndRangeDrag", X(toSec));
            Drain(w);
        }

        check("다른 탭에서는 구간을 계산하지 않는다", vm.RangePlayers.Count == 0 && summary.IsVisible);
        tabs.SelectedIndex = RangeTab;
        Drain(w);
        check("구간 분석에서는 위쪽 요약을 접는다", !summary.IsVisible && canvas.ActualHeight > 180);
        check("단추는 전체 · 그로기마다 하나 · 합계다",
            vm.RangePresets.Select(p => p.Label).SequenceEqual(["전체 전투", "1차 그로기", "2차 그로기", "그로기 합계"]));
        check("처음에는 전투 전체이고 미터의 DPS·기여도와 같다",
            vm.IsWholeFight && picked.Children.Count == 0 && vm.RangePlayers.Count == 10 && vm.RangePlayers.All(p =>
                p.DpsText == MeterFormat.FormatAmount((long)Math.Round(raid.Information[p.Uid].Dps))
                && p.ShareText == MeterFormat.FormatPercent(raid.Information[p.Uid].Contribution)));
        check("열 명의 곡선과 보스 HP, 그로기 띠를 그린다",
            canvas.Children.OfType<System.Windows.Shapes.Path>().Select(p => p.Stroke).Distinct().Count() == 8
            && canvas.Children.OfType<Polyline>().Count() == 1 && canvas.Children.OfType<System.Windows.Shapes.Rectangle>().Count() == 2);

        Click(Find<RadioButton>(w, b => b.DataContext is RangePresetVM { Label: "1차 그로기" })!);
        Drain(w);
        string groggyDps = vm.RangePlayers[0].DpsText;
        check($"단추를 누르면 그 구간으로 바뀐다({vm.RangeText})",
            vm.RangeText == "0:43 – 0:48 · 5.2초" && vm.RangePresets.Single(p => p.IsSelected).Label == "1차 그로기" && picked.Children.Count > 0);

        Drag(20, 50.2);
        check($"끌면 1초 눈금으로 고른다({vm.RangeText})",
            vm.SelectedRanges is [{ FromMs: 20_000, ToMs: 50_000 }] && vm.RangeText == "0:20 – 0:50 · 30초" && !vm.RangePresets.Any(p => p.IsSelected));
        Drag(50, 60);
        check("오른쪽 손잡이를 끌면 끝만 움직인다", vm.SelectedRanges is [{ FromMs: 20_000, ToMs: 60_000 }]);
        Drag(20, 65);
        check("손잡이가 반대쪽을 넘어가도 뒤집히기만 한다", vm.SelectedRanges is [{ FromMs: 60_000, ToMs: 65_000 }]);
        Drag(140, 400);
        check("전투 끝을 넘지 않는다", vm.SelectedRanges is [{ FromMs: 140_000, ToMs: 145_300 }]);
        Call("BeginRangeDrag", X(45.5));
        Call("EndRangeDrag", X(45.5));
        check("그로기 띠를 누르면 그 그로기를 고른다", vm.RangePresets[1].IsSelected && vm.RangePlayers[0].DpsText == groggyDps);
        Call("BeginRangeDrag", X(80));
        Call("EndRangeDrag", X(80));
        check("빈 곳을 누르기만 하면 그대로다", vm.RangePresets[1].IsSelected);

        string mine = vm.RangeSkillTitle;
        Click(Find<Button>(w, b => b.DataContext is RangePlayerVM { Uid: 3 })!);
        Drain(w);
        check("표에서 사람을 누르면 그 사람의 스킬로 바뀌고 구간은 남는다",
            vm.Uid == 3 && vm.RangeSkillTitle != mine && vm.RangePresets[1].IsSelected && vm.RangePlayers.Single(p => p.IsSelected).Uid == 3);
        double sum = vm.RangeSkills.Sum(s => s.Share);
        check("스킬 비중의 합이 100%다", vm.RangeSkills.Count > 1 && Math.Abs(sum - 1) < 1e-6);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) { vm.DragRange(10, 30 + i); w.UpdateLayout(); }
        Console.WriteLine($"  끄는 동안 눈금 하나: {watch.ElapsedMilliseconds / 100.0:0.0}ms (타격 {raid.Trace!.Hits.Sum(h => h.Value.Sum(s => s.Rows.Length / 2)):N0})");

        tabs.SelectedIndex = 0;
        Drain(w);
        check("다른 탭으로 가면 요약이 돌아오고 가동률 띠도 그대로다",
            summary.IsVisible && ((Canvas)w.FindName("UptimeCanvas")).Children.Count > 0);

        tabs.SelectedIndex = RangeTab;
        DpsReport old = Raid(raid);
        old.BattleStart += 600_000;
        old.BattleEnd += 600_000;
        old.Trace = BattleTrace.Empty;
        vm.SelectMember(2, old);
        Drain(w);
        check("구간 자료가 없는 옛 기록은 안내만 뜨고 나머지는 열린다",
            !vm.HasRange && vm.HasData && vm.HasGraph && vm.Skills.Count > 0 && tabs.SelectedIndex == RangeTab);
        Save(w, outDir, "detail2_range_old");
        vm.SelectMember(2, raid);
        Drain(w);
        check("자료가 있는 전투로 오면 전체 전투부터 다시 본다", vm.HasRange && vm.IsWholeFight && vm.RangePlayers.Count == 10);

        DpsReport calm = Raid(raid);
        calm.BattleStart += 900_000;
        calm.BattleEnd += 900_000;
        calm.Trace = calm.Trace! with { Groggy = [], BossHp = [] };
        vm.SelectMember(1, calm);
        Drain(w);
        check("그로기가 없던 전투에는 전체 전투만 있다", vm.RangePresets.Select(p => p.Label).SequenceEqual(["전체 전투"]));
        Save(w, outDir, "detail2_range_no_groggy");
        w.Close();
    }

    private static DetailsViewModel Vm(
        DpsReport r, DpsCalculator calc, MeterColorTheme theme, MeterSettings settings, bool light, bool soloOnly = false) =>
        new(r, 1, calc, "콘팡", theme, settings.FontFamily, settings: settings, lightSkin: light,
            shownPlayers: () => r.Contributors.Where(c => !soloOnly || c.Id == 1)
                .Select(c => new ShownPlayer(c.Id, c.Nickname, c.Job, c.IsExecutor)).ToList());

    /// <summary>10인 공대. 한 사람 샘플의 곡선과 타격을 사람마다 조금씩 밀어 만든다.</summary>
    private static DpsReport Raid(DpsReport solo)
    {
        string[] names = ["콘팡", "쌈", "강까", "노까", "와플맛집사장님", "두부", "초코송이", "빗자루", "마루", "여섯글자이름"];
        JobClass[] jobs = [.. solo.Contributors.Select(c => c.Job!.Value), .. Enum.GetValues<JobClass>()]; // 첫 사람은 버프 샘플과 같은 직업이어야 레인이 그려진다
        long[] basis = solo.DpsSeries[1];
        var report = new DpsReport
        {
            BattleStart = solo.BattleStart, BattleEnd = solo.BattleEnd, Target = solo.Target,
            Contributors = [], Information = new Dictionary<int, DpsInformation>(),
            AttackUptime = new Dictionary<int, AttackUptime>(),
            Trace = new BattleTrace([],
                Enumerable.Range(0, 146).Select(s => (int)Math.Round(1000 - 960 * Math.Pow(s / 145.0, 1.15))).ToArray(),
                [new GroggyWindow(43_000, 48_150, true), new GroggyWindow(101_300, 106_450, true)]),
        };
        double total = Enumerable.Range(0, 10).Sum(i => 1.0 - i * 0.07);
        for (int i = 0; i < 10; i++)
        {
            int uid = i + 1;
            double share = 1.0 - i * 0.07;
            var series = new long[basis.Length];
            for (int s = 0; s < series.Length; s++)
            {
                series[s] = (long)(basis[(s + i * 9) % basis.Length] * share);
            }

            var hits = new List<int>();
            for (int ms = i * 400; ms < 145_300; ms += 1_400 + i * 90)
            {
                int shifted = (ms + i * 7_000) % 145_300;
                if (shifted is not (>= 45_000 and < 58_000 or >= 102_000 and < 108_000 or >= 20_000 and < 24_500)) hits.Add(ms);
            }

            report.Contributors.Add(new User(uid, names[i], 1001, jobs[i % jobs.Length], isExecutor: uid == 1, power: 600_000));
            report.Information[uid] = new DpsInformation(series.Sum(), series.Sum() / 145.3, share / total * 100, share / total * 100);
            report.DpsSeries[uid] = series;
            report.AttackUptime[uid] = AttackUptime.Build(145_300, hits, [70_000, 80_000]);
            report.BuffRates[uid] = solo.BuffRates.GetValueOrDefault(1) ?? [];
            report.BuffIntervals[uid] = solo.BuffIntervals.GetValueOrDefault(1) ?? [];
            report.SkillDetailsSnapshot[uid] = solo.SkillDetailsSnapshot[1];
            report.Trace.Hits[uid] = Hits(series, solo.SkillDetailsSnapshot[1], i);
            report.SkillCasts[uid] = Enumerable.Range(0, 80)
                .Select(k => new SkillCastRow(15_210_000 + i, $"{names[i]} 스킬 {k % 5}", solo.BattleStart + k * 1_700L))
                .Concat(solo.SkillDetailsSnapshot[1].Values.SelectMany((s, n) => Enumerable.Range(1, 145_000 / (900 + n * 800))
                    .Select(k => new SkillCastRow(s.SkillCode, s.Name!, solo.BattleStart + k * (900L + n * 800), n > 1)))).ToList();
        }

        return report;
    }

    /// <summary>초당 피해를 그 초 안의 타격으로 쪼갠다. 합은 초당 피해와 같다.</summary>
    private static List<SkillHits> Hits(long[] series, Dictionary<string, AnalyzedSkill> skills, int seed)
    {
        int[] codes = skills.Keys.Select(int.Parse).ToArray();
        var rows = codes.ToDictionary(c => c, _ => (Last: 0, Rows: new List<int>()));
        for (int s = 0; s < series.Length; s++)
        {
            const int perSecond = 12;
            for (int k = 0; k < perSecond; k++)
            {
                int code = codes[(int)(codes.Length * Math.Pow((s * 7 + k * 5 + seed * 3) % 23 / 23.0, 2))];
                int at = Math.Min(s * 1_000 + k * 80, 145_300);
                (int last, List<int> list) = rows[code];
                list.Add(at - last);
                list.Add((int)(series[s] / perSecond + (k == 0 ? series[s] % perSecond : 0)));
                rows[code] = (at, list);
            }
        }

        return rows.Where(r => r.Value.Rows.Count > 0).Select(r => new SkillHits(r.Key, false, r.Value.Rows.ToArray())).ToList();
    }

    private static DetailWindow Show(DetailsViewModel vm, ResourceDictionary palette, double width, double height)
    {
        var w = new DetailWindow { DataContext = vm, Width = width, Height = height, Left = -10000, Top = -10000 };
        w.Resources.MergedDictionaries.Insert(0, palette);
        w.Show();
        Drain(w);
        return w;
    }

    private static void Save(DetailWindow w, string outDir, string name)
    {
        Drain(w);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(w.RenderSnapshot()));
        using FileStream fs = File.Create(System.IO.Path.Combine(outDir, name + ".png"));
        encoder.Save(fs);
    }

    private static void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));

    private static void Key(Window w, System.Windows.Input.Key key) =>
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    private static void Drain(Window w) => w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && match(t))
            {
                return t;
            }

            if (Find(child, match) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }
}
