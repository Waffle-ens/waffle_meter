using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// Explicit entry point so Velopack's install/update/uninstall hooks run at the very start of the
/// process — before WPF's <see cref="System.Windows.Application"/> is even constructed. Velopack warns
/// when <c>VelopackApp.Run()</c> is not in a real Main(); for hook invocations (e.g. --veloapp-install)
/// it handles the hook and exits, so no WPF startup happens at all on those runs.
/// </summary>
public static class Program
{
    // Per-session single-instance guard, held for the whole process lifetime (static so the GC can't
    // finalize it out from under us). Names are per-logon-session (Local\) — one instance per interactive
    // user, matching the per-user (LocalAppData) install.
    private static Mutex? _singleInstance;
    private const string MutexName = @"Local\waffle_meter_singleinstance";
    internal const string ShowEventName = @"Local\waffle_meter_show";

    [STAThread]
    public static void Main(string[] args)
    {
        // A crash BEFORE the WPF App is constructed — a Velopack hook run (--veloapp-install, which the user
        // sees as "설치가 부분적으로 성공했습니다"), the single-instance guard, the App ctor, or InitializeComponent
        // — happens before App's DispatcherUnhandledException/AppDomain handlers exist, so it would otherwise
        // vanish with no trace. Trap it here and write a startup-crash log so the failure is diagnosable.
        try
        {
            RunApp(args);
        }
        catch (Exception ex)
        {
            string? logPath = TryLogStartupCrash(ex);
            // Velopack 훅 실행(--veloapp-install 등)은 설치 프로그램이 끝나기를 기다린다 — 거기서 창을 띄우면 설치가 멈춘다.
            if (StartupStage is { } stage && !args.Any(a => a.StartsWith("--velo", StringComparison.OrdinalIgnoreCase)))
            {
                ShowStartupFailure(stage, ex, logPath);
            }

            throw; // preserve the non-zero exit so Velopack/Windows still know the launch failed
        }
    }

    /// <summary>기동이 어디까지 왔나 — 실패 대화상자에 적는다. 기동이 끝나면 null.</summary>
    internal static string? StartupStage { get; set; } = "설치 확인";

    /// <summary>시작 실패를 알린다. 「예」를 누르면 같은 내용과 예외 전문을 클립보드에 넣는다(보내지는 않는다).</summary>
    internal static void ShowStartupFailure(string stage, Exception ex, string? logPath)
    {
        try
        {
            string text = StartupFailure.Describe(stage, ex, logPath);
            if (System.Windows.MessageBox.Show(text + "\n\n제보에 붙여 넣을 수 있게 오류 내용을 복사할까요?", "와플 미터",
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Error) == System.Windows.MessageBoxResult.Yes)
            {
                string version = WaffleMeter.Services.VersionConfig.Resolve().Version;
                System.Windows.Clipboard.SetText(DiagnosticReport.MaskUserPath(
                    $"v{version}\n{text}\n\n{ex}", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            }
        }
        catch
        {
            // 알리는 일이 실패해도 원래 예외가 결과를 정한다
        }
    }

    private static void RunApp(string[] args)
    {
        // MUST be first. Handles Velopack lifecycle hooks and exits for those runs. On the first launch after
        // install, supersede the legacy Kotlin jpackage MSI (OFF the UI thread — a stuck msiexec /x blocks up
        // to 60s and the first window must not wait on it); on uninstall, remove the capture-helper task.
        VelopackApp.Build()
            .OnFirstRun(_ => Task.Run(LegacyMsiCleanup.Run))
            .OnBeforeUninstallFastCallback(_ => CaptureHostLauncher.RemoveScheduledTask())
            .Run();

        // Single-instance guard. A SECOND launch (e.g. the user relaunches from the shortcut while the
        // first instance is hidden in the tray) must NOT spawn a competing UI: that second UI's capture
        // client would see the pipe NAME already present, skip launching a fresh helper, and then block on
        // the busy single-instance helper pipe for the full connect timeout before failing with "could not
        // connect to the capture helper pipe". Instead, signal the running instance to surface (un-hide from
        // tray) and exit. Velopack's ApplyUpdatesAndRestart waits for the old process to fully exit before
        // relaunching, so the mutex is free on an update-restart — this never interferes with updates.
        StartupStage = "중복 실행 확인";
        bool isFirstInstance;
        try
        {
            _singleInstance = new Mutex(initiallyOwned: true, MutexName, out isFirstInstance);
        }
        catch
        {
            // A kernel-object name/type collision or an access error must not crash startup before any
            // window exists. Treat an unusable guard as "proceed as the first instance": the worst case is
            // the pre-guard behavior (a possible second UI), never a hard crash with no UI at all.
            _singleInstance = null;
            isFirstInstance = true;
        }

        if (!isFirstInstance)
        {
            SignalExistingInstance();
            return;
        }

        StartupStage = "앱 준비";
        var app = new App
        {
            // Created by the FIRST instance; later launches open this by name and Set() it to ask us back.
            SingleInstanceShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName),
        };
        app.InitializeComponent();
        app.Run();

        GC.KeepAlive(_singleInstance);
    }

    /// <summary>Last-resort crash log for failures that happen before the WPF App (and its exception handlers)
    /// exist — the Velopack install hook, the App ctor, InitializeComponent. Written to BOTH the install dir
    /// (next to crash.log) and %LOCALAPPDATA% root, so it survives even if one path is read-only. Best-effort.</summary>
    /// <returns>The first file actually written, or null.</returns>
    private static string? TryLogStartupCrash(Exception ex)
    {
        string? written = null;
        string stamp = $"{DateTime.Now:o}\n{ex}\n\n";
        foreach (string dir in new[]
                 {
                     AppContext.BaseDirectory,
                     Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? string.Empty,
                 })
        {
            if (string.IsNullOrEmpty(dir))
            {
                continue;
            }

            try
            {
                string path = Path.Combine(dir, "waffle_meter-startup-crash.log");
                File.AppendAllText(path, stamp);
                written ??= path;
            }
            catch
            {
                // best effort — try the next location
            }
        }

        return written;
    }

    /// <summary>Release the single-instance guard deterministically before an update-restart hands off to
    /// Velopack. Velopack relaunches the new version after a bounded wait even if this process is slow to
    /// exit; freeing the mutex first guarantees the relaunched instance acquires it as "first" instead of
    /// racing this (still-exiting) process's handle. Invoked on the UI thread, which owns the mutex.</summary>
    internal static void ReleaseSingleInstance()
    {
        if (_singleInstance is null)
        {
            return;
        }

        try { _singleInstance.ReleaseMutex(); }
        catch { /* not owned by this thread / already released — fall through to dispose */ }
        try { _singleInstance.Dispose(); } // closing our only handle destroys the object → next launch is "first"
        catch { /* best effort */ }
        _singleInstance = null;
    }

    /// <summary>Best-effort: tell the already-running instance to surface. Even if signaling fails, the
    /// important part is that this second instance exits instead of spawning a colliding UI.</summary>
    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out EventWaitHandle? show))
            {
                show.Set();
                show.Dispose();
            }
        }
        catch
        {
            // best effort
        }
    }
}
