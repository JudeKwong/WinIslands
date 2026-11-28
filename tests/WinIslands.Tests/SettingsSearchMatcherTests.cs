using WinIslands.UI;

namespace WinIslands.Tests;

public class SettingsSearchMatcherTests
{
    private static readonly SettingsSearchEntry[] Entries =
    {
        new(0, "通用", "开机自启", "startup autostart general"),
        new(0, "通用", "界面语言", "language general"),
        new(0, "通用", "检查更新频率", "update version"),
        new(2, "外观", "界面主题", "theme color appearance"),
        new(2, "外观", "窗口透明度", "opacity appearance"),
        new(8, "歌词", "歌词字号", "lyrics font size"),
        new(8, "歌词", "歌词滚动速度", "lyrics scroll speed"),
        new(8, "歌词", "卡拉 OK 逐字高亮", "karaoke highlight lyrics"),
        new(11, "更新", "更新", "update version"),
        new(14, "通知", "免打扰规则", "dnd do not disturb notifications"),
    };

    [Fact]
    public void Search_ChineseLabel_ReturnsMatchingEntries()
    {
        var results = SettingsSearchMatcher.Search(Entries, "歌词");

        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.Contains("歌词", r.Entry.Label + r.Entry.Aliases + r.Entry.TabTitle, StringComparison.Ordinal));
    }

    [Fact]
    public void Search_EnglishAlias_WorksWithChineseLabels()
    {
        var result = Assert.Single(SettingsSearchMatcher.Search(Entries, "theme"));

        Assert.Equal("界面主题", result.Entry.Label);
        Assert.Equal(2, result.Entry.TabIndex);
    }

    [Fact]
    public void Search_ExactLabel_RanksBeforeSubstringMatches()
    {
        var results = SettingsSearchMatcher.Search(Entries, "更新");

        Assert.NotEmpty(results);
        Assert.Equal("更新", results[0].Entry.Label);
        Assert.Equal(11, results[0].Entry.TabIndex);
    }

    [Fact]
    public void Search_MultipleTokensRequireEveryToken()
    {
        var results = SettingsSearchMatcher.Search(Entries, "歌词 字号");

        var match = Assert.Single(results);
        Assert.Equal("歌词字号", match.Entry.Label);
    }

    [Fact]
    public void Search_AliasAndTabTitleAreSearchable()
    {
        var dnd = Assert.Single(SettingsSearchMatcher.Search(Entries, "dnd"));
        var notification = SettingsSearchMatcher.Search(Entries, "通知");

        Assert.Equal("免打扰规则", dnd.Entry.Label);
        Assert.All(notification, r => Assert.Equal(14, r.Entry.TabIndex));
    }

    [Fact]
    public void Search_NoMatch_ReturnsEmpty()
    {
        Assert.Empty(SettingsSearchMatcher.Search(Entries, "不存在的设置项"));
    }

    [Fact]
    public void Search_RespectsMaxResults()
    {
        var many = Enumerable.Range(0, 30)
            .Select(i => new SettingsSearchEntry(0, "通用", "测试选项 " + i, "test option"))
            .ToArray();

        var results = SettingsSearchMatcher.Search(many, "测试", maxResults: 5);

        Assert.Equal(5, results.Count);
    }

    [Fact]
    public void Search_BlankQuery_ReturnsEmpty()
    {
        Assert.Empty(SettingsSearchMatcher.Search(Entries, "   "));
        Assert.Empty(SettingsSearchMatcher.Search(Entries, null));
    }
}
