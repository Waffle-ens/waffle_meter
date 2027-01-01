namespace WaffleMeter.App.Core;

/// <summary>설정 창의 쪽 하나. <paramref name="Key"/> 는 마지막에 보던 쪽으로 저장되는 이름이라 함부로 바꾸지 않는다.</summary>
public sealed record SettingsPage(string Key, string Group, string Title, string Description);

/// <summary>설정 창의 쪽 목록. 왼쪽 탐색과 쪽 머리, 설정 찾기의 "쪽 › 구역" 이 모두 여기서 나온다. 내용 패널은 XAML 에 있고
/// 창이 만들어질 때 이 목록과 맞는지 검사한다.</summary>
public static class SettingsPages
{
    public const string Meter = "미터";
    public const string Overlay = "오버레이";
    public const string Alert = "알림 · 전투";
    public const string Me = "내 정보";
    public const string App = "프로그램";

    public static readonly IReadOnlyList<SettingsPage> All =
    [
        new("display", Meter, "표시 내용", "미터에 어떤 수치와 정보를 보여 줄지 정합니다."),
        new("look", Meter, "모양 · 크기", "레이아웃과 크기, 글꼴을 고릅니다."),
        new("theme", Meter, "색상 · 스킨", "스킨과 게이지 색, 닉네임 스킨을 정합니다."),
        new("window", Meter, "창 동작", "미터가 언제 보이고 어떻게 움직이는지 정합니다."),
        new("buffs", Overlay, "버프", "버프 오버레이의 모양과 음성, 직업별 표시를 정합니다."),
        new("cooldown", Overlay, "스킬 쿨타임", "쿨타임 오버레이의 모양과 표시할 스킬을 정합니다."),
        new("memo", Overlay, "메모", "게임 위에 띄우는 메모와 신청자 메모를 관리합니다."),
        new("assist", Overlay, "전투 보조", "무적 화면 효과와 공격 방향 알림을 정합니다."),
        new("alarms", Alert, "알림", "소리와 음성, 일정 알림을 정합니다."),
        new("battle", Alert, "전투 집계", "집계 범위와 허수아비 측정, 리플레이를 정합니다."),
        new("hotkeys", Alert, "단축키", "게임 중에 쓰는 단축키를 정합니다. 창을 닫을 때 적용됩니다."),
        new("stats", Me, "내 캐릭터 · 통계", "통계 업로드 동의와 캐릭터 공개, 전투 기록을 관리합니다."),
        new("mystats", Me, "내 스탯", "읽어 온 스탯을 확인하고 계산기로 넘깁니다."),
        new("system", App, "성능 · 호환", "CPU 부담과 캡처 · 렌더링 방식을 정합니다."),
        new("gameopt", App, "게임 최적화", "Engine.ini 를 조정해 게임 렉을 줄입니다."),
        new("advanced", App, "백업 · 진단", "설정을 옮기고, 문제가 있을 때 진단 정보를 냅니다."),
        new("about", App, "업데이트 · 정보", "버전과 업데이트, 커뮤니티 링크입니다."),
    ];

    /// <summary>저장된 쪽 이름으로 찾는다. 없어진 이름이거나 저장된 적이 없으면 첫 쪽이다.</summary>
    public static SettingsPage Find(string? key) => All.FirstOrDefault(p => p.Key == key) ?? All[0];
}
