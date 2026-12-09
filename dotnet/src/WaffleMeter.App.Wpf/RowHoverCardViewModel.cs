using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Data;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// 미터 행 hover 요약 카드의 바인딩 모델. 숫자는 <see cref="RowHoverSummary"/>(= 상세창과 같은 <see cref="DetailModel"/>)
/// 에서 오고, 이름·직업 아이콘·전투력·지분은 <b>그 행이 그리고 있는 값</b>을 그대로 쓴다 — 특히 이름은 "아이디 표기"
/// 설정으로 가려져 있을 수 있어서, 리포트의 원래 닉네임을 쓰면 가린 이름이 툴팁으로 새어 나간다.
/// 툴팁이 열릴 때 한 번 만들고 버리는 불변 객체라 INotifyPropertyChanged 가 없다.
/// </summary>
public sealed class RowHoverCardViewModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public RowHoverCardViewModel(RowViewModel row, JobClass? job, RowHoverSummary s)
    {
        Name = row.Name;
        IconSource = row.IconSource;
        NameBrush = row.NameBrush;
        string jobText = job is JobClass jc ? jc.ClassName() : "직업 미확인";
        SubtitleText = row.PowerText.Length > 0 ? $"{jobText} · 전투력 {row.PowerText}" : jobText;
        ShareText = row.PercentText;
        ShareBrush = row.FillBrush;
        double share = ParsePercent(row.PercentText) / 100.0;
        ShareRingText = Math.Round(share * 100).ToString("F0", Inv) + "%";
        ShareArc = RingArc(share);
        DpsText = MeterFormat.FormatDps(s.Dps);
        TotalText = MeterFormat.FormatAmount(s.TotalDamage);
        TimeText = MeterFormat.FormatBattleTime(s.CombatMs);
        HitsText = s.HitCount.ToString("N0", Inv);
        Rates =
        [
            new RowHoverRateViewModel("치명", RowHoverRateKind.Crit, s.CritPct),
            new RowHoverRateViewModel("강타", RowHoverRateKind.Strong, s.StrongPct),
            new RowHoverRateViewModel("후방", RowHoverRateKind.Position, s.BackPct),
            new RowHoverRateViewModel("완벽", RowHoverRateKind.Perfect, s.PerfectPct),
            new RowHoverRateViewModel("전방", RowHoverRateKind.Position, s.FrontPct),
            new RowHoverRateViewModel("페리", RowHoverRateKind.Parry, s.ParryPct),
        ];
        Skills = s.Skills.Select((k, i) => new RowHoverLineViewModel(
            k.Name, (k.Share * 100).ToString("F1", Inv) + "%", MeterFormat.FormatAmount(k.Damage), k.Share, false)
        {
            Rank = i,
            // 구성 막대의 조각 폭. 조각 사이 1px 틈만큼 뺀다 — 틈이 없으면 인접한 두 색이 한 덩어리로 읽힌다.
            SegmentWidth = Math.Max(0, Math.Clamp(k.Share, 0, 1) * CompositionBarWidth - 1),
        }).ToList();
        Buffs = s.Buffs.Select(b => new RowHoverLineViewModel(
            b.Name, b.Rate.ToString("F0", Inv) + "%", string.Empty, b.Rate / 100.0, b.Pinned)).ToList();
        SkillsVisibility = Skills.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BuffsVisibility = Buffs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public string Name { get; }
    public ImageSource? IconSource { get; }
    public Brush NameBrush { get; }
    public string SubtitleText { get; }
    public string ShareText { get; }

    /// <summary>지분 고리의 색 = 미터에서 그 행의 게이지가 칠해진 색. 카드가 "그 행의 것"으로 읽히게 하는 유일한 연결이다.</summary>
    public Brush ShareBrush { get; }

    /// <summary>고리 안에 들어가는 반올림 지분("45%"). 소수점까지 넣으면 지름 40 고리에 안 들어간다.</summary>
    public string ShareRingText { get; }

    /// <summary>지분만큼 12시부터 시계 방향으로 도는 호(<see cref="RingSize"/> 정사각 좌표).</summary>
    public Geometry ShareArc { get; }

    /// <summary>판정률 6개: 2열 격자에 왼쪽→오른쪽, 위→아래로 놓인다(치명·강타 / 후방·완벽 / 전방·페리).</summary>
    public IReadOnlyList<RowHoverRateViewModel> Rates { get; }
    public string DpsText { get; }
    public string TotalText { get; }
    public string TimeText { get; }
    public string HitsText { get; }
    public IReadOnlyList<RowHoverLineViewModel> Skills { get; }
    public IReadOnlyList<RowHoverLineViewModel> Buffs { get; }
    public Visibility SkillsVisibility { get; }
    public Visibility BuffsVisibility { get; }

    /// <summary>지분 고리의 한 변(논리 px). XAML 의 고리 Grid 크기와 같아야 한다.</summary>
    public const double RingSize = 40;

    /// <summary>상위 스킬 구성 막대의 폭 = 카드 폭 290 − 테두리 2 − 좌우 안쪽 여백 24. XAML 의 카드 폭·여백을 바꾸면
    /// 같이 바꿔야 한다(막대 Clip 의 264 도).</summary>
    public const double CompositionBarWidth = 264;

    private const double RingStroke = 4;

    /// <summary>"45.1%" → 45.1. 행이 이미 포맷해 둔 글자를 되읽는다 — 카드가 행과 다른 지분을 말하면 안 되므로
    /// 따로 계산하지 않는다. 못 읽으면 0(빈 고리).</summary>
    private static double ParsePercent(string text) =>
        double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, Inv, out double v) && double.IsFinite(v) ? v : 0;

    private static Geometry RingArc(double ratio)
    {
        double c = RingSize / 2, r = c - RingStroke / 2 - 2;
        ratio = Math.Clamp(ratio, 0, 1);
        Geometry g;
        if (ratio <= 0.001)
        {
            g = Geometry.Empty;
        }
        else if (ratio >= 0.999)
        {
            g = new EllipseGeometry(new Point(c, c), r, r); // 시작점과 끝점이 같은 호는 그려지지 않는다
        }
        else
        {
            double a = (-90 + 360 * ratio) * Math.PI / 180;
            var figure = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
            figure.Segments.Add(new ArcSegment(new Point(c + r * Math.Cos(a), c + r * Math.Sin(a)), new Size(r, r), 0,
                ratio > 0.5, SweepDirection.Clockwise, true));
            g = new PathGeometry([figure]);
        }

        if (g.CanFreeze)
        {
            g.Freeze();
        }

        return g;
    }
}

