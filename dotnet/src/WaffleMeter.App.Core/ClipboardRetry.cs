using System.Runtime.InteropServices;

namespace WaffleMeter.App.Core;

/// <summary>
/// 클립보드 쓰기 재시도. 클립보드는 시스템 전역 자원이라 다른 프로세스(클립보드 기록·원격 데스크톱·메신저)가
/// 잠깐 열고 있으면 <c>OpenClipboard</c> 가 실패하고 WPF 는 그걸 <see cref="COMException"/>
/// (CLIPBRD_E_CANT_OPEN)으로 던진다. 한 번 실패로 끝내면 사용자는 "복사 버튼이 가끔 안 먹는다"만 겪는다.
/// <para>3회 · 85ms 간격: 잠금은 보통 수십 ms 안에 풀린다. 그 이상 기다리면 버튼을 누른 뒤 반응이 굼떠 보이고,
/// 그래도 안 되면 실패를 알리는 쪽이 낫다. 지연은 <c>await</c> 라 UI 스레드를 막지 않는다.</para>
/// <para>WPF(App.Wpf)에는 테스트 프로젝트가 없어서 재시도 규칙만 여기 떼어 두고 테스트로 고정한다.</para>
/// </summary>
public static class ClipboardRetry
{
    public const int DefaultAttempts = 3;
    public const int DefaultDelayMs = 85;

    /// <summary><paramref name="write"/> 를 최대 <paramref name="attempts"/>번 시도한다. 성공하면 true.
    /// 클립보드 잠금(<see cref="ExternalException"/> 계열 — COMException 포함) 외의 예외는 재시도해도 소용없으니 그대로 던진다.</summary>
    public static async Task<bool> TryWriteAsync(
        Action write, int attempts = DefaultAttempts, int delayMs = DefaultDelayMs, Func<int, Task>? delay = null)
    {
        delay ??= Task.Delay;
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                write();
                return true;
            }
            catch (ExternalException) when (attempt < attempts)
            {
                await delay(delayMs).ConfigureAwait(true);
            }
            catch (ExternalException)
            {
                return false;
            }
        }

        return false;
    }
}
