namespace WaffleMeter.App.Core;

/// <summary>
/// 「전투 중에만 표시」의 판정 — 지금 미터가 떠 있어도 되는가. 게임 포그라운드와 사용자의 직접 숨김은 모른다.
/// 그 둘은 컨트롤러가 이 답과 <b>AND</b> 로 묶는다. 특히 사용자가 트레이로 내려 둔 미터는 이 판정이 뭐라고
/// 하든 뜨지 않는다.
/// </summary>
public sealed class CombatVisibilityGate(long nowMs)
{
    /// <summary>마지막 타격 뒤 이만큼까지는 아직 전투 중으로 본다(미터의 '전투 중' 표시와 같은 값).</summary>
    public const long ActivityMs = 1500;

    public const int DelayDefaultSec = 10, DelayMinSec = 3, DelayMaxSec = 60;

    private long _lastActivity;
    private long _countFrom = nowMs; // 전투 말고 '이때부터 다시 센다'가 된 마지막 시점
    private long _pinnedAt;          // 사용자가 직접 띄운 시각. 0 = 아님
    private bool _wasEnabled;
    private string? _character;      // 마지막으로 인식한 본인
    private int _server;
    private long _lobbyHandled;      // 이 시각의 캐릭터 선택까지는 접속을 알렸다

    /// <summary>라이브 전투의 마지막 타격 시각을 알린다. 같은 값이 반복해서 와도 된다.
    /// <para>사용자가 직접 띄워 둔 상태는 <b>그 뒤의</b> 전투가 시작되면 끝난다 — 다시 평소 규칙을 따른다.</para></summary>
    public void OnCombatActivity(long activityMs)
    {
        if (activityMs <= _lastActivity)
        {
            return;
        }

        _lastActivity = activityMs;
        if (activityMs > _pinnedAt)
        {
            _pinnedAt = 0;
        }
    }

    /// <summary>사용자가 단축키·트레이로 직접 띄웠다. 다음 전투가 끝날 때까지 자동으로 숨기지 않는다.</summary>
    public void OnShownByUser(long nowMs) => _pinnedAt = Math.Max(nowMs, 1);

    /// <summary>지금 인식된 본인을 알린다. 접속이나 캐릭터 변경이면 그때부터 지연을 새로 센다 — 제대로 인식됐는지 볼 수
    /// 있게. 같은 값이 반복해서 와도 된다.
    /// <para>맵을 옮길 때도 본인은 새로 등록되므로 <paramref name="identityAtMs"/> 만으로는 접속을 못 가린다. 이름·서버가
    /// 바뀌었거나, 캐릭터 선택 목록을 거쳐 들어왔을 때(같은 캐릭터로 다시 접속)만 접속으로 본다.</para></summary>
    /// <param name="server">모르면 0 이하. 모르는 값과는 비교하지 않는다.</param>
    /// <param name="identityAtMs">본인을 마지막으로 등록한 시각.</param>
    /// <param name="lobbyAtMs">캐릭터 선택 목록을 마지막으로 받은 시각. 0 = 없음.</param>
    public void OnCharacter(string? nickname, int server, long identityAtMs, long lobbyAtMs, long nowMs)
    {
        if (string.IsNullOrWhiteSpace(nickname))
        {
            return;
        }

        bool changed = nickname != _character || (server > 0 && _server > 0 && server != _server);
        bool entered = lobbyAtMs > _lobbyHandled && identityAtMs >= lobbyAtMs;
        if (entered)
        {
            _lobbyHandled = lobbyAtMs;
        }

        _server = server > 0 || nickname != _character ? server : _server;
        _character = nickname;
        if (changed || entered)
        {
            _countFrom = nowMs;
        }
    }

    /// <param name="hold">지금은 숨기면 안 되는 이유가 있다(설정 창을 열어 둠, 지난 전투를 보는 중, 커서가 미터
    /// 위). 풀린 순간부터 지연을 새로 센다 — 창을 닫자마자 미터가 사라지지 않게.</param>
    public bool ShouldShow(bool enabled, int delaySec, bool hold, long nowMs)
    {
        if (!enabled)
        {
            _wasEnabled = false;
            return true;
        }

        if (!_wasEnabled || hold)
        {
            _wasEnabled = true;
            _countFrom = nowMs;
        }

        return _pinnedAt != 0
               || nowMs - Math.Max(_lastActivity + ActivityMs, _countFrom) < ClampDelay(delaySec) * 1000L;
    }

    public static int ClampDelay(int seconds) => Math.Clamp(seconds, DelayMinSec, DelayMaxSec);
}
