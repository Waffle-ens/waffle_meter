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
        DpsText = MeterFormat.FormatDps(s.Dps);
        TotalText = MeterFormat.FormatAmount(s.TotalDamage);
        TimeText = MeterFormat.FormatBattleTime(s.CombatMs);
        HitsText = s.HitCount.ToString("N0", Inv);
        CritText = Pct(s.CritPct);
        BackText = Pct(s.BackPct);
        FrontText = Pct(s.FrontPct);
        StrongText = Pct(s.StrongPct);
        PerfectText = Pct(s.PerfectPct);
        ParryText = Pct(s.ParryPct);
        Skills = s.Skills.Select(k => new RowHoverLineViewModel(
            k.Name, (k.Share * 100).ToString("F1", Inv) + "%", MeterFormat.FormatAmount(k.Damage), k.Share, false)).ToList();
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
    public string DpsText { get; }
    public string TotalText { get; }
    public string TimeText { get; }
    public string HitsText { get; }
    public string CritText { get; }
    public string BackText { get; }
    public string FrontText { get; }
    public string StrongText { get; }
    public string PerfectText { get; }
    public string ParryText { get; }
    public IReadOnlyList<RowHoverLineViewModel> Skills { get; }
    public IReadOnlyList<RowHoverLineViewModel> Buffs { get; }
    public Visibility SkillsVisibility { get; }
    public Visibility BuffsVisibility { get; }

    private static string Pct(double v) => v.ToString("F1", Inv) + "%";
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

    /// <summary>「전투 강화 주문서」 고정 줄 표식.</summary>
    public Visibility PinVisibility { get; }

    public Visibility DetailVisibility { get; }
}
