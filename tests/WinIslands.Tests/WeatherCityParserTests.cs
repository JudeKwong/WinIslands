using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>#25 multi-city weather parsing and rotation boundaries (Windows side).</summary>
public class WeatherCityParserTests
{
    [Fact]
    public void Parse_SplitsAllSupportedSeparators()
    {
        var cities = WeatherCityParser.Parse("上海, Beijing、Tokyo；Paris\r\nLondon;Osaka");
        Assert.Equal(new[] { "上海", "Beijing", "Tokyo", "Paris", "London", "Osaka" }, cities);
    }

    [Fact]
    public void Parse_TrimsDeduplicatesAndCapsAtEight()
    {
        var input = string.Join(",", Enumerable.Range(0, 20).Select(i => " C" + i + " ")) + ",c0";
        var cities = WeatherCityParser.Parse(input);
        Assert.Equal(8, cities.Count);
        Assert.Equal("C0", cities[0]);
        Assert.DoesNotContain("c0", cities.Skip(1));
    }

    [Fact]
    public void Parse_UsesFirstEntryAsPrimaryAndSkipsBlankEntries()
    {
        var cities = WeatherCityParser.Parse(" , ，主城 ,, ");
        Assert.Single(cities);
        Assert.Equal("主城", cities[0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(",,，、;;")]
    public void Parse_ReturnsEmptyForBlankInput(string? input)
    {
        Assert.Empty(WeatherCityParser.Parse(input));
    }

    [Fact]
    public void Next_RotatesAndWrapsInBothDirections()
    {
        var cities = new[] { "A", "B", "C" };
        Assert.Equal("A", WeatherCityParser.Next(cities, 0));
        Assert.Equal("B", WeatherCityParser.Next(cities, 1));
        Assert.Equal("C", WeatherCityParser.Next(cities, 2));
        Assert.Equal("A", WeatherCityParser.Next(cities, 3));
        Assert.Equal("C", WeatherCityParser.Next(cities, -1));
        Assert.Equal("B", WeatherCityParser.Next(cities, -2));
        Assert.Equal("A", WeatherCityParser.Next(cities, int.MaxValue - 1));
        Assert.Equal("", WeatherCityParser.Next(Array.Empty<string>(), 5));
    }

    [Fact]
    public void SingleCity_RotationAlwaysReturnsSameCity()
    {
        var cities = new[] { "上海" };
        for (var i = 0; i < 10; i++)
            Assert.Equal("上海", WeatherCityParser.Next(cities, i));
    }
}
