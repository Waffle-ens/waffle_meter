using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Data;
using WaffleMeter.Stats;

namespace WaffleMeter.App.Wpf;

// 전투 기록 패널.
public partial class App
{
    private static readonly IReadOnlyDictionary<int, RowTier> NoTiers = new Dictionary<int, RowTier>();

    /// <summary>지난 전투가 미터에 떠 있는 동안 참. 새 전투나 초기화에서 <see cref="LeaveHistory"/> 로 내린다.</summary>
    private bool _viewingHistory;
    private long _historyBaselineBattleStart;

    /// <summary>지금 저장소에 적용돼 있는 보관 개수.</summary>
    private int _historyLimit;
    private bool _askingHistoryLimit;

    private void WireHistoryPanel(MeterServices services, OverlayWindow overlay, OverlayViewModel meterViewModel)
    {
        MeterSettings settings = _settings!;
        SkinManager skin = _skin!;
        var webService = new MyBattlesService(request => services.StatsApi.PostMyBattles(request, services.Version));
        var web = new WebBattlesViewModel(webService, () => WebBattlesCharacters(services), () => skin.IsLight);
        web.DetailRequested += battle => Process.Start(new ProcessStartInfo
        {
            FileName = StatsApiClient.BattleReportUrl(battle.ReportId, battle.ParticipantId), UseShellExecute = true,
        });
        services.Consent.UploadConsentWithdrawn += hash =>
        {
            webService.Forget(hash); // 화면이 바뀌기를 기다리지 않고 바로 버린다
            Dispatcher.BeginInvoke(web.OnConsentWithdrawn);
        };

        var history = new BattleHistoryViewModel(settings, services.Data.Encounters, () => skin.IsLight)
        {
            Web = web,
            HasReplay = report => FindRecording(services, report) is not null,
            Tiers = (report => RecordTiers(services, report),
                () => settings.TierShow && settings.TierEffects != "off" ? services.Tier.Artifact : null),
        };
        var panel = new HistoryPanel { DataContext = history };
        _historyViewModel = history;
        _historyPanel = panel;
        skin.Changed += history.Restyle;

        // 옛 좁은 패널의 크기(historyPanelWidth/Height)는 이어받지 않는다.
        LoadWindowSize(services.Props, "historyWidth", "historyHeight", panel);
        panel.Show();
        panel.Park();
        _controller?.RegisterOverlay(panel);
        AttachScreenClamp(panel);
        AttachResize(panel, services.Props, "historyWidth", "historyHeight");
        _historyPanelPositioned = LoadPanelPosition(services.Props, panel, "historyPanelX", "historyPanelY");
        ClampWhenLoaded(panel); // a persisted off-screen panel position should restore reachable
        panel.PositionChanged += (left, top) =>
        {
            _historyPanelPositioned = true;
            services.Props.SetProperty("historyPanelX", left.ToString("0", CultureInfo.InvariantCulture));
            services.Props.SetProperty("historyPanelY", top.ToString("0", CultureInfo.InvariantCulture));
        };
        panel.CloseRequested += Close;

        // Saved-battle snapshots arrive on the consumer thread; cache them on the UI thread. BeginInvoke
        // (not Invoke) so the consumer never blocks on the UI thread — during app shutdown the UI thread is
        // itself joining the consumer, and a synchronous Invoke there would mutually deadlock (and stall the
        // shutdown save). A history-panel refresh is not latency-critical; if the dispatcher is already
        // shutting down the post simply doesn't run.
        services.BattleListChanged += battles => Dispatcher.BeginInvoke(() => history.SetBattles(battles));
        // 디스크에서 불러온 기록은 알림 없이 이미 들어 있다. 엔진이 아직 안 돌아 여기서 읽어도 된다.
        history.SetBattles(services.Data.RecentBattleList());

        history.ShowRequested += report =>
        {
            _viewingHistory = true;
            _historyBaselineBattleStart = _lastReport?.BattleStart ?? 0;
            meterViewModel.SetRosterResurface(false); // Feature 1: 기록 재생은 라이브 로스터 불일치로 절대 비우지 않는다
            meterViewModel.SetLiveFeed(false); // 저장 전투는 HP 한 점으로 얼어 있다 — HP 기울기 표본에 섞지 않는다
            meterViewModel.Update(report);
            history.SetOnMeter(report);
        };
        history.DetailRequested += (report, uid) => ToggleDetail(uid, report, pinned: true, services, panel, meterViewModel);
        history.ReplayRequested += report =>
        {
            if (FindRecording(services, report) is { } rec)
            {
                ShowReplayWindow(rec, panel);
            }
        };
        history.LimitRequested += () =>
        {
            OpenSettingsFromTray(overlay);
            _settingsWindow?.GoToSetting(BattleHistoryRetention.Key);
        };

        _historyLimit = settings.BattleHistoryLimit;
        settings.PropertyChanged += (_, e) =>
        {
            // 콤보, 줄 되돌리기, 설정 코드 가져오기가 모두 여기로 온다.
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MeterSettings.BattleHistoryLimit))
            {
                Dispatcher.BeginInvoke(ApplyHistoryLimit);
            }
        };

        // The 기록 header button toggles the panel.
        overlay.HistoryRequested += () =>
        {
            if (_historyPanelVisible)
            {
                Close();
                return;
            }

            if (!_historyPanelPositioned)
            {
                PlaceDetailWindow(PanelAnchor(overlay), panel);
            }

            history.Open();
            _historyPanelVisible = true;
            panel.Present(true);
            panel.RevealSelected();
        };

        void Close()
        {
            _historyPanelVisible = false;
            panel.Park();
            history.Close();
        }
    }

    /// <summary>미터가 라이브로 돌아간다. 단축키 스레드에서도 부른다.</summary>
    private void LeaveHistory()
    {
        _viewingHistory = false;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_viewingHistory)
            {
                _historyViewModel?.SetOnMeter(null);
            }
        });
    }

    /// <summary>지난 전투의 사람별 전투 등급. 주간 던전 등급은 얹지 않는다 — 그건 지금 그 캐릭터의 성적이다.</summary>
    private IReadOnlyDictionary<int, RowTier> RecordTiers(MeterServices services, DpsReport report) =>
        _settings is { TierShow: true } s && s.TierEffects != "off"
            ? TierEvaluator.Evaluate(report, services.Tier.Artifact, standings: null,
                u => StatsIdentity.CharacterIdentityHash(u.Server, u.Nickname), report.TrialDifficulty) ?? NoTiers
            : NoTiers;

    /// <summary>바뀐 보관 개수를 저장소에 적용한다. 지워질 기록이 있으면 먼저 묻고, 그만두면 설정을 되돌린다.</summary>
    private void ApplyHistoryLimit()
    {
        if (_askingHistoryLimit || _settings is not { } settings || _historyViewModel is not { } history)
        {
            return;
        }

        int want = settings.BattleHistoryLimit;
        if (want == _historyLimit)
        {
            return;
        }

        (int Battles, int Dummies) removed = BattleHistoryRetention.Removed(history.Reports, want);
        if (removed is not (0, 0))
        {
            _askingHistoryLimit = true;
            try
            {
                (string heading, string body, string confirm) = BattleHistoryRetention.Ask(removed, want);
                if (new ConfirmDialog(heading, body, confirm) { Owner = (Window?)_settingsWindow ?? _overlayWindow }.ShowDialog() != true)
                {
                    settings.BattleHistoryLimit = _historyLimit;
                    return;
                }
            }
            finally
            {
                _askingHistoryLimit = false;
            }
        }

        _historyLimit = want;
        _engine?.RequestHistoryLimit(want);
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
