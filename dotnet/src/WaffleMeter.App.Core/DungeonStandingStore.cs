using System.Collections.Concurrent;
using System.Globalization;

namespace WaffleMeter.App.Core;

/// <summary>
/// 서버가 매긴 한 캐릭터의 <b>이번 주 던전 등급</b> — 그 던전·그 난이도에서의 주간 성적이다.
/// <para>이번 전투의 백분위(<see cref="RowTier.BattleTopPercent"/>)와는 <b>다른 측정</b>이다. 이쪽은 이번 주
/// 그 던전에서 낸 기록의 절사 평균을 최근 30일 비교 대상에 댄 값이고, 저쪽은 지금 이 전투의 dps 를 그 보스의
/// 분포에 댄 값이다. 그래서 등급 이름과 <see cref="TopPercent"/> 는 언제나 <b>짝으로</b> 다닌다 — 한쪽의 이름에
/// 다른 쪽의 숫자를 붙이면 '챌린저 · 상위 48.2%' 가 된다.</para>
/// <para><see cref="TierRank"/> 는 서버가 준 그대로다(강등 지연이 이미 적용돼 있다). 그래서 경계 근처에서는
/// <see cref="TopPercent"/> 를 다시 등급으로 환산한 값과 한 칸 다를 수 있고, 그건 웹과 같은 표시다.</para>
/// </summary>
public readonly record struct DungeonStanding(int TierRank, double TopPercent, int Battles = 0);

/// <summary>
/// 업로드 응답에 실려 오는 던전 등급을 <b>(캐릭터, 던전, 난이도)</b> 별로 기억한다.
/// <para>🔑 던전 좌표가 키에 들어가는 것이 이 클래스가 존재하는 이유다. 종전에는 캐릭터 하나에 등급 하나만
/// 들고 있었는데, 응답의 등급은 <b>방금 올린 전투의 던전</b> 것이다. 그래서 쉬운 던전에서 받은 챌린저가 다음에
/// 들어간 던전의 전투 위에 그대로 칠해졌고, 그 던전에 아직 주간 등급이 없으면(서버가 키를 생략) 덮어쓸 값이
/// 오지 않아 세션 내내 남았다.</para>
/// <para>업로드 워커 스레드가 쓰고 UI 스레드가 매 틱 읽는다. 메모리 전용 — 재시작하면 비고, 그 던전의 첫
/// 업로드 응답에서 다시 채워진다.</para>
/// </summary>
public sealed class DungeonStandingStore
{
    private readonly ConcurrentDictionary<(string Hash, int DungeonOrd, int VariantOrd), DungeonStanding> _standings = new();

    /// <summary>
    /// 업로드 응답의 등급 하나를 기억한다.
    /// <para><paramref name="scope"/> 가 던전 좌표가 아니면(<c>overall</c>, 모르는 모양) 버린다 — 어느 던전의
    /// 것인지 모르는 등급은 어느 전투에도 붙일 수 없다. 등급·백분위가 범위를 벗어나면 그 좌표의 기억을 지운다:
    /// 서버가 "줄 것이 없다"를 값으로 보낸 것이므로 옛 등급을 계속 보여 줄 근거가 사라진 것이다.</para>
    /// </summary>
    public void Record(string? identityHash, string? scope, int tierRank, double topPercent, int battles = 0)
    {
        if (string.IsNullOrEmpty(identityHash) || !TryParseScope(scope, out int dungeonOrd, out int variantOrd))
        {
            return;
        }

        var key = (identityHash!, dungeonOrd, variantOrd);
        if (tierRank < 1 || tierRank > TierLadder.TierNames.Length || !(topPercent > 0) || topPercent > 100)
        {
            _standings.TryRemove(key, out _);
            return;
        }

        _standings[key] = new DungeonStanding(tierRank, topPercent, Math.Max(0, battles));
    }

    /// <summary>이 캐릭터의 그 던전·그 난이도 등급. 받은 적이 없으면 null — 다른 던전 것으로 대신하지 않는다.</summary>
    public DungeonStanding? Find(string? identityHash, int dungeonOrd, int variantOrd) =>
        !string.IsNullOrEmpty(identityHash)
        && _standings.TryGetValue((identityHash!, dungeonOrd, variantOrd), out DungeonStanding standing)
            ? standing
            : null;

    /// <summary>
    /// <c>d:{dungeonOrd}:{variantOrd}:{partyMode}</c> 에서 던전·난이도 순번을 읽는다. 순번은 아티팩트의
    /// <see cref="TierMobPlacement"/> 와 같은 표(서버의 티어 인카운터 차원)에서 나온다.
    /// <para>인원(<c>partyMode</c>)은 읽지 않는다 — 던전 분류의 순함수라(성역 10 / 그 외 5) 좌표를 더 가르지
    /// 않고, 웹의 다른 화면은 이 꼬리 없이 <c>d:{dungeonOrd}:{variantOrd}</c> 로 쓴다.</para>
    /// </summary>
    internal static bool TryParseScope(string? scope, out int dungeonOrd, out int variantOrd)
    {
        dungeonOrd = 0;
        variantOrd = 0;
        if (string.IsNullOrEmpty(scope))
        {
            return false;
        }

        string[] parts = scope!.Split(':');
        return parts.Length is 3 or 4
            && string.Equals(parts[0], "d", StringComparison.Ordinal)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out dungeonOrd)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out variantOrd)
            && dungeonOrd > 0
            && variantOrd > 0;
    }
}
