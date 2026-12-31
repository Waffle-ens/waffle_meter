using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using WaffleMeter.App.Core;
using WaffleMeter.Services;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 시스템 안내의 배선 — 캡처가 안 되거나 캐릭터를 모를 때의 안내 카드, 실행 중 업데이트 확인과 알림, 진단 정보 복사,
/// 시작 실패 대화상자. 판단과 문구는 App.Core(<see cref="CaptureGuidance"/>·<see cref="UpdateReminder"/>·
/// <see cref="DiagnosticReport"/>·<see cref="StartupFailure"/>)가 만든다.
/// </summary>
public partial class App
{
    private const string RecognitionGuideHiddenKey = "captureGuide.recognitionHidden";

    /// <summary>게임 통신이 이만큼 안에 들어왔으면 게임이 떠 있는지 프로세스를 뒤지지 않는다.</summary>
    private const long GameAliveMs = 10_000;

    private readonly CaptureGuidance _captureGuidance = new();
    private readonly UpdateReminder _updateReminder = new();
    private readonly HashSet<CaptureGuideKind> _guidesShown = new(); // 이번 게임 실행에서 이미 띄운 안내
    private DispatcherTimer? _guidanceTimer;
    private CaptureGuideKind _guideKind;
    private AlarmToastViewModel? _guideToast;
    private CaptureStage _captureStage;
    private string? _captureFailure;   // 사용자 문장
    private string? _lastCaptureError; // 원문(진단용)
    private bool _gameRunning;
    private bool _guidanceBusy;

    private void StartSystemGuidance(MeterServices services, OverlayViewModel viewModel)
    {
        _guidanceTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _guidanceTimer.Tick += async (_, _) =>
        {
            if (_guidanceBusy)
            {
                return;
            }

            _guidanceBusy = true;
            try
            {
                await RefreshCaptureGuidance(services, viewModel);
                TickUpdates(viewModel);
            }
            catch (Exception ex)
            {
                TryLogCrash(ex); // 안내가 본 기능을 방해하면 안 된다
            }
            finally
            {
                _guidanceBusy = false;
            }
        };
        _guidanceTimer.Start();
    }

    private void SetCaptureStage(CaptureStage stage, string? failure = null, string? raw = null)
    {
        _captureStage = stage;
        _captureFailure = failure;
        _lastCaptureError = raw ?? failure ?? _lastCaptureError;
    }

    private async Task RefreshCaptureGuidance(MeterServices services, OverlayViewModel viewModel)
    {
        long lastPacket = services.LastGamePacketAtMs;
        _gameRunning = (lastPacket > 0 && NowMs() - lastPacket < GameAliveMs)
                       || await Task.Run(() => new GameOptimizerService().IsGameRunning());

        CaptureGuideKind kind = _captureGuidance.Evaluate(new CaptureGuideInput(
            _gameRunning, _captureStage, _engine?.SegmentsReceived ?? 0, services.LastGamePacketAtMs,
            viewModel.RecognizedVisibility == Visibility.Visible, _pendingLobbyRoster is not null, NowMs()));
        viewModel.SetReceiving(_captureGuidance.Receiving);

        if (!_gameRunning)
        {
            _guidesShown.Remove(CaptureGuideKind.HelperFailed);
            _guidesShown.Remove(CaptureGuideKind.NoTraffic);
            _guidesShown.Remove(CaptureGuideKind.NoGameTraffic);
        }

        if (kind == _guideKind)
        {
            return;
        }

        _guideKind = kind;
        if (_guideToast is { } old)
        {
            _guideToast = null;
            _alarmToast?.Dismiss(old); // 상황이 바뀌었다 — 첫 게임 통신이 오면 여기서 스스로 닫힌다
        }

        if (kind == CaptureGuideKind.None || _alarmToast is null
            || (kind == CaptureGuideKind.NotRecognized && services.Props.GetProperty(RecognitionGuideHiddenKey) == "true")
            || !_guidesShown.Add(kind))
        {
            return;
        }

        CaptureGuideText text = CaptureGuideText.For(kind, CaptureBackendId(services), _captureFailure);
        var toast = new AlarmToastViewModel();
        toast.SetGuide(text.Title, text.Body, sticky: kind != CaptureGuideKind.NotRecognized);
        if (kind == CaptureGuideKind.NotRecognized)
        {
            toast.SetAction("다시 보지 않기", () => services.Props.SetProperty(RecognitionGuideHiddenKey, "true"));
        }

        _guideToast = toast;
        _alarmToast.Push(toast, AlarmToastAnchor());
    }

