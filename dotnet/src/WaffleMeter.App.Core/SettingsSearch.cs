using System.Text;

namespace WaffleMeter.App.Core;

/// <summary>설정 검색의 한 항목. 제목·설명은 설정 창에 실제로 적힌 글을 그대로 받는다.</summary>
/// <param name="Keys">이 줄이 바꾸는 설정 키(없을 수 있다 — 버튼만 있는 줄). 동의어를 찾는 데 쓴다.</param>
public sealed record SettingsSearchEntry(string Tab, string TabLabel, string Section, string Title, string Description, IReadOnlyList<string> Keys);

/// <summary>
/// 설정 찾기. 낱말을 띄어 쓰면 전부 들어 있는 것만 고른다. 초성(ㅌㅁㄷ)과, 한글을 치는 도중의 글자(투ㅁ, 투며)도 맞는다.
/// </summary>
public static class SettingsSearch
{
    /// <summary>화면 글에는 없지만 사람들이 그렇게 부르는 말. 줄이 바꾸는 설정 키로 붙인다.</summary>
    public static readonly IReadOnlyDictionary<string, string> Synonyms = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["meterOpacity"] = "반투명 배경 진하기 흐리게",
        ["meterScalePercent"] = "크기 확대 축소 비율 사이즈",
        ["rowHeight"] = "줄 간격 크기 두께",
        ["fontFamily"] = "폰트 글씨체 서체",
        ["skin"] = "테마 다크 라이트 어둡게 밝게 디자인",
        ["theme"] = "색 바꾸기 게이지 색 컬러",
        ["nameDisplay"] = "닉네임 이름 가리기 숨기기 익명 마스킹",
        ["useCompactDps"] = "숫자 단위 만 억 줄이기",
        ["damageValueMode"] = "누적 총 피해 데미지 딜",
        ["rowDpsMetric"] = "rdps ndps 버프 기여 시너지",
        ["contributionMode"] = "퍼센트 지분 비율",
        ["meterLayout"] = "모양 타입 디자인",
        ["barStyle"] = "막대 바 모양",
        ["bossEnrageForecast"] = "버서크 광폭 남은 시간",
        ["showLatencyIndicator"] = "핑 ping 지연 렉",
        ["showAetherStatus"] = "오드 에너지 행동력",
        ["tier.effects"] = "등급 랭크 순위 챌린저",
        ["isMinimal"] = "미니 작게 간단히 최소",
        ["refreshIntervalMs"] = "새로고침 업데이트 속도 프레임",
        ["lowSpecMode"] = "렉 최적화 성능 cpu 프레임 버벅임",
        ["meterMotion"] = "애니메이션 효과 부드럽게",
        ["isAutoHide"] = "자동 숨김 사라짐 게임 창",
        ["combatOnly"] = "자동 숨김 평소 숨기기",
        ["taskbarMode"] = "알트탭 디스코드 방송 화면 공유 녹화 obs",
        ["idleDim"] = "흐리게 반투명",
        ["snapToEdges"] = "자석 스냅 모서리",
        ["multiMonitorMode"] = "듀얼 두 번째 화면",
        ["closeAction"] = "트레이 최소화 종료 엑스",
        ["showJoinPanel"] = "파티 지원자 신청자",
        ["buffUi.show"] = "도핑 시간 아이콘",
        ["cooldownUi.show"] = "재사용 대기시간 쿨",
        ["memo.show"] = "노트 스티커 공략 적기",
        ["assist.attackDirection"] = "후방 전방 백어택 등",
        ["alarms.soundEnabled"] = "효과음 음소거 볼륨 무음",
        ["alarms.ttsEnabled"] = "tts 목소리 읽어주기 음소거",
        ["alarms.fieldBossEnabled"] = "필보 젠 시간",
        ["alarms.groggyEnabled"] = "무력화 기절",
        ["alarms.custom"] = "타이머 예약 시간",
        ["schedule.show"] = "남은 시간 다음 이벤트 시계 카운트다운 오버레이",
        ["showPreCombatRoster"] = "파티원 미리 보기 명단",
        ["dummy.testMode"] = "샌드백 연습 dps 측정",
        [BattleHistoryRetention.Key] = "히스토리 저장 최대 지난 전투 삭제",
        ["replay.recordMovement"] = "다시 보기 녹화 이동",
        ["hotkey"] = "핫키 키보드 리셋 단축",
        ["hideHotkey"] = "핫키 키보드 숨기기 단축",
        ["clickThroughHotkey"] = "핫키 마우스 통과 고정 단축",
        ["captureBackend"] = "npcap windivert 패킷 인식 안됨",
        ["vrrCompatMode"] = "프리싱크 지싱크 깜빡임 화면 깜박",
    };

    private const string Initials = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";

    public static IReadOnlyList<SettingsSearchEntry> Find(IEnumerable<SettingsSearchEntry> entries, string? query, int limit = 30)
    {
        string[] terms = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Fold).Where(t => t.Length > 0).ToArray();
        if (terms.Length == 0)
        {
            return [];
        }

        return entries
            .Select(e => (Entry: e, Score: Score(e, terms)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score) // 안정 정렬 — 점수가 같으면 화면 순서
            .Take(limit)
            .Select(x => x.Entry)
            .ToArray();
    }

    private static int Score(SettingsSearchEntry e, string[] terms)
    {
        string title = Fold(e.Title), place = Fold(e.TabLabel + e.Section), description = Fold(e.Description);
        // 동의어는 낱말마다 따로 본다. 이어 붙이면 낱말 경계에 걸친 엉뚱한 초성이 맞는다.
        string[] synonyms = e.Keys.SelectMany(k => Synonyms.GetValueOrDefault(k, string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)).Select(Fold).ToArray();
        int total = 0;
        foreach (string term in terms)
        {
            // 자음 하나는 설명 글 어디에나 있다. 초성만 친 말은 제목·위치·동의어에서만 찾는다.
            bool initialsOnly = term.All(c => Initials.Contains(c, StringComparison.Ordinal));
            int at = IndexOf(title, term);
            int score = at == 0 ? 100
                : at > 0 ? 80
                : synonyms.Any(s => IndexOf(s, term) == 0) ? 60
                : IndexOf(place, term) >= 0 ? 40
                : !initialsOnly && IndexOf(description, term) >= 0 ? 20
                : 0;
            if (score == 0)
            {
                return 0;
            }

            total += score;
        }

        return total;
    }

    /// <summary>띄어쓰기와 기호를 빼고 소문자로 — "Alt+Tab", "alt tab", "alttab" 이 같은 말이 된다.</summary>
    private static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c) || c == '%')
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString();
    }

    private static int IndexOf(string text, string term)
    {
        for (int i = 0; i + term.Length <= text.Length; i++)
        {
            int k = 0;
            while (k < term.Length && Same(text[i + k], term[k], last: k == term.Length - 1))
            {
                k++;
            }

            if (k == term.Length)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Same(char actual, char typed, bool last)
    {
        if (actual == typed)
        {
            return true;
        }

        if (actual is < '가' or > '힣')
        {
            return false;
        }

        int syllable = actual - '가';
        if (Initials.IndexOf(typed) is >= 0 and int initial)
        {
            return syllable / 588 == initial;
        }

        // 치는 중인 마지막 글자는 받침이 아직 없다: "투며" 는 "투명" 이 되는 길이다.
        return last && typed is >= '가' and <= '힣' && (typed - '가') % 28 == 0 && syllable / 28 == (typed - '가') / 28;
    }
}
