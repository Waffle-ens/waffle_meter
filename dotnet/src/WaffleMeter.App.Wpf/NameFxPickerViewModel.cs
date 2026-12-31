using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using WaffleMeter.App.Core;
using WaffleMeter.Capture;
using WaffleMeter.Data;
using WaffleMeter.Stats;

namespace WaffleMeter.App.Wpf;

/// <summary>고를 수 있는 스킨 하나. 표시(고름·꼬리표)만 제자리에서 바뀐다 — 고를 때마다 목록을 갈면 키보드 포커스가
/// 사라진다.</summary>
public sealed class NameFxChip(string id, string name, string sample, Brush fill) : INotifyPropertyChanged
{
    private string _tag = string.Empty;
    private bool _isPicked;

    public string Id { get; } = id;
    public string Sample { get; } = sample;
    public Brush Fill { get; } = fill;

    public string Tag
    {
        get => _tag;
        set { if (_tag != value) { _tag = value; Raise(); Raise(nameof(Hint)); Raise(nameof(TagVisibility)); } }
    }

    public Visibility TagVisibility => Tag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>툴팁이자 스크린리더 이름 — 견본은 전부 같은 글자라 이름이 없으면 구분되지 않는다.</summary>
    public string Hint => Tag.Length > 0 ? $"{name} · {Tag}" : name;

