using WaffleMeter.Data;

namespace WaffleMeter.App.Core;

/// <summary>미터가 지금 행으로 보여 주는 사람 하나. 이름은 가리기 전의 것이다(복구된 이름 포함).</summary>
public sealed record ShownPlayer(int Uid, string? Name, JobClass? Job, bool IsSelf);

/// <summary>상세창 위쪽 파티원 탭 하나. <see cref="Name"/> 은 「아이디 표기」 설정이 적용된 표시용이다.</summary>
public sealed record DetailMember(int Uid, string Name, JobClass? Job, double Contribution, bool IsSelf);

/// <summary>
/// 상세창에서 골라 볼 수 있는 사람들. 미터 행에 보이는 사람과 같은 사람들이다 — 군중전에서 기여자 수백 명을 탭으로
/// 늘어놓지 않고, 미터에 없는 사람이 상세창에만 나오지도 않는다.
/// </summary>
public static class DetailRoster
{
    /// <summary>공대 최대 인원이자 그래프에 겹칠 수 있는 곡선 수.</summary>
    public const int MaxMembers = 10;

    /// <summary>창 제목에 쓸 이름. 탭과 같은 사람을 같은 표기로 부른다.</summary>
    /// <param name="members">지금 보이는 탭. 리포트에 이름이 없어도 미터가 알아낸 이름이 들어 있을 수 있다.</param>
    /// <param name="fallback">창을 열 때 알던 이름(가리기 전). 이름 대신 번호일 수 있다.</param>
    public static string TitleName(
        DpsReport report, int uid, IReadOnlyList<DetailMember> members, string? fallback, NameDisplay nameMode)
    {
        string unknown = $"플레이어 {uid}";
        DetailMember? member = members.FirstOrDefault(m => m.Uid == uid);
        User? user = report.Contributors.FirstOrDefault(c => c.Id == uid);
        if (string.IsNullOrWhiteSpace(user?.Nickname) && member != null && member.Name != unknown)
        {
            return member.Name;
        }

        string? name = !string.IsNullOrWhiteSpace(user?.Nickname) ? user.Nickname
            : string.IsNullOrWhiteSpace(fallback) || int.TryParse(fallback, out _) ? null
            : fallback;
        return name is null ? unknown : MeterFormat.DisplayName(name, nameMode, member?.IsSelf ?? user?.IsExecutor ?? false);
    }

    /// <param name="shown">미터에 보이는 행. 비어 있으면 리포트의 기여자 가운데 이름이 있는 사람으로 대신한다.</param>
    /// <param name="previousOrder">앞서 보여 준 순서. 진행 중인 전투에서는 순위가 뒤바뀌어도 탭 자리를 지킨다 —
    /// 누르려는 순간 다른 사람이 그 자리에 오지 않게. 전투가 끝나면 피해량 순으로 한 번 정리된다.</param>
    public static IReadOnlyList<DetailMember> Build(
        DpsReport report, IReadOnlyList<ShownPlayer> shown, int selectedUid, NameDisplay nameMode,
        IReadOnlyList<int>? previousOrder = null)
    {
        var people = new Dictionary<int, ShownPlayer>();
        IEnumerable<ShownPlayer> source = shown.Any(p => report.Information.ContainsKey(p.Uid))
            ? shown
            : report.Contributors.Where(c => !string.IsNullOrWhiteSpace(c.Nickname))
                .Select(c => new ShownPlayer(c.Id, c.Nickname, c.Job, c.IsExecutor));
        foreach (ShownPlayer p in source)
        {
            if (report.Information.ContainsKey(p.Uid))
            {
                people.TryAdd(p.Uid, p);
            }
        }

        if (!people.ContainsKey(selectedUid) && report.Information.ContainsKey(selectedUid))
        {
            User? user = report.Contributors.FirstOrDefault(c => c.Id == selectedUid);
            people[selectedUid] = new ShownPlayer(selectedUid, user?.Nickname, user?.Job, user?.IsExecutor ?? false);
        }

        // 상한에 걸려도 보고 있는 사람과 본인은 남는다.
        List<ShownPlayer> picked = people.Values
            .OrderByDescending(p => p.Uid == selectedUid)
            .ThenByDescending(p => p.IsSelf)
            .ThenByDescending(p => report.Information[p.Uid].Amount)
            .ThenBy(p => p.Uid)
            .Take(MaxMembers)
            .ToList();

        bool keepOrder = previousOrder is { Count: > 0 } && !report.BattleFinished;
        int PlaceOf(int uid)
        {
            if (!keepOrder)
            {
                return 0;
            }

            for (int i = 0; i < previousOrder!.Count; i++)
            {
                if (previousOrder[i] == uid)
                {
                    return i;
                }
            }

            return int.MaxValue;
        }

        return picked
            .OrderBy(p => PlaceOf(p.Uid))
            .ThenByDescending(p => report.Information[p.Uid].Amount)
            .ThenBy(p => p.Uid)
            .Select(p => new DetailMember(
                p.Uid,
                string.IsNullOrWhiteSpace(p.Name)
                    ? $"플레이어 {p.Uid}"
                    : MeterFormat.DisplayName(p.Name, nameMode, p.IsSelf),
                p.Job,
                report.Information[p.Uid].Contribution,
                p.IsSelf))
            .ToList();
    }
}
