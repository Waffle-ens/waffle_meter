using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.App.Wpf;
using WaffleMeter.App.Wpf.Controls;
using WaffleMeter.Data;
using WaffleMeter.Services;
using WaffleMeter.Stats;

namespace WaffleMeter.Tools.UiPreview;

/// <summary>내 스킨 고르기(<c>WAFFLE_PREVIEW_ONLY=namefx</c>) — 초안·자격·되돌리기·적용과 테마 탭의 실제 모습.
/// 서버로는 보내지 않는다(적용은 가짜 응답).</summary>
internal static class NameFxPickerPreview
{
    private static int _passed, _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; } else { _failed++; Console.WriteLine($"  FAIL {name}"); }
    }

    public static void Run(Dictionary<string, ResourceDictionary> skins, string outDir)
    {
        string dir = Path.Combine(Path.GetTempPath(), "waffle_namefx_preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Behaviour(Path.Combine(dir, "behaviour"));
            foreach ((string skin, ResourceDictionary palette) in skins)
            {
                Tab(palette, skin, outDir, Path.Combine(dir, skin));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Console.WriteLine($"  namefx: {_passed} passed, {_failed} failed");
    }

    private static void Behaviour(string dir)
    {
        Directory.CreateDirectory(dir);
        var props = new PropertyHandler(dir);
        var settings = new MeterSettings(props) { ShowPreCombatRoster = true };
        var sent = new List<(string, string?)>();
        bool accept = true;
        var picker = new NameFxPickerViewModel("1.0.0", settings, new MeterColorTheme(props), EncounterCatalog.Empty, () => false,
            (effect, gauge) => { sent.Add((effect, gauge)); return (accept, accept ? "적용했습니다." : "거절"); });
        NameFxChip Fx(string id) => picker.Effects.Single(c => c.Id == id);
        NameFxChip Gauge(string id) => picker.Gauges.Single(c => c.Id == id);

        Check("카탈로그 전체를 보여 준다", picker.Effects.Count == NameFxPalette.NameEffects.Length && picker.Gauges.Count == NameFxPalette.GaugeSkins.Length + 1);
        picker.Load(new StatsOwnCharacter(false), null, null, hasUploaded: false, localOnly: false);
        picker.PickEffect("berry");
        Check("인식 전에도 미리보기는 되고 적용은 막힌다", Fx("berry").IsPicked && !picker.CanApply && picker.Note.Contains("인식", StringComparison.Ordinal));

        var me = new StatsOwnCharacter(true, 7, "콘팡", 1001, "마도성", 656_000);
        picker.Load(me, JobClass.SORCERER, null, true, false);
        picker.PickGauge("matcha");
        Check("자격이 없으면 이유를 말한다", !picker.CanApply && picker.Note.Contains("자격", StringComparison.Ordinal) && Fx("syrup").IsPicked);

        NameFxEntry grant = new() { Hash = "x", EffectId = "butter", GaugeId = "matcha", Kind = "supporter" };
        picker.Load(new StatsOwnCharacter(true, 8, "쌈", 1001, "검성", 600_000), JobClass.GLADIATOR, grant, true, false);
        Check("다른 캐릭터는 앞사람의 초안을 물려받지 않는다", Fx("butter").IsPicked && !picker.CanRevert && !picker.CanApply);
        Check("내 닉네임으로 보여 준다", Fx("butter").Sample == "쌈" && picker.Combat.Rows[0].Name == "쌈" && picker.Idle.Rows.Any(r => r.Name == "쌈"));
        Check("꼬리표가 붙는다", Fx("butter").Tag == "적용 중" && Fx("syrup").Tag == "" && Fx("flame").Tag == "랭커 전용");
        picker.PickEffect("flame");
        Check("자격 밖은 미리보기만 된다", !picker.CanApply && picker.CanRevert && picker.Note.Contains("랭커 전용", StringComparison.Ordinal));
        picker.PickEffect("syrup");
        picker.PickGauge("");
        Check("고르기만 해서는 보내지 않는다", sent.Count == 0 && picker.CanApply && Gauge("").IsPicked && Fx("butter").Tag == "적용 중");

        accept = false;
        Wait(picker.ApplyAsync());
        Check("거절되면 고른 것이 남고 이유가 보인다", picker.Note == "거절" && picker.CanApply && Fx("butter").Tag == "적용 중");
        accept = true;
        Wait(picker.ApplyAsync());
        Check("적용하면 게이지 없음까지 함께 간다", sent.Count == 2 && sent[1] == ("syrup", null) && Fx("syrup").Tag == "적용 중" && !picker.CanApply);
        picker.Revert();
        Check("적용한 뒤에도 이전 스킨을 다시 고를 수 있다", Fx("butter").IsPicked && Gauge("matcha").IsPicked && picker.CanApply && sent.Count == 2);

        settings.NameFxMode = "off";
        picker.Refresh();
        Check("표시가 꺼져 있으면 미리보기가 비는 이유를 말한다", picker.DisplayNoteVisibility == Visibility.Visible);
        settings.ShowPreCombatRoster = false;
        picker.Refresh();
        Check("대기 화면이 비는 이유를 말한다", picker.Idle.Rows.Count == 0 && picker.IdleHiddenVisibility == Visibility.Visible);
        picker.Detach();
    }

    private static void Tab(ResourceDictionary palette, string skin, string outDir, string dir)
    {
        Directory.CreateDirectory(dir);
        string hash = StatsIdentity.CharacterIdentityHash(1001, "콘팡")!;
        var props = new PropertyHandler(dir);
        Directory.CreateDirectory(Path.GetDirectoryName(NameFxRoster.FilePath(props.AppDirectory()))!);
        File.WriteAllText(NameFxRoster.FilePath(props.AppDirectory()),
            $"{{\"schemaVersion\":1,\"entries\":[{{\"h\":\"{hash}\",\"e\":\"butter\",\"k\":\"supporter\"}}]}}");
        var settings = new MeterSettings(props) { ShowPreCombatRoster = true };
        var services = new MeterServices(props, nameFxCatalogue: new NameFxCatalogue(NameFxPalette.IsKnownNameEffect, NameFxPalette.IsKnownGauge));
        services.Data.SaveNickname(7, "콘팡", true, 1001, 25);
        services.Data.SaveUserPower(7, 656_000);
        var skinManager = new SkinManager(props);
        skinManager.Apply(skin.ToLowerInvariant());
        var svm = new SettingsViewModel(services, settings, new MeterColorTheme(props), skinManager,
            new OverlayController(new OverlayWindow(), props), new HotkeyHandler(props),
            new BuffPresetManager(settings, _ => { }, _ => { }), new GameOptimizerService()) { SelectedNav = "theme" };
        NameFxPickerViewModel picker = svm.NameFxPicker;
        Check($"설정창이 내 캐릭터와 명단을 읽는다 ({skin})", picker.Effects[0].Sample == "콘팡" && picker.Effects.Single(c => c.Id == "butter").Tag == "적용 중");
        picker.PickEffect("syrup");
        picker.PickGauge("berryglaze");
        svm.RefreshMyNameFx();
        Check($"다시 읽어도 고르던 것이 남는다 ({skin})", picker.Effects.Single(c => c.Id == "syrup").IsPicked);

        var window = new SettingsWindow(svm);
        window.Resources.MergedDictionaries.Add(palette);
        window.ShowActivated = window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -12000;
        window.Show();
        Pump(300);
        NameFxPickerCard card = Find<NameFxPickerCard>(window)!;
        card.BringIntoView();
        Pump(500);
        Check($"카드가 가로로 넘치지 않는다 ({skin})", card.ActualWidth > 300 && card.ActualHeight < 420);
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
        using (FileStream file = File.Create(Path.Combine(outDir, $"namefx_{skin}.png")))
        {
            png.Save(file);
        }

        window.Close();
    }

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if ((child as T ?? Find<T>(child)) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static void Wait(Task task)
    {
        for (int i = 0; i < 50 && !task.IsCompleted; i++)
        {
            Pump(20);
        }

        Check("적용이 끝난다", task.IsCompletedSuccessfully);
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
