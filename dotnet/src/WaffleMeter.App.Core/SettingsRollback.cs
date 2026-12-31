using WaffleMeter.Services;

namespace WaffleMeter.App.Core;

/// <summary>
/// 설정 창을 연 순간의 기준선. 「되돌리고 닫기」가 이 상태로 돌아간다.
/// <para><b>왜 파일 값 전체인가.</b> 설정은 바꾸는 즉시 저장되므로, 기준선에서 빠진 항목은 '취소가 안 됨'이 아니라
/// <b>이미 저장됐고 되돌릴 수 없음</b>이 된다. 예전에는 되돌릴 항목을 손으로 나열했고 새 설정이 생길 때마다 하나씩
/// 빠졌다. 카탈로그(<see cref="SettingsKeyCatalog"/>)는 새 키가 들어오지 않으면 테스트가 깨지므로 거기서 목록을
/// 가져온다.</para>
/// </summary>
public sealed class SettingsRollback
{
    /// <summary>카탈로그에는 있지만 사용자가 고른 값이 아니라 전투 중에 쌓이는 기록이라 되돌리지 않는 키.</summary>
    private static readonly HashSet<string> Accumulated = new(StringComparer.Ordinal) { "buffUi.observed" };

    /// <summary>공유 코드에는 안 실리지만(환경 의존·재시작 필요) 설정 창에서 바꿀 수 있는 키.</summary>
    private static readonly string[] LocalOnly = { "captureBackend", "vrrCompatMode" };

    public static IReadOnlyList<string> Keys { get; } = SettingsKeyCatalog.All
        .Select(k => k.Key)
        .Where(k => !Accumulated.Contains(k))
        .Concat(LocalOnly)
        .ToArray();

    private readonly Dictionary<string, string?> _baseline;

    private SettingsRollback(Dictionary<string, string?> baseline) => _baseline = baseline;

    public static SettingsRollback Capture(PropertyHandler props)
    {
        IReadOnlyDictionary<string, string> raw = props.RawEntries();
        return new SettingsRollback(Keys.ToDictionary(
            k => k, k => raw.GetValueOrDefault(k), StringComparer.Ordinal));
    }

    /// <summary>한 키의 기준선을 지금 값으로 옮긴다 — 설정 창 밖에서 확정한 조작(미터를 끌어 정한 크기)은
    /// 되돌리기가 건드리면 안 된다.</summary>
    public void Rebase(PropertyHandler props, string key)
    {
        if (_baseline.ContainsKey(key))
        {
            _baseline[key] = props.RawEntries().GetValueOrDefault(key);
        }
    }

    /// <summary>기준선과 달라진 키와 되돌릴 저장 값. <c>null</c> 은 '그때는 없던 키'라 삭제가 복원이다.</summary>
    public IReadOnlyDictionary<string, string?> Diff(PropertyHandler props)
    {
        IReadOnlyDictionary<string, string> raw = props.RawEntries();
        return _baseline
            .Where(kv => !string.Equals(raw.GetValueOrDefault(kv.Key), kv.Value, StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }
}
