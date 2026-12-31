namespace WaffleMeter.App.Core;

/// <summary>캡처 헬퍼가 지금 어디까지 왔나.</summary>
public enum CaptureStage
{
    /// <summary>헬퍼를 띄우거나 연결하는 중(UAC 창이 떠 있을 수 있다).</summary>
    Starting = 0,
    Running,
    Failed,
}

/// <summary>사용자에게 알릴 만한 캡처 상태.</summary>
public enum CaptureGuideKind
{
    None = 0,

    /// <summary>헬퍼가 못 떴거나 드라이버를 못 열었다. 원인 문장은 앱이 이미 갖고 있다.</summary>
    HelperFailed,

    /// <summary>헬퍼는 돌고 있는데 통신이 한 조각도 안 들어온다.</summary>
    NoTraffic,

    /// <summary>다른 통신은 들어오는데 게임 통신이 없다.</summary>
    NoGameTraffic,

    /// <summary>게임 통신은 오는데 내 캐릭터를 아직 모른다.</summary>
    NotRecognized,
}

/// <param name="GameRunning">게임 프로세스가 떠 있나.</param>
/// <param name="Segments">헬퍼가 지금까지 넘긴 통신 조각 수(게임이 아닌 것 포함).</param>
/// <param name="LastGamePacketAtMs">게임 통신으로 확인된 연결에서 마지막으로 받은 시각. 0 = 없음.</param>
/// <param name="Recognized">내 캐릭터를 인식했나.</param>
/// <param name="AtCharacterSelect">캐릭터 선택 목록을 받았고 아직 아무 캐릭터로도 접속하지 않았나.</param>
public readonly record struct CaptureGuideInput(
    bool GameRunning,
    CaptureStage Stage,
    long Segments,
    long LastGamePacketAtMs,
    bool Recognized,
    bool AtCharacterSelect,
    long NowMs);

/// <summary>
/// "미터에 아무것도 안 뜬다"를 두 갈래로 가른다 — 게임 통신이 아예 안 들어오는 경우와, 들어오는데 내 캐릭터를
/// 모르는 경우. 둘은 할 일이 다르다(앞은 보안 프로그램·VPN·캡처 방식, 뒤는 지역 이동). 몇 초마다 한 번 부른다.
///
/// <para><b>무수신은 "이번 게임 실행에서 한 번도 못 받았다"이다.</b> 받다가 끊긴 것은 여기서 말하지 않는다 —
/// 서버 이동·로그아웃·점검이 전부 그 모양이고, 그때 캡처를 의심하게 만들면 오진이다.</para>
///
/// <para><b>캐릭터 선택 화면.</b> 고르기 전에는 모르는 게 정상이다. 선택 목록을 받아 두고 기다리는 동안은
/// <see cref="CharacterSelectMs"/> 까지 참는다. 목록을 못 본 경우(미터를 나중에 켠 경우)가 곧 이 안내가 필요한
/// 경우라 짧은 <see cref="UnrecognizedMs"/> 를 쓴다.</para>
/// </summary>
public sealed class CaptureGuidance
{
    public const long NoPacketMs = 30_000;
    public const long UnrecognizedMs = 20_000;
    public const long CharacterSelectMs = 180_000;

    /// <summary>마지막 게임 통신이 이보다 오래됐으면 "받는 중"이 아니다. 캐릭터 선택 화면은 조용할 수 있어 넉넉히 둔다.</summary>
    public const long ReceivingMs = 30_000;

    private long _waitingSince;
    private long _segmentsAtStart;
    private long _gameSince;
    private long _unrecognizedSince;

    /// <summary>게임 통신을 받고 있나 — 미터의 대기 문구를 가르는 값.</summary>
    public bool Receiving { get; private set; }

    public CaptureGuideKind Evaluate(in CaptureGuideInput s)
    {
        Receiving = s.LastGamePacketAtMs > 0 && s.NowMs - s.LastGamePacketAtMs < ReceivingMs;

        if (!s.GameRunning)
        {
            _gameSince = 0;
            _waitingSince = 0;
            _unrecognizedSince = 0;
            return CaptureGuideKind.None;
        }

        if (_gameSince == 0)
        {
            _gameSince = s.NowMs;
        }

        if (Receiving)
        {
            _waitingSince = 0;
            if (s.Recognized)
            {
                _unrecognizedSince = 0;
                return CaptureGuideKind.None;
            }

            if (_unrecognizedSince == 0)
            {
                _unrecognizedSince = s.NowMs;
            }

            long limit = s.AtCharacterSelect ? CharacterSelectMs : UnrecognizedMs;
            return s.NowMs - _unrecognizedSince >= limit ? CaptureGuideKind.NotRecognized : CaptureGuideKind.None;
        }

        _unrecognizedSince = 0;
        if (s.LastGamePacketAtMs >= _gameSince)
        {
            return CaptureGuideKind.None; // 이번 실행에서 받은 적이 있다 — 끊긴 것이지 막힌 것이 아니다
        }

        if (s.Stage != CaptureStage.Running)
        {
            _waitingSince = 0;
            return s.Stage == CaptureStage.Failed ? CaptureGuideKind.HelperFailed : CaptureGuideKind.None;
        }

        if (_waitingSince == 0)
        {
            _waitingSince = s.NowMs;
            _segmentsAtStart = s.Segments;
        }

        if (s.NowMs - _waitingSince < NoPacketMs)
        {
            return CaptureGuideKind.None;
        }

        return s.Segments > _segmentsAtStart ? CaptureGuideKind.NoGameTraffic : CaptureGuideKind.NoTraffic;
    }
}

/// <summary>안내 카드의 문구.</summary>
public readonly record struct CaptureGuideText(string Title, string Body)
{
    /// <param name="backend">지금 쓰는 캡처 방식("windivert"/"npcap") — 바꿔 볼 상대편을 말해 주려고 받는다.</param>
    /// <param name="failure">헬퍼가 실패했을 때 앱이 이미 만들어 둔 원인 문장.</param>
    public static CaptureGuideText For(CaptureGuideKind kind, string backend, string? failure = null)
    {
        string other = backend == "npcap" ? "WinDivert로" : "Npcap으로";
        return kind switch
        {
            CaptureGuideKind.HelperFailed => new("캡처를 시작하지 못했습니다",
                string.IsNullOrWhiteSpace(failure) ? "앱을 다시 시작해 주세요." : failure),
            CaptureGuideKind.NoTraffic => new("들어오는 통신이 없습니다",
                "캐릭터로 접속했는데도 이 안내가 남아 있으면, 보안 프로그램이 캡처를 막고 있는지 확인해 주세요. "
                + $"그래도 같으면 설정 › 고급 · 진단에서 캡처 방식을 {other} 바꿔 보세요."),
            CaptureGuideKind.NoGameTraffic => new("게임 통신을 찾지 못했습니다",
                "캐릭터로 접속했는데도 이 안내가 남아 있으면, VPN이나 게임 가속기를 끄고 다시 접속해 주세요. "
                + $"그래도 같으면 설정 › 고급 · 진단에서 캡처 방식을 {other} 바꿔 보세요."),
            CaptureGuideKind.NotRecognized => new("아직 내 캐릭터를 모릅니다",
                "게임 중에 미터를 켜면 이럴 수 있습니다. 지역을 이동하거나 부활하면 인식합니다."),
            _ => default,
        };
    }
}
