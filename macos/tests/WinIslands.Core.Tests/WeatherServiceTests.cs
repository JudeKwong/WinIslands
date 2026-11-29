using System.Text.Json;

using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class WeatherServiceTests
{
    [Fact]
    public void BuildHourly_ParsesTimeTemperatureCodeAndPrecipitation()
    {
        using var doc = JsonDocument.Parse("""
        {
          "hourly": {
            "time": ["2026-11-29T06:00", "2026-11-29T07:00", "2026-11-29T08:00"],
            "temperature_2m": [12.4, 13.6, 14.2],
            "weather_code": [0, 61, 3],
            "precipitation_probability": [5, 82, 24]
          }
        }
        """);

        var hours = WeatherService.BuildHourly(doc.RootElement);

        Assert.NotNull(hours);
        Assert.Equal(3, hours!.Count);
        Assert.Equal("06:00", hours[0].Time);
        Assert.Equal(12.4, hours[0].Temperature);
        Assert.Equal(0, hours[0].Code);
        Assert.Equal(5, hours[0].PrecipProbability);
        Assert.Equal(82, hours[1].PrecipProbability);
        Assert.Equal("08:00", hours[2].Time);
    }

    [Fact]
    public void BuildHourly_ClampsPrecipitationAndToleratesMissingSeries()
    {
        using var doc = JsonDocument.Parse("""
        {
          "hourly": {
            "time": ["2026-11-29T06:00", "bad"],
            "precipitation_probability": [130, -5]
          }
        }
        """);

        var hours = WeatherService.BuildHourly(doc.RootElement);

        Assert.NotNull(hours);
        Assert.Equal(2, hours!.Count);
        Assert.Equal(100, hours[0].PrecipProbability);
        Assert.Equal(0, hours[0].Temperature);
        Assert.Equal("bad", hours[1].Time);
        Assert.Equal(0, hours[1].PrecipProbability);
    }

    [Fact]
    public void BuildHourly_ReturnsNullWhenHourlyPayloadMissing()
    {
        using var doc = JsonDocument.Parse("""{"current":{"temperature_2m":20}}""");

        Assert.Null(WeatherService.BuildHourly(doc.RootElement));
    }

    [Fact]
    public void WeatherInfo_CarriesAirQualityAstronomyAndCity()
    {
        var info = new WeatherInfo(
            20, 1, 19, 55, 8, 0, 23, 14, "12:00",
            new[] { new WeatherHour(20, 1, 10, "12:00") },
            42, 18.5, "2026-11-29T06:42", "2026-11-29T16:58", "上海");

        Assert.Equal(42, info.AirQualityIndex);
        Assert.Equal(18.5, info.Pm25);
        Assert.Equal("上海", info.City);
        Assert.EndsWith("06:42", info.Sunrise);
        Assert.Single(info.Hourly!);
    }
}
