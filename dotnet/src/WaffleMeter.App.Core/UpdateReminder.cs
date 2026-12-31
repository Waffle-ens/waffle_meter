namespace WaffleMeter.App.Core;

/// <summary>
/// 실행 중 업데이트 확인 주기와, 준비된 업데이트를 언제 알릴지. 시계와 전투 여부는 밖에서 받는다.
/// <para>전투 중에는 확인(내려받기 포함)도 알림도 하지 않는다 — 전투가 끝난 뒤 다음 틱에서 이어진다.</para>
/// </summary>
public sealed class UpdateReminder
{
    public const long IntervalMs = 60 * 60_000;

    private long _checkedAtMs;
    private string? _ready;
    private string? _announced;

    /// <summary>확인을 시작했다(기동 시·설정 버튼·주기 확인 모두).</summary>
    public void OnCheckStarted(long nowMs) => _checkedAtMs = nowMs;

    public bool IsCheckDue(long nowMs, bool inCombat) => !inCombat && nowMs - _checkedAtMs >= IntervalMs;

    /// <summary>이 버전을 내려받아 적용할 준비가 됐다.</summary>
    public void OnReady(string version) => _ready = version;

    /// <summary>지금 알림을 띄울 버전. 버전마다 이번 실행에서 한 번뿐이다 — 「나중에」든 ✕ 든 닫으면 다시 안 뜬다
    /// (헤더의 업데이트 버튼은 그대로 남는다).</summary>
    public string? TakeAnnouncement(bool inCombat)
    {
        if (inCombat || _ready is null || _ready == _announced)
        {
            return null;
        }

        _announced = _ready;
        return _ready;
    }
}
