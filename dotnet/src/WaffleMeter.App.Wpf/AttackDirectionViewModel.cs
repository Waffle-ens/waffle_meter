using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>공격 방향 오버레이의 뷰모델. 같은 값이면 PropertyChanged 를 내지 않으므로 50ms 틱이 그대로 두드려도
/// 신호가 바뀌지 않는 동안에는 다시 그리지 않는다.</summary>
public sealed class AttackDirectionViewModel : INotifyPropertyChanged
{
    // 틀림 = 호박색(주의), 맞음 = 초록. 빨강을 쓰지 않는 이유: 게임의 위험 장판·체력 경고가 빨강이라 같은 색이면
    // 화면 구석의 작은 다이얼이 "위험"으로 먼저 읽힌다. 틀린 방향은 손해이지 위험이 아니다.
    private static readonly Brush MismatchAccent = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47)));
    private static readonly Brush CorrectAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x5B, 0xD0, 0x8A)));

    // 원판 좌표 54 정사각, 중심 (27,27). 보스 몸통 반지름 10, 그 바깥 반지름 19 에 노리는 쪽 호(100도)를 얹는다.
    // y 가 아래로 자라는 좌표라 아래쪽 호는 각도가 줄어드는 방향(sweep 0), 위쪽 호는 늘어나는 방향(sweep 1)이다.
    private static readonly Geometry BackArc = Freeze(Geometry.Parse("M 12.45,39.21 A 19,19 0 0 0 41.55,39.21"));
    private static readonly Geometry FrontArc = Freeze(Geometry.Parse("M 12.45,14.79 A 19,19 0 0 1 41.55,14.79"));

    // 틀림 안내: 내 위치 점(노리는 쪽의 반대편 오른쪽 위/아래, 같은 반지름 19)에서 오른쪽으로 돌아 노리는 쪽 호 앞까지
    // 가는 점선과 그 끝의 화살촉. 후방을 노리면 위에서 아래로, 정면을 노리면 아래에서 위로 돈다(서로 상하 대칭).
    private const double BackGuideDotTop = 7.75;
    private const double FrontGuideDotTop = 40.65;
    private static readonly Geometry BackGuideSweep = Freeze(Geometry.Parse("M 39.6,12.9 A 19,19 0 0 1 45.35,31.92"));
    private static readonly Geometry FrontGuideSweep = Freeze(Geometry.Parse("M 39.6,41.1 A 19,19 0 0 0 45.35,22.08"));
    private static readonly Geometry BackGuideHead = Freeze(Geometry.Parse("M 44.52,35.6 L 48.2,32.3 L 42.5,31.0 Z"));
    private static readonly Geometry FrontGuideHead = Freeze(Geometry.Parse("M 44.52,18.4 L 48.2,21.7 L 42.5,23.0 Z"));

    private string _text = "";
    public string Text { get => _text; private set => Set(ref _text, value); }

    private Brush _accent = MismatchAccent;
    public Brush Accent { get => _accent; private set => Set(ref _accent, value); }

    private Geometry _arcData = BackArc;
    public Geometry ArcData { get => _arcData; private set => Set(ref _arcData, value); }

    private Geometry _guideSweep = BackGuideSweep;
    /// <summary>틀림 안내의 점선(내 위치 → 노리는 쪽).</summary>
    public Geometry GuideSweep { get => _guideSweep; private set => Set(ref _guideSweep, value); }

    private Geometry _guideHead = BackGuideHead;
    public Geometry GuideHead { get => _guideHead; private set => Set(ref _guideHead, value); }

    private double _guideDotTop = BackGuideDotTop;
    /// <summary>"지금 내가 치는 쪽" 흰 점의 Canvas.Top.</summary>
    public double GuideDotTop { get => _guideDotTop; private set => Set(ref _guideDotTop, value); }

    private Visibility _guideVisibility = Visibility.Visible;
    /// <summary>틀림일 때만: 내 위치 점 + 점선 화살표.</summary>
    public Visibility GuideVisibility { get => _guideVisibility; private set => Set(ref _guideVisibility, value); }

    private Visibility _checkVisibility = Visibility.Collapsed;
    /// <summary>맞음일 때만: 원판 가운데 체크.</summary>
    public Visibility CheckVisibility { get => _checkVisibility; private set => Set(ref _checkVisibility, value); }

    private double _cueOpacity;
    /// <summary>다이얼 전체의 불투명도 — 신호가 흐려지는 구간에서만 1 아래로 내려간다.</summary>
    public double CueOpacity { get => _cueOpacity; private set => Set(ref _cueOpacity, value); }

    private Visibility _hintVisibility = Visibility.Collapsed;
    /// <summary>"드래그해서 옮기기" — 위치 옮기기 미리보기 동안만.</summary>
    public Visibility HintVisibility { get => _hintVisibility; private set => Set(ref _hintVisibility, value); }

    /// <summary>지금 신호를 반영한다. <paramref name="preview"/> 면 틀림 견본을 불투명하게 그리고 안내문을 붙인다.</summary>
    public void Show(PreferredAttackDirection preferred, DirectionCue cue, double opacity, bool preview)
    {
        bool front = preferred == PreferredAttackDirection.Front;
        ArcData = front ? FrontArc : BackArc;
        GuideSweep = front ? FrontGuideSweep : BackGuideSweep;
        GuideHead = front ? FrontGuideHead : BackGuideHead;
        GuideDotTop = front ? FrontGuideDotTop : BackGuideDotTop;
        string side = front ? "정면" : "후방";
        if (preview)
        {
            cue = DirectionCue.Mismatch;
            opacity = 1.0;
        }

        switch (cue)
        {
            case DirectionCue.Correct:
                Text = side + " ✓";
                Accent = CorrectAccent;
                GuideVisibility = Visibility.Collapsed;
                CheckVisibility = Visibility.Visible;
                break;
            default:
                Text = side + "으로";
                Accent = MismatchAccent;
                GuideVisibility = Visibility.Visible;
                CheckVisibility = Visibility.Collapsed;
                break;
        }

        CueOpacity = opacity;
        HintVisibility = preview ? Visibility.Visible : Visibility.Collapsed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
