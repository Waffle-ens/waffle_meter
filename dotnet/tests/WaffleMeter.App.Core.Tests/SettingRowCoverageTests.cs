using System.Text.RegularExpressions;
using WaffleMeter.App.Core;
using WaffleMeter.Services;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

/// <summary>설정 창 XAML 의 줄 이름표(SettingRow.Keys)와 카탈로그가 어긋나지 않는지. 이름표가 빠진 줄은 변경 표시도
/// 검색도 조용히 안 된다.</summary>
public sealed class SettingRowCoverageTests
{
    private static string[] TaggedKeys()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "WaffleMeter.App.Wpf", "SettingsWindow.xaml")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string xaml = File.ReadAllText(Path.Combine(dir.FullName, "src", "WaffleMeter.App.Wpf", "SettingsWindow.xaml"));
        return Regex.Matches(xaml, "SettingRow\\.Keys=\"([^\"]+)\"").SelectMany(m => m.Groups[1].Value.Split(',')).ToArray();
    }

    [Fact]
    public void Every_catalogued_setting_has_a_row_or_a_reason_not_to()
    {
        HashSet<string> tagged = [.. TaggedKeys()];
        Assert.DoesNotContain(SettingsKeyCatalog.All.Select(k => k.Key), k => !tagged.Contains(k) && !SettingsKeyCatalog.WithoutRow.ContainsKey(k));
        Assert.DoesNotContain(SettingsKeyCatalog.WithoutRow.Keys, k => tagged.Contains(k) || !SettingsKeyCatalog.IsKnown(k));
    }

    [Fact]
    public void Tags_name_real_settings_once()
    {
        string[] tagged = TaggedKeys();
        Assert.Equal(tagged.Distinct().Order(), tagged.Order());
        Assert.DoesNotContain(tagged, k => !SettingsRollback.Keys.Contains(k) && k != "buffUi.observed");
    }

    [Fact]
    public void Every_resettable_row_has_a_known_default()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wm-rows-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var props = new PropertyHandler(dir);
            var settings = new MeterSettings(props);
            Assert.DoesNotContain(TaggedKeys().Where(SettingsDefaults.CanReset), k => k != "theme" && SettingsDefaults.For(settings, k) is null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Lists_the_user_built_are_not_reset_from_a_row()
    {
        foreach (string key in new[] { "buffUi.hidden", "buffUi.presets", "cooldownUi.order", "alarms.custom", "hotkey" })
        {
            Assert.False(SettingsDefaults.CanReset(key));
        }
    }
}
