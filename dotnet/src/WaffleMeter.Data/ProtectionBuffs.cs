namespace WaffleMeter.Data;

/// <summary>무적 화면 효과가 따라가는 보호 효과 계열.</summary>
public enum ProtectionFamily
{
    None = 0,

    /// <summary>치유성 '구원'(base 17270000) — 피해 및 상태 이상 무효화.</summary>
    Salvation = 1,

    /// <summary>호법성 '결계의 주문'(base 18440000) — 생명력 고정(일정 % 아래로 내려가지 않음).
    /// 엄밀한 피해 무효화가 아니라 "죽지 않는다" 계열이다.</summary>
    Barrier = 2,

    /// <summary>검성 '근성'(base 11380000) — 대미지 피해 무효화.</summary>
    Tenacity = 3,
}

/// <summary>
/// 버프 코드 → 보호 효과 계열. 무적 화면 효과(<c>DataManager.OwnerProtectionEnd</c>)가 쓴다.
///
/// <para><b>왜 base 코드가 아니라 원본 코드로 가르는가.</b> 같은 base 안에 <b>효과가 끝난 뒤</b> 붙는 후속 효과가
/// 같은 이름으로 들어 있다. base 로 접으면 그 후속 효과까지 무적으로 읽혀, 무적이 끝난 뒤에도 화면이 빛난다.
/// 출하 buff.json 기준(2026-12):</para>
/// <list type="bullet">
/// <item><description>근성: <c>1138000x1</c>(x=0..5, 요약 "대미지 피해 무효화") vs <c>113800091</c>("PVE 피해 내성
/// 증가" — 효과 종료 시 붙는 내성 버프). 091 은 무적이 아니라 <b>무적이 끝났다는 신호</b>다.</description></item>
/// <item><description>결계의 주문: <c>1844000x1</c>("생명력 고정") vs <c>184400271</c>("결계의 주문 [피해 내성]" —
/// 자연 종료 시 붙는 내성 버프).</description></item>
/// <item><description>구원: <c>1727000x1</c>("피해 및 상태 이상 무효화") vs <c>172701471</c>/<c>172702471</c>(이름
/// 없는 내부 효과).</description></item>
/// </list>
/// <para>세 계열 모두 무적 본체는 <c>계열 4자리 + 00 + 단계 1자리 + 01</c> 꼴이고, 후속·내부 효과는 끝 두 자리가 01
/// 이 아니다. 그래서 규칙은 "계열 접두 4자리 + 끝 두 자리 01 + 그 사이 단계 0..9"다. 출하 카탈로그와의 정합은
/// <c>ProtectionBuffsShippedCatalogTests</c> 가 잡는다 — 데이터마인이 코드 체계를 바꾸면 거기서 깨진다.</para>
/// </summary>
public static class ProtectionBuffs
{
    /// <summary>근성 종료 후 붙는 피해 내성 버프. 이게 본인에게 걸리면 근성의 무적은 이미 끝난 것이다.</summary>
    public const int TenacityAftermathCode = 113800091;

    /// <summary>원본 버프 코드의 보호 계열. 무적 본체가 아니면 <see cref="ProtectionFamily.None"/>.</summary>
    public static ProtectionFamily Classify(int rawCode)
    {
        if (rawCode is < 110_000_000 or > 199_999_999 || rawCode % 100 != 1)
        {
            return ProtectionFamily.None;
        }

        int tier = rawCode % 100_000 / 100; // 계열 접두 뒤 3자리 = 00 + 단계
        if (tier > 9)
        {
            return ProtectionFamily.None;
        }

        return (rawCode / 100_000) switch
        {
            1727 => ProtectionFamily.Salvation,
            1844 => ProtectionFamily.Barrier,
            1138 => ProtectionFamily.Tenacity,
            _ => ProtectionFamily.None,
        };
    }
}
