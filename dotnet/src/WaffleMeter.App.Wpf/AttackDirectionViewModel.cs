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
    // 화면 구석의 작은 알약이 "위험"으로 먼저 읽힌다. 틀린 방향은 손해이지 위험이 아니다.
    private static readonly Brush MismatchAccent = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47)));
    private static readonly Brush CorrectAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x5B, 0xD0, 0x8A)));

    // 보스 몸통(중심 11,11 · 반지름 7) 바깥 반지름 9.5 의 90도 호. y 가 아래로 자라는 좌표라 아래쪽 호는 각도가
    // 줄어드는 방향(sweep 0), 위쪽 호는 늘어나는 방향(sweep 1)이다.
    private static readonly Geometry BackArc = Freeze(Geometry.Parse("M 4.28,17.72 A 9.5,9.5 0 0 0 17.72,17.72"));
    private static readonly Geometry FrontArc = Freeze(Geometry.Parse("M 4.28,4.28 A 9.5,9.5 0 0 1 17.72,4.28"));

    private string _text = "";
    public string Text { get => _text; private set => Set(ref _text, value); }

    private Brush _accent = MismatchAccent;
    public Brush Accent { get => _accent; private set => Set(ref _accent, value); }

    private Geometry _arcData = BackArc;
    public Geometry ArcData { get => _arcData; private set => Set(ref _arcData, value); }

    private double _cueOpacity;
    /// <summary>알약 전체의 불투명도 — 신호가 흐려지는 구간에서만 1 아래로 내려간다.</summary>
    public double CueOpacity { get => _cueOpacity; private set => Set(ref _cueOpacity, value); }

    private Visibility _hintVisibility = Visibility.Collapsed;
    /// <summary>"드래그해서 옮기기" — 위치 옮기기 미리보기 동안만.</summary>
    public Visibility HintVisibility { get => _hintVisibility; private set => Set(ref _hintVisibility, value); }

    /// <summary>지금 신호를 반영한다. <paramref name="preview"/> 면 틀림 견본을 불투명하게 그리고 안내문을 붙인다.</summary>
    public void Show(PreferredAttackDirection preferred, DirectionCue cue, double opacity, bool preview)
    {
        bool front = preferred == PreferredAttackDirection.Front;
        ArcData = front ? FrontArc : BackArc;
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
                break;
            default:
                Text = side + "으로!";
                Accent = MismatchAccent;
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