    public bool IsPicked
    {
        get => _isPicked;
        set { if (_isPicked != value) { _isPicked = value; Raise(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}

/// <summary>
/// 내 스킨 고르기. 내 닉네임으로 대기·전투 화면을 <b>진짜 미터 행</b>으로 미리 보고, 적용을 눌러야 서버에 반영된다.
/// 자격이 없는 스킨도 미리 볼 수 있고 적용만 막는다. 자격은 서버가 명단에 실어 보낸 값(<c>k</c>)만 읽는다.
/// </summary>
public sealed class NameFxPickerViewModel : INotifyPropertyChanged
{
    private const string SampleNickname = "와플장인";

    private readonly MeterSettings _settings;
    private readonly Func<bool> _isLight;
    private readonly Func<string, string?, (bool Ok, string Message)> _submit;
    private readonly NameFxDraft _draft = new();
    private readonly DpsReport _battle;
    private string? _kind;
    private string _nickname = SampleNickname;
    private int _server = LayoutPreviewSample.PreviewServer;
    private JobClass _job = JobClass.SORCERER;
    private int _power = 656_000;
    private bool _chipsLight;
    private bool _hasUploaded;
    private bool _localOnly;
    private bool _busy;
    private string _result = string.Empty;

    /// <param name="submit">서버에 반영한다. 네트워크를 타므로 UI 스레드 밖에서 부른다.</param>
    public NameFxPickerViewModel(string version, MeterSettings settings, MeterColorTheme theme, EncounterCatalog encounters,
        Func<bool> isLight, Func<string, string?, (bool Ok, string Message)> submit)
    {
        _settings = settings;
        _isLight = isLight;
        _submit = submit;
        Idle = new OverlayViewModel(version, settings, theme, isLight, encounters, preview: true);
        Combat = new OverlayViewModel(version, settings, theme, isLight, encounters, preview: true);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _battle = new DpsReport
        {
            BattleStart = now - 145_300,
            BattleEnd = now,
            Information = new Dictionary<int, DpsInformation>
            {
                [1] = new(59_300_000, 408_239, 56.2, 56.2),
                [2] = new(46_200_000, 318_077, 43.8, 43.8),
            },
        };
        BuildChips();
        Refresh();
    }

    public OverlayViewModel Idle { get; }

    public OverlayViewModel Combat { get; }

    public IReadOnlyList<NameFxChip> Effects { get; private set; } = [];

    public IReadOnlyList<NameFxChip> Gauges { get; private set; } = [];

    public bool CanRevert => !_busy && _draft.CanRevert;

    public bool CanApply => !_busy && _draft.IsDirty && Blocker().Length == 0;

    public Visibility IdleHiddenVisibility => _settings.ShowPreCombatRoster ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>버튼 옆 한 줄: 방금 한 일의 결과, 적용할 수 없는 이유, 아니면 지금 보고 있는 것이 무엇인지.</summary>
    public string Note =>
        _busy ? "적용하는 중…"
        : _result.Length > 0 ? _result
        : Blocker() is { Length: > 0 } blocker ? blocker
        : !_hasUploaded ? "이 PC에서 이 캐릭터로 올린 전투가 없어 아직 바꿀 수 없습니다. 던전 전투를 한 번 올리면 바로 열립니다."
        : !_draft.IsDirty ? "지금 적용된 모습입니다."
        : _localOnly ? "미리보기입니다. dev 빌드라 적용해도 이 PC에만 보입니다."
        : "미리보기입니다. 적용하면 다른 사람에게도 이렇게 보입니다.";

    /// <summary>표시 설정 때문에 미리보기에 스킨이 안 나오는 이유. 없으면 빈 문자열.</summary>
    public string DisplayNote =>
        _settings.NameFxMode == "off" ? "아래 '닉네임 스킨 표시'가 꺼져 있어 미리보기에도 스킨이 나오지 않습니다."
        : _draft.Gauge is null ? string.Empty
        : _settings.BarStyle == "none" ? "게이지 형태가 '없음'이라 게이지 스킨은 나오지 않습니다."
        : !_settings.NameFxGauge ? "아래 '게이지 스킨 사용'이 꺼져 있어 게이지 스킨은 나오지 않습니다."
        : string.Empty;

    public Visibility DisplayNoteVisibility => DisplayNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>캐릭터·명단·업로드 기록이 바뀌었을 때 다시 읽는다. 고르던 것은 같은 캐릭터면 남는다.</summary>
    public void Load(StatsOwnCharacter own, JobClass? job, NameFxEntry? grant, bool hasUploaded, bool localOnly)
    {
        string? owner = own.Detected ? StatsIdentity.CharacterIdentityHash(own.Server, own.Nickname) : null;
        if (owner != _draft.Owner)
        {
            _result = string.Empty;
        }

        _kind = grant?.Kind;
        _hasUploaded = hasUploaded;
        _localOnly = localOnly;
        string nickname = own.Detected ? own.Nickname! : SampleNickname;
        _server = own.Detected ? own.Server : LayoutPreviewSample.PreviewServer;
        _job = job ?? JobClass.SORCERER;
        _power = own.Detected && own.Power > 0 ? own.Power : 656_000;
        _draft.Load(owner, grant?.EffectId, grant?.GaugeId);
        if (nickname != _nickname)
        {
            _nickname = nickname;
            BuildChips();
        }

        Refresh();
    }

    public void PickEffect(string id)
    {
        _draft.PickEffect(id);
        _result = string.Empty;
        Refresh();
    }

    public void PickGauge(string id)
    {
        _draft.PickGauge(id.Length == 0 ? null : id, NameFxPalette.NameEffects[0].Id);
        _result = string.Empty;
        Refresh();
    }

    public void Revert()
    {
        bool wasDirty = _draft.IsDirty;
        _draft.Revert();
        _result = wasDirty ? string.Empty : "이전 스킨을 다시 골랐습니다. '적용'을 누르면 바뀝니다.";
        Refresh();
    }

    public async Task ApplyAsync()
    {
        if (!CanApply || _draft.Effect is not { } effect)
        {
            return;
        }

        string? owner = _draft.Owner;
        string? gauge = _draft.Gauge;
        _busy = true;
        Refresh();
        (bool ok, string message) = await Task.Run(() => _submit(effect, gauge));
        _busy = false;
        if (owner == _draft.Owner)
        {
            _result = message;
        }

        if (ok)
        {
            _draft.MarkApplied(owner, effect, gauge);
        }

        Refresh();
    }

    /// <summary>표시 설정이나 스킨(다크·라이트)이 바뀌었을 때도 부른다.</summary>
    public void Refresh()
    {
        if (_chipsLight != _isLight())
        {
            BuildChips();
        }

        foreach (NameFxChip chip in Effects)
        {
            chip.IsPicked = chip.Id == _draft.Effect;
            chip.Tag = TagOf(chip.Id, _draft.AppliedEffect);
        }

        foreach (NameFxChip chip in Gauges)
        {
            chip.IsPicked = chip.Id == (_draft.Gauge ?? string.Empty);
            chip.Tag = chip.Id.Length == 0 ? string.Empty : TagOf(chip.Id, _draft.AppliedGauge);
        }

        Draw(Idle, inCombat: false);
        Draw(Combat, inCombat: true);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public void Detach()
    {
        Idle.Detach();
        Combat.Detach();
    }

    private void BuildChips()
    {
        bool light = _chipsLight = _isLight();
        Effects = NameFxPalette.NameEffects.Select(e => new NameFxChip(e.Id, e.Name, _nickname, NameFxPalette.For(e.Id, light).NameFill)).ToArray();
        Gauges = NameFxPalette.GaugeSkins.Select(e => new NameFxChip(e.Id, e.Name, string.Empty, NameFxPalette.For(e.Id, light).NameFill))
            .Prepend(new NameFxChip(string.Empty, "게이지 스킨 없음", "없음", Brushes.Transparent)).ToArray();
    }

    private bool Entitled(string? id) =>
        id is null || NameFxPalette.ChoicesFor(_kind).Concat(NameFxPalette.GaugeChoicesFor(_kind)).Any(e => e.Id == id);

    private static string FamilyOf(string id) =>
        NameFxPalette.Find(id)?.Kind == NameFxPalette.NameFxKind.Ranker ? "랭커 전용" : "후원자 전용";

    private string TagOf(string id, string? applied) =>
        id == applied ? "적용 중" : Entitled(id) ? string.Empty : FamilyOf(id);

    private string Blocker() =>
        _draft.Owner is null ? "캐릭터를 인식하면 적용할 수 있습니다. 미리보기는 지금도 됩니다."
        : _kind is null ? "이 캐릭터에는 스킨 자격이 없어 미리보기만 됩니다. 받는 방법은 위 안내에 있습니다."
        : !Entitled(_draft.Effect) ? $"고른 닉네임 스킨은 {FamilyOf(_draft.Effect!)}이라 미리보기만 됩니다."
        : !Entitled(_draft.Gauge) ? $"고른 게이지 스킨은 {FamilyOf(_draft.Gauge!)}이라 미리보기만 됩니다."
        : string.Empty;

    private void Draw(OverlayViewModel meter, bool inCombat)
    {
        var me = new User(1, _nickname, _server, _job, isExecutor: true, power: _power);
        var other = new User(2, LayoutPreviewSample.PreviewNickname, LayoutPreviewSample.PreviewServer, JobClass.GLADIATOR, power: 663_400);
        meter.RefreshLayout();
        meter.RefreshSkin();
        meter.SetRecognized(true, _nickname, selfId: 1, server: _server, job: _job, power: _power);
        meter.SetNameFxRoster(_draft.Effect is { } effect
            ? NameFxRoster.Single(StatsIdentity.CharacterIdentityHash(_server, _nickname)!, effect, _draft.Gauge)
            : NameFxRoster.Empty);
        if (inCombat)
        {
            _battle.Contributors = [me, other];
            meter.Update(_battle);
        }
        else
        {
            meter.SetRoster([me, other]);
            meter.SetRosterResurface(true);
            meter.Update(new DpsReport());
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
