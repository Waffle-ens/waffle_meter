using WaffleMeter.App.Core;
using WaffleMeter.Services;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>설정 창의 되돌리기·초기화·마지막 자리가 기대는 순수 로직.</summary>
public sealed class SettingsRollbackTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wm_rollback_" + Guid.NewGuid().ToString("N"));

    public SettingsRollbackTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temp */ }
    }

    private PropertyHandler Props() => new(_dir);

    [Fact]
    public void Diff_restores_old_values_and_deletes_keys_that_did_not_exist()
    {
        PropertyHandler props = Props();
        props.SetProperty("rowHeight", "44");
        SettingsRollback rollback = SettingsRollback.Capture(props);
        Assert.Empty(rollback.Diff(props));

        props.SetProperty("rowHeight", "50");
        props.SetProperty("alarms.volume", "0.9");
        props.SetProperty("captureBackend", "npcap");

        IReadOnlyDictionary<string, string?> diff = rollback.Diff(props);
        Assert.Equal(3, diff.Count);
        Assert.Equal("44", diff["rowHeight"]);
        Assert.Null(diff["alarms.volume"]);
        Assert.Null(diff["captureBackend"]);
    }

    [Fact]
    public void Diff_never_touches_identity_positions_or_accumulated_records()
    {
        PropertyHandler props = Props();
        SettingsRollback rollback = SettingsRollback.Capture(props);
        foreach (string key in new[] { "statsConsentState", "uiX", "aether.perCharacter", "settingsTab", "buffUi.observed" })
        {
            props.SetProperty(key, "x");
        }

        Assert.Empty(rollback.Diff(props));
    }

    [Fact]
    public void Rebase_keeps_a_change_confirmed_outside_the_settings_window()
    {
        PropertyHandler props = Props();
        SettingsRollback rollback = SettingsRollback.Capture(props);
        props.SetProperty("meterScalePercent", "120");
        rollback.Rebase(props, "meterScalePercent");
        Assert.Empty(rollback.Diff(props));
    }

    /// <summary>공유 코드에서 뺀 키 중 설정 창에서 바꿀 수 있는 것은 되돌리기에 따로 들어 있어야 한다.</summary>
    [Fact]
    public void Rollback_covers_every_catalogued_setting_except_accumulated_ones()
    {
        string[] missing = SettingsKeyCatalog.All.Select(k => k.Key).Except(SettingsRollback.Keys).ToArray();
        Assert.Equal(new[] { "buffUi.observed" }, missing);
    }

    [Fact]
    public void Every_model_owned_key_reports_the_default_the_model_uses()
    {
        var settings = new MeterSettings(Props());
        string[] unknown = SettingsKeyCatalog.All
            .Where(k => !k.External && k.Key is not ("alarms.custom" or "alarms.fieldBossDisabled"))
            .Where(k => SettingsDefaults.For(settings, k.Key) is null)
            .Select(k => k.Key)
            .ToArray();
        Assert.True(unknown.Length == 0, "기본값을 모르는 키: " + string.Join(", ", unknown));
        Assert.Equal("36", settings.DefaultOf("rowHeight"));
        Assert.Equal("0.4", settings.DefaultOf("meterOpacity"));
        Assert.Equal("true", settings.DefaultOf("showServerTag"));
    }

    [Fact]
    public void Display_reset_keys_all_have_a_user_facing_label()
    {
        Assert.All(SettingsDefaults.DisplayResetKeys, k => Assert.NotNull(SettingsKeyCatalog.Find(k)));
    }

    [Theory]
    [InlineData("rowHeight", "36", false)]
    [InlineData("rowHeight", "40", true)]
    [InlineData("meterOpacity", "0.40", false)]
    [InlineData("skin", "dark", false)]
    [InlineData("skin", "light", true)]
    [InlineData("isAutoHide", "true", false)]
    public void IsModified_compares_the_value_not_the_spelling(string key, string stored, bool expected)
    {
        PropertyHandler props = Props();
        var settings = new MeterSettings(props);
        Assert.False(SettingsDefaults.IsModified(props, settings, key));
        props.SetProperty(key, stored);
        Assert.Equal(expected, SettingsDefaults.IsModified(props, settings, key));
    }

    [Fact]
    public void Theme_saved_before_newer_colours_existed_still_counts_as_default()
    {
        PropertyHandler props = Props();
        var settings = new MeterSettings(props);
        var theme = new MeterColorTheme(props);
        theme.Reset(); // 기본 팔레트 전체를 파일에 쓴다
        Assert.False(SettingsDefaults.IsModified(props, settings, "theme"));
        props.SetProperty("theme", "{}");
        Assert.False(SettingsDefaults.IsModified(props, settings, "theme"));
        theme.UserBarFrom = "#010203";
        Assert.True(SettingsDefaults.IsModified(props, settings, "theme"));
    }

    [Fact]
    public void View_state_round_trips()
    {
        PropertyHandler props = Props();
        var state = new SettingsViewState { Tab = "alarms" };
        state.SetOffset("alarms", 312.4);
        state.SetOffset("theme", 90);
        state.SetOffset("theme", 0); // 맨 위는 적지 않는다
        state.Save(props);

        SettingsViewState loaded = SettingsViewState.Load(Props());
        Assert.Equal("alarms", loaded.Tab);
        Assert.Equal(312, loaded.OffsetOf("alarms"));
        Assert.Equal(0, loaded.OffsetOf("theme"));
        Assert.Equal("alarms=312", props.GetProperty("settingsScroll"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("display=;=3;x=y;a=b=c;window=NaN;memo=-5")]
    public void View_state_survives_a_broken_value(string stored)
    {
        PropertyHandler props = Props();
        props.SetProperty("settingsScroll", stored);
        SettingsViewState loaded = SettingsViewState.Load(props);
        Assert.Null(loaded.Tab);
        Assert.All(new[] { "display", "window", "memo", "a", "x" }, t => Assert.Equal(0, loaded.OffsetOf(t)));
    }
}
