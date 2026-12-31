using System.Diagnostics;
using System.Windows;
using WaffleMeter.App.Core;
using WaffleMeter.Stats;

namespace WaffleMeter.App.Wpf;

public partial class App
{
    private WebBattlesWindow? _webBattles;
    private MyBattlesService? _webBattlesService;

    /// <summary>전투 기록 창의 「웹 기록」. 열려 있으면 닫는다.</summary>
    private void ToggleWebBattles(MeterServices services, OverlayWindow owner)
    {
        if (_webBattles != null)
        {
            _webBattles.Close();
            return;
        }

        if (_webBattlesService is null)
        {
            MyBattlesService created = new(request => services.StatsApi.PostMyBattles(request, services.Version));
            _webBattlesService = created;
            services.Consent.UploadConsentWithdrawn += hash =>
            {
                created.Forget(hash); // 화면이 바뀌기를 기다리지 않고 바로 버린다
                Dispatcher.BeginInvoke(() => _ = (_webBattles?.DataContext as WebBattlesViewModel)?.Reload());
            };
        }

        var vm = new WebBattlesViewModel(_webBattlesService, () => WebBattlesCharacters(services), _settings!, _skin?.IsLight == true);
        var window = new WebBattlesWindow(vm) { Owner = owner };
        LoadWindowSize(services.Props, "webBattlesWidth", "webBattlesHeight", window);
        PlaceDetailWindow(_historyPanelVisible && _historyPanel != null ? _historyPanel : PanelAnchor(owner), window);
        window.OpenRequested += battle => Process.Start(new ProcessStartInfo
        {
            FileName = StatsApiClient.BattleReportUrl(battle.ReportId, battle.ParticipantId), UseShellExecute = true,
        });
        window.Closed += (_, _) => _webBattles = null;
        _webBattles = window;
        window.Show();
        AttachScreenClamp(window);
        AttachResize(window, services.Props, "webBattlesWidth", "webBattlesHeight");
        _ = vm.Reload();
    }

    /// <summary>업로드에 동의한 내 캐릭터, 접속 중인 캐릭터가 먼저. 이 PC 가 볼 수 있는지는 서버가 판정한다.</summary>
    private IReadOnlyList<WebBattlesCharacter> WebBattlesCharacters(MeterServices services) =>
        services.Consent.ListCharacters()
            .Where(c => c.State == nameof(StatsConsentManager.State.accepted))
            .Select(c =>
            {
                string name = MeterFormat.DisplayName(c.Nickname, _settings!.NameDisplayMode, isUser: true);
                string server = ServerNames.GetServerLabel(c.Server);
                return new WebBattlesCharacter(c.IdentityHash, server.Length > 0 ? $"{name} · {server}" : name);
            })
            .ToList();
}