    private static string CaptureBackendId(MeterServices services) =>
        services.Props.GetProperty("captureBackend") ?? "windivert";

    /// <param name="status">미터 상태줄. 주기 확인은 넘기지 않는다 — 한 시간마다 실패 문구가 뜨면 소음이다.</param>
    private void CheckForUpdates(Action<string>? status)
    {
        _updateReminder.OnCheckStarted(NowMs());
        _ = _updateService?.CheckAndDownloadAsync(status);
    }

    private void TickUpdates(OverlayViewModel viewModel)
    {
        bool inCombat = _combatActive || InCombatNow();
        if (_updateReminder.IsCheckDue(NowMs(), inCombat))
        {
            CheckForUpdates(status: null);
        }

        if (_updateReminder.TakeAnnouncement(inCombat) is not null)
        {
            ShowUpdateToast();
        }
    }

    private void ShowUpdateToast()
    {
        if (_updateToast is null)
        {
            return;
        }

        Rect wa = SystemParameters.WorkArea;
        _updateToast.Left = wa.Right - _updateToast.Width - 16;
        _updateToast.Top = wa.Bottom - 130;
        _updateToast.Present(true);
    }

    /// <summary>「진단 정보 복사」. 클립보드에 넣기만 한다 — 어디로도 보내지 않는다.</summary>
    private Task<bool> CopyDiagnosticsAsync(MeterServices services)
    {
        string captureState = _captureStage switch
        {
            CaptureStage.Starting => "헬퍼 시작 중",
            CaptureStage.Failed => "실패",
            _ => _captureGuidance.Receiving ? "게임 통신 수신 중"
                : _engine?.SegmentsReceived > 0 ? "헬퍼 연결됨 · 게임 통신 없음"
                : "헬퍼 연결됨 · 들어오는 통신 없음",
        };
        string text = DiagnosticReport.Build(
            new DiagnosticInfo(
                services.Version,
                RuntimeInformation.OSDescription,
                CaptureBackendId(services),
                captureState,
                _gameRunning ? "실행 중" : "꺼져 있음",
                _updateService?.LastStatus.Text ?? string.Empty,
                UpdateFailureRecord.Load(services.Props, services.Version),
                _lastCaptureError,
                LastCrash()),
            DateTimeOffset.Now,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return ClipboardRetry.TryWriteAsync(() => Clipboard.SetText(text));
    }

    private static string? LastCrash()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "crash.log");
            return File.Exists(path) ? DiagnosticReport.LastLogEntry(File.ReadAllText(path)) : null;
        }
        catch
        {
            return null; // 진단은 없는 대로 보낸다
        }
    }

    /// <summary>기동 중에 던져진 예외. 미터 창이 이미 떠 있으면 알리고 계속 가고, 아니면 끝낸다 — 창 없이 살아 있는
    /// 프로세스는 단일 실행 잠금을 쥔 채 남아 다시 켜도 아무 반응이 없게 만든다.</summary>
    private void OnStartupFailed(string stage, Exception ex, string? logPath)
    {
        Program.ShowStartupFailure(stage, ex, logPath);
        if (_overlayWindow is not { IsVisible: true })
        {
            Environment.Exit(1);
        }
    }
}
