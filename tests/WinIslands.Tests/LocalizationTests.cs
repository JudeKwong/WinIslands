using WinIslands.UI;
using Xunit;

namespace WinIslands.Tests;

[CollectionDefinition("Localization", DisableParallelization = true)]
public sealed class LocalizationCollection
{
}

[Collection("Localization")]
public sealed class LocalizationTests
{
    [Theory]
    [InlineData("zh-cn", "zh-CN")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh-HK", "zh-Hant")]
    [InlineData("en", "en-US")]
    [InlineData("ja", "ja-JP")]
    [InlineData("ko-KR", "ko-KR")]
    [InlineData("fr-FR", "zh-CN")]
    public void NormalizeLanguage_MapsAliasesAndRejectsUnsupported(string input, string expected)
        => Assert.Equal(expected, Localization.NormalizeLanguage(input));

    [Fact]
    public void SupportedLanguages_IncludeAllFiveLocales()
    {
        var codes = Localization.SupportedLanguages.Select(l => l.Code).ToArray();
        Assert.Equal(new[] { "zh-CN", "zh-Hant", "en-US", "ja-JP", "ko-KR" }, codes);
    }

    [Fact]
    public void Get_UsesNativeDictionaryThenFallsBackSafely()
    {
        var original = Localization.CurrentLanguage;
        try
        {
            Localization.CurrentLanguage = "zh-Hant";
            Assert.Equal("設定", Localization.Get("Settings"));
            Assert.Equal("啟用 Cider 本機 API", Localization.Get("Cider_Enabled"));

            Localization.CurrentLanguage = "ja-JP";
            Assert.Equal("設定", Localization.Get("Settings"));
            Assert.Equal("Humidity", Localization.Get("Weather_Humidity"));

            Localization.CurrentLanguage = "ko-KR";
            Assert.Equal("설정", Localization.Get("Settings"));
            Assert.Equal("Humidity", Localization.Get("Weather_Humidity"));
            Assert.Equal("Missing_Key_For_Test", Localization.Get("Missing_Key_For_Test"));
        }
        finally
        {
            Localization.CurrentLanguage = original;
        }
    }
}