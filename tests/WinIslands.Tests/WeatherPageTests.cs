using System.Reflection;
using System.Windows.Threading;
using WinIslands.Services;
using WinIslands.UI;

namespace WinIslands.Tests;

/// <summary>
/// #25 多城市天气页：当前城市失败时自动回退到下一个城市、全部失败时保留旧快照，
/// 以及可见时每分钟轮换城市。
/// </summary>
public sealed class WeatherPageTests : IDisposable
{
    private readonly string _origAppData;
    private readonly SettingsService _settings = new();
    private readonly FakeWeatherService _weather = new();
    private readonly CiderMediaProvider _cider;
    private readonly MediaCoordinator _coordinator;

    public WeatherPageTests()
    {
        _origAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(Path.GetTempPath(), "WinIslandsWeatherTests-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", dir);
        Directory.CreateDirectory(dir);
        _cider = new CiderMediaProvider(_settings);
        _coordinator = new MediaCoordinator(
            _settings,
            new SmtcMediaProvider(_settings, new MediaAppRegistry()),
            _cider,
            new WindowTitleMediaProvider(),
            Dispatcher.CurrentDispatcher);
    }

    public void Dispose()
    {
        _coordinator.Dispose();
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", null);
        Environment.SetEnvironmentVariable("APPDATA", _origAppData);
    }

    [Fact]
    public async Task Weather_Page_Falls_Back_To_Next_City_When_First_Fails()
    {
        _settings.Current.WeatherCities = new List<string> { "北京", "上海" };
        _weather.Results["上海"] = Info("上海", 26);

        using var vm = CreateViewModel();
        await vm.RefreshWeatherPageAsync(force: true);

        Assert.Equal("上海", vm.WeatherPageCity);
        Assert.False(vm.HasWeatherPageError);
        Assert.True(vm.HasWeatherPageData);
        Assert.Equal(new[] { "北京", "上海" }, _weather.Calls);
    }

    [Fact]
    public async Task Weather_Page_Keeps_Last_Snapshot_When_Every_City_Fails()
    {
        _settings.Current.WeatherCities = new List<string> { "北京" };
        _weather.Results["北京"] = Info("北京", 18);

        using var vm = CreateViewModel();
        await vm.RefreshWeatherPageAsync(force: true);
        Assert.Equal("北京", vm.WeatherPageCity);

        _weather.FailAll = true;
        await vm.RefreshWeatherPageAsync(force: true);

        Assert.Equal("北京", vm.WeatherPageCity);
        Assert.True(vm.HasWeatherPageData);
        Assert.False(vm.HasWeatherPageError);
    }

    [Fact]
    public async Task Weather_Page_Shows_Offline_Error_Without_Any_Snapshot()
    {
        _settings.Current.WeatherCities = new List<string> { "北京" };
        _weather.FailAll = true;

        using var vm = CreateViewModel();
        await vm.RefreshWeatherPageAsync(force: true);

        Assert.False(vm.HasWeatherPageData);
        Assert.True(vm.HasWeatherPageError);
        Assert.Equal("北京", vm.WeatherPageCity);
    }

    [Fact]
    public void Weather_Page_Rotates_To_Next_City_After_One_Minute()
    {
        _settings.Current.PageOrder = new List<string> { "Music", "Weather" };
        _settings.Current.WeatherCities = new List<string> { "北京", "上海" };
        _weather.Results["北京"] = Info("北京", 18);
        _weather.Results["上海"] = Info("上海", 30);

        using var vm = CreateViewModel();
        var weatherPage = vm.Pages.First(p => p.Key == "Weather");
        vm.ActivatePage(weatherPage);
        Assert.Equal("北京", vm.WeatherPageCity);

        // Simulate the 1 s widget timer firing after the rotation interval elapsed.
        typeof(IslandViewModel)
            .GetField("_weatherPageRotateAt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, DateTime.UtcNow.AddMinutes(-1));
        typeof(IslandViewModel)
            .GetMethod("TickWeatherPageRotation", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, null);

        Assert.Equal("上海", vm.WeatherPageCity);
    }

    private IslandViewModel CreateViewModel() =>
        new(_coordinator, _settings, new LyricsService(_settings, _cider), weather: _weather);

    private static WeatherInfo Info(string city, double temperature) => new(
        temperature, 0, temperature, 50, 5, 0, temperature + 3, temperature - 3, "12:00", City: city);

    private sealed class FakeWeatherService : WeatherService
    {
        public Dictionary<string, WeatherInfo> Results { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool FailAll { get; set; }
        public List<string> Calls { get; } = new();

        public override Task<WeatherInfo?> GetWeatherAsync(string city, bool includeAirQuality = true, bool includeAstro = true)
        {
            Calls.Add(city);
            if (FailAll || !Results.TryGetValue(city, out var info)) return Task.FromResult<WeatherInfo?>(null);
            return Task.FromResult<WeatherInfo?>(info);
        }
    }
}