/// <summary>판정률 막대의 색 갈래. 색은 스킨이 정한다(<c>Skin.Rate*</c>) — 후방·전방은 같은 "위치" 색을 쓴다.</summary>
public enum RowHoverRateKind
{
    Crit,
    Strong,
    Perfect,
    Position,
    Parry,
}

/// <summary>요약 카드의 판정률 한 칸: 이름 · 미니 막대 · 값.</summary>
public sealed class RowHoverRateViewModel
{
    public RowHoverRateViewModel(string label, RowHoverRateKind kind, double percent)
    {
        Label = label;
        Kind = kind;
        ValueText = percent.ToString("F1", CultureInfo.InvariantCulture) + "%";
        BarRatio = double.IsFinite(percent) ? Math.Clamp(percent / 100.0, 0, 1) : 0;
        BarRest = 1 - BarRatio;
        ValueOpacity = BarRatio < 0.0005 ? 0.45 : 1.0;
    }

    public string Label { get; }
    public RowHoverRateKind Kind { get; }
    public string ValueText { get; }
    public double BarRatio { get; }
    public double BarRest { get; }

    /// <summary>0.0% 는 흐리게 — "없다"가 숫자 여섯 개 사이에서 먼저 걸러져 읽힌다.</summary>
    public double ValueOpacity { get; }
}

/// <summary>요약 카드의 한 줄(스킬 또는 버프): 이름 · 값 · 얇은 막대.</summary>
public sealed class RowHoverLineViewModel
{
    public RowHoverLineViewModel(string name, string valueText, string detailText, double ratio, bool pinned)
    {
        Name = name;
        ValueText = valueText;
        DetailText = detailText;
        BarRatio = Math.Clamp(ratio, 0, 1);
        BarRest = 1 - BarRatio;
        PinVisibility = pinned ? Visibility.Visible : Visibility.Collapsed;
        DetailVisibility = detailText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public string Name { get; }
    public string ValueText { get; }
    public string DetailText { get; }
    public double BarRatio { get; }
    public double BarRest { get; }

    /// <summary>상위 스킬에서의 순위(0 = 1위). 구성 막대 조각과 범례 점의 색(<c>Skin.SkillRank1~5</c>)을 고른다.</summary>
    public int Rank { get; init; }

    /// <summary>구성 막대에서 이 스킬 조각의 폭(논리 px).</summary>
    public double SegmentWidth { get; init; }

    /// <summary>「전투 강화 주문서」 고정 줄 표식.</summary>
    public Visibility PinVisibility { get; }

    public Visibility DetailVisibility { get; }
}
