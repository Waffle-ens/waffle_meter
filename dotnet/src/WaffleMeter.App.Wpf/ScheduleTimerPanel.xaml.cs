using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>다음 일정까지 남은 시간을 띄워 두는 작은 창. 무엇을 언제까지 보일지는 <see cref="ScheduleTimers"/> 가 정한다.</summary>
public partial class ScheduleTimerPanel : OverlayPanelWindow
{
    public ScheduleTimerPanel(ScheduleTimerViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}

public sealed class ScheduleTimerViewModel(MeterSettings settings) : INotifyPropertyChanged
{
    public MeterSettings Settings { get; } = settings;

    public ScheduleRowViewModel Head { get; } = new();

    public ObservableCollection<ScheduleRowViewModel> Rest { get; } = [];

    public Visibility RestVisibility => Rest.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>줄이 하나도 없으면 마지막 모습을 그대로 둔다 — 창이 숨으므로 보이지 않는다.</summary>
    public void Update(IReadOnlyList<ScheduleRow> rows, DateTimeOffset now)
    {
        if (rows.Count == 0)
        {
            return;
        }

        Head.Set(rows[0], now);
        while (Rest.Count > rows.Count - 1)
        {
            Rest.RemoveAt(Rest.Count - 1);
        }

        for (int i = 1; i < rows.Count; i++)
        {
            if (Rest.Count < i)
            {
                Rest.Add(new ScheduleRowViewModel());
            }

            Rest[i - 1].Set(rows[i], now);
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RestVisibility)));
    }
}

/// <summary>한 줄. 같은 자리에 다른 일정이 올 수 있어 객체는 그대로 두고 값만 바꾼다.</summary>
public sealed class ScheduleRowViewModel : INotifyPropertyChanged
{
    public string Title { get; private set; } = string.Empty;

    public string Remaining { get; private set; } = string.Empty;

    public string Clock { get; private set; } = string.Empty;

    public string When { get; private set; } = string.Empty;

    public ScheduleStage Stage { get; private set; }

    /// <summary>"4:18" 은 크게, "1시간 12분" 은 제목이 잘리지 않게 작게.</summary>
    public double HeadSize => Remaining.Length <= 5 ? 24 : 17;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Set(ScheduleRow row, DateTimeOffset now)
    {
        long nowMs = now.ToUnixTimeMilliseconds();
        string remaining = ScheduleTimers.RemainingText(row.TargetMs, nowMs);
        string clock = DateTimeOffset.FromUnixTimeMilliseconds(row.TargetMs).ToOffset(now.Offset).ToString("HH:mm", CultureInfo.InvariantCulture);
        if (Title == row.Title && Remaining == remaining && Clock == clock)
        {
            return; // 단계는 남은 시간 글자와 함께만 바뀐다
        }

        Title = row.Title;
        Remaining = remaining;
        Clock = clock;
        When = $"{clock} {ScheduleTimers.VerbOf(row.Kind)}";
        Stage = ScheduleTimers.StageOf(row.TargetMs, nowMs);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
