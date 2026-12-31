using Velopack;
using Velopack.Sources;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// In-app auto-update via Velopack (replaces the Kotlin msiexec updater). Checks the GitHub release
/// feed, downloads the delta, and applies on demand. No-op when the app was not installed via Velopack
/// (e.g. a dev `dotnet run`), so it is safe to call unconditionally on startup.
/// </summary>
public sealed class UpdateService
{
    private const string RepoUrl = "https://github.com/Waffle-ens/waffle_meter";

    /// <summary>Where the newest installer can be downloaded by hand — the way out when the in-app update cannot
    /// work on this PC (blocked folder, request limit, not an installed copy).</summary>
    public const string ManualDownloadUrl = RepoUrl + "/releases/latest";

    private readonly UpdateManager? _manager;

    public enum UpdateStage { Downloading, Ready, Failed }

    /// <summary>Where the last check stands, for a screen that wants to show it (설정 › 업데이트).</summary>
    public enum CheckState
    {
        /// <summary>No check has run in this session.</summary>
        Idle,
        Checking,
        UpToDate,
        Downloading,
        Ready,
        Failed,

        /// <summary>Not a Velopack install (a dev run): there is nothing to update in place.</summary>
        NotInstalled,
    }

    /// <param name="Text">One user-facing line describing the state.</param>
    /// <param name="Failure">Set only for <see cref="CheckState.Failed"/>: the cause and what to do about it.</param>
    public sealed record CheckStatus(CheckState State, string Text, UpdateFailure? Failure = null);

    /// <summary>Raised on update progress: (stage, version-or-error, percent). Fires off the UI thread —
    /// the App marshals it to the toast.</summary>
    public event Action<UpdateStage, string, int>? StageChanged;

    /// <summary>The outcome of the most recent check (or its progress while one runs). Kept so a screen opened
    /// later — the settings window, minutes after the startup check failed — can still say what happened.</summary>
    public CheckStatus LastStatus { get; private set; } = new(CheckState.Idle, string.Empty);

    /// <summary>Raised whenever <see cref="LastStatus"/> changes. Fires off the UI thread.</summary>
    public event Action<CheckStatus>? StatusChanged;

    /// <summary>Raised for every failed check or download, periodic ones included. Fires off the UI thread.</summary>
    public event Action<UpdateFailure>? FailureOccurred;

    private int _checking;

    public UpdateService(bool prerelease)
    {
        try
        {
            _manager = new UpdateManager(new GithubSource(RepoUrl, null, prerelease));
        }
        catch
        {
            _manager = null; // not a Velopack install
        }
    }

    private void Publish(CheckStatus status)
    {
        LastStatus = status;
        StatusChanged?.Invoke(status);
    }

    /// <summary>Check + download the latest update; reports status. Applied on next launch.
    /// <para><paramref name="status"/> is the meter's own status line: it hears about a download and about a
    /// failure, never "you are up to date" (that would be noise on every start). The full outcome, that included,
    /// goes to <see cref="StatusChanged"/> for the settings screen, where the user asked.</para></summary>
    public async Task CheckAndDownloadAsync(Action<string>? status = null)
    {
        if (_manager is not { IsInstalled: true })
        {
            Publish(new CheckStatus(CheckState.NotInstalled,
                "설치해서 쓰는 실행본이 아니라 자동 업데이트를 쓸 수 없습니다. 최신 설치 파일을 직접 받아 주세요."));
            return;
        }

        // One check at a time: a second press of 업데이트 확인 while a download runs would start a second download
        // of the same package into the same folder.
        if (Interlocked.Exchange(ref _checking, 1) == 1)
        {
            return;
        }

        try
        {
            Publish(new CheckStatus(CheckState.Checking, "최신 버전을 확인하는 중…"));
            UpdateInfo? update = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update == null)
            {
                Publish(new CheckStatus(CheckState.UpToDate, "최신 버전을 쓰고 있습니다."));
                return;
            }

            string version = update.TargetFullRelease.Version.ToString();
            if (version == PendingVersion)
            {
                PublishReady(version); // 주기 확인이 이미 받아 둔 버전을 또 찾았다 — 다시 받지도 알리지도 않는다
                return;
            }

            status?.Invoke($"업데이트 다운로드 중… {version}");
            Publish(new CheckStatus(CheckState.Downloading, $"v{version} 내려받는 중… 0%"));
            StageChanged?.Invoke(UpdateStage.Downloading, version, 0);
            await _manager.DownloadUpdatesAsync(update, p =>
            {
                Publish(new CheckStatus(CheckState.Downloading, $"v{version} 내려받는 중… {p}%"));
                StageChanged?.Invoke(UpdateStage.Downloading, version, p);
            }).ConfigureAwait(false);
            status?.Invoke($"업데이트 준비됨 — 재시작 시 적용 ({version})");
            _pending = update;
            PublishReady(version);
            StageChanged?.Invoke(UpdateStage.Ready, version, 100);
        }
        catch (Exception ex)
        {
            // The raw exception text (usually English, often a bare status code) used to be all the user saw.
            // Say what happened and what to do instead; the raw line rides along as the detail for bug reports.
            UpdateFailure failure = UpdateFailureAdvice.Describe(ex);
            FailureOccurred?.Invoke(failure);
            if (PendingVersion is { } ready)
            {
                PublishReady(ready); // 받아 둔 버전은 그대로 쓸 수 있다 — 뒤따른 확인의 실패가 그것을 가리면 안 된다
                return;
            }

            status?.Invoke($"업데이트 실패 — {failure.Cause}");
            Publish(new CheckStatus(CheckState.Failed, failure.Summary, failure));
            StageChanged?.Invoke(UpdateStage.Failed, failure.Summary, 0);
        }
        finally
        {
            Interlocked.Exchange(ref _checking, 0);
        }
    }

    private void PublishReady(string version) => Publish(new CheckStatus(CheckState.Ready,
        $"v{version} 준비됨 — 미터 머리줄의 업데이트 버튼을 누르거나 다시 실행하면 적용됩니다."));

    private UpdateInfo? _pending;

    /// <summary>The downloaded version waiting for a restart, or null.</summary>
    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();

    /// <summary>Invoked synchronously immediately before the update is applied and the app restarts —
    /// e.g. to release the single-instance guard so the relaunched process never contends with this
    /// (exiting) one. Fired ONLY when a restart is actually proceeding, so it can safely tear down
    /// process-lifetime state.</summary>
    public Action? BeforeRestart { get; set; }

    /// <summary>Apply a downloaded update and restart (call from a user "지금 재시작" action).</summary>
    public void ApplyAndRestart()
    {
        if (_manager is { IsInstalled: true } && _pending != null)
        {
            BeforeRestart?.Invoke();
            _manager.ApplyUpdatesAndRestart(_pending);
        }
    }
}
