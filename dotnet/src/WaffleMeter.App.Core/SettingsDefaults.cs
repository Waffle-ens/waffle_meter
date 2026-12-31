using System.Globalization;
using WaffleMeter.Services;

namespace WaffleMeter.App.Core;

/// <summary>
/// 설정 키의 기본값에 대한 <b>하나뿐인 답</b>. 「기본값으로」가 무엇을 바꾸는지, 어떤 항목이 기본값과 다른지를
/// 전부 여기서 묻는다.
/// <para><see cref="MeterSettings"/> 가 소유한 키는 그 모델이 읽을 때 쓰는 값을 그대로 돌려준다
/// (<see cref="MeterSettings.DefaultOf"/>). 여기 적힌 것은 다른 클래스가 소유한 키뿐이다.</para>
/// <para><b>기본값으로 되돌리기 = 키 삭제.</b> 기본값을 써 넣으면 나중에 그 기본값이 바뀌었을 때 사용자의
/// 선택으로 둔갑한다(<see cref="SettingsBundleBuilder.BuildBackup"/> 의 '없었음' 과 같은 규칙).</para>
/// </summary>
public static class SettingsDefaults
{
    /// <summary>MeterSettings 밖에서 읽는 키의 기본값. 소유 클래스의 읽기 코드와 같은 값이어야 한다.</summary>
    private static readonly Dictionary<string, string> External = new(StringComparer.Ordinal)
    {
        ["skin"] = "dark",
        ["isAutoHide"] = "true",
        ["keepOverlayWhenMeterHidden"] = "false",
    };

    /// <summary>설정 창 아래 「화면 표시 초기화」가 되돌리는 키. 화면에 보이는 형식·크기·색만이고, 창을
    /// 띄우거나 기능을 켜고 끄는 항목은 넣지 않는다.</summary>
    public static readonly IReadOnlyList<string> DisplayResetKeys = new[]
    {
        "displayMode", "damageValueMode", "rowDpsMetric", "useCompactDps", "dpsDecimalPlaces",
        "pinOwnRowToTop", "showPartyDps", "contributionMode", "nameDisplay",
        "fontFamily", "rowHeight", "bossSlotScale", "meterScalePercent", "meterOpacity", "barStyle",
        "skin", "theme",
    };

    /// <summary>줄 단위로 되돌리지 않는 키. 사용자가 하나씩 만든 목록은 한 번에 지우면 되살릴 수 없고, 단축키는 창을
    /// 닫을 때 확정되는 데다 칸마다 지우기 버튼이 따로 있다.</summary>
    private static readonly HashSet<string> NotResettable = new(StringComparer.Ordinal)
    {
        "buffUi.hidden", "buffUi.voice", "buffUi.pinned", "buffUi.presets", "buffUi.observed",
        "cooldownUi.hidden", "cooldownUi.order", "cooldownUi.presets", "joinSkills.hidden",
        "alarms.custom", "alarms.fieldBossDisabled",
        "hotkey", "hideHotkey", "clickThroughHotkey", "dummyToggleHotkey", "dummyResetHotkey", "splitUiHotkey",
        "aetherListHotkey", "currencyTabHotkey", "memoShowHotkey", "memoLockHotkey", "overlayLayoutHotkey",
    };

    public static bool CanReset(string key) => !NotResettable.Contains(key);

    /// <summary>저장 표기의 기본값. 정해진 기본값이 없는 키(테마 JSON 등)는 null.</summary>
    public static string? For(MeterSettings settings, string key) =>
        settings.DefaultOf(key) ?? External.GetValueOrDefault(key);

    /// <summary>저장된 값이 기본값과 다른가. 한 번도 쓰인 적 없는 키는 언제나 기본값이다.</summary>
    public static bool IsModified(PropertyHandler props, MeterSettings settings, string key)
    {
        string? stored = props.GetProperty(key);
        if (stored is null)
        {
            return false;
        }

        if (key == "theme")
        {
            return !MeterColorTheme.IsDefaultPalette(stored);
        }

        string? fallback = For(settings, key);
        if (fallback is null)
        {
            return stored.Length > 0;
        }

        // "0.40" 과 "0.4" 는 같은 값이다.
        return double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
            && double.TryParse(fallback, NumberStyles.Float, CultureInfo.InvariantCulture, out double b)
                ? !a.Equals(b)
                : !string.Equals(stored, fallback, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>주어진 키 가운데 기본값과 다른 것만, 주어진 순서대로.</summary>
    public static IReadOnlyList<string> Modified(PropertyHandler props, MeterSettings settings, IEnumerable<string> keys) =>
        keys.Where(k => IsModified(props, settings, k)).ToArray();
}
