using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class WeatherCityListTests
{
    [Fact]
    public void Parse_SplitsCommonSeparators()
    {
        var cities = WeatherCityList.Parse("上海, Beijing、Tokyo；Paris\r\nLondon");

        Assert.Equal(new[] { "上海", "Beijing", "Tokyo", "Paris", "London" }, cities);
    }

    [Fact]
    public void Parse_TrimsAndDeduplicatesIgnoringCase()
    {
        var cities = WeatherCityList.Parse(" Shanghai , shanghai ,  SHANGHAI  ");

        Assert.Single(cities);
        Assert.Equal("Shanghai", cities[0]);
    }

    [Fact]
    public void Parse_RejectsEmptyAndOverlongEntries()
    {
        var cities = WeatherCityList.Parse(",, ，、 ; " + new string('x', 81) + ",上海");

        Assert.Equal(new[] { "上海" }, cities);
    }

    [Fact]
    public void Parse_CapsAtEightCities()
    {
        var input = string.Join(",", Enumerable.Range(0, 20).Select(i => "C" + i));
        Assert.Equal(8, WeatherCityList.Parse(input).Count);
    }

    [Fact]
    public void Next_WrapsAroundAndHandlesEmptyList()
    {
        var cities = new[] { "A", "B" };

        Assert.Equal("A", WeatherCityList.Next(cities, 0));
        Assert.Equal("B", WeatherCityList.Next(cities, 1));
        Assert.Equal("A", WeatherCityList.Next(cities, 2));
        Assert.Equal("", WeatherCityList.Next(Array.Empty<string>(), 0));
    }
}
