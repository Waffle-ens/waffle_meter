using System.Globalization;
using WaffleMeter.Services;

namespace WaffleMeter.App.Core;

/// <summary>
/// 설정 창에서 마지막에 보던 자리 — 탭 하나와 탭별 스크롤 위치. 이 PC 의 창 상태라 공유 코드에는 안 실린다.
/// <para>탭 이름이 바뀌었거나 값이 깨졌어도 창은 열려야 하므로 읽기는 절대 던지지 않는다. 모르는 탭은 그대로
/// 돌려주고, 받아들일지는 설정 창이 정한다.</para>
/// </summary>
public sealed class SettingsViewState
{
    private const string TabKey = "settingsTab";
    private const string ScrollKey = "settingsScroll";

    private readonly Dictionary<string, double> _offsets = new(StringComparer.Ordinal);

    public string? Tab { get; set; }

    /// <summary>그 탭에서 마지막에 보던 위치. 본 적 없는 탭은 맨 위(0).</summary>
    public double OffsetOf(string tab) => _offsets.GetValueOrDefault(tab);

    public void SetOffset(string tab, double offset)
    {
        if (!double.IsFinite(offset) || offset < 1)
        {
            _offsets.Remove(tab);
            return;
        }

        _offsets[tab] = Math.Round(offset);
    }

    public static SettingsViewState Load(PropertyHandler props)
    {
        var state = new SettingsViewState { Tab = props.GetProperty(TabKey) };
        foreach (string part in (props.GetProperty(ScrollKey) ?? string.Empty)
                     .Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] pair = part.Split('=');
            if (pair.Length == 2 && pair[0].Length > 0
                && double.TryParse(pair[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double offset))
            {
                state.SetOffset(pair[0], offset);
            }
        }

        return state;
    }

    public void Save(PropertyHandler props) => props.RunBatched(() =>
    {
        props.SetProperty(TabKey, Tab ?? string.Empty);
        props.SetProperty(ScrollKey, string.Join(';', _offsets
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key + "=" + kv.Value.ToString("0", CultureInfo.InvariantCulture))));
    });
}
