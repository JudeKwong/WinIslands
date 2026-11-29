using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>One compact hourly cell on the Weather page.</summary>
public sealed class WeatherHourViewModel
{
    public string Time { get; init; } = "";
    public string Temperature { get; init; } = "";
    public string Glyph { get; init; } = "";
    public int Code { get; init; }
    public string Precip { get; init; } = "";
    public bool HasPrecip => Precip.Length > 0;
    public bool IsNow { get; init; }
}

/// <summary>
/// Weather page (#25): a real Apple-Weather-style page inside the island.
/// Data comes from WeatherService (Open-Meteo), respects the hourly / AQI /
/// astronomy toggles, and degrades to a clear empty state when no city is set.
/// </summary>
public sealed partial class IslandViewModel
{
    private WeatherInfo? _weatherPageInfo;
    private bool _weatherPageLoading;
    private int _weatherPageVersion;
    private DateTime _weatherPageRotateAt = DateTime.MinValue;
    private string _weatherPageError = "";
    private Brush _weatherGradient = Brushes.Transparent;
    private string _weatherGradientKey = "";
    private Brush _weatherAqiBrush = Brushes.White;
    private bool _weatherPreviewInjected;

    public ObservableCollection<WeatherHourViewModel> WeatherHours { get; } = new();

    public bool IsWeatherPage => ActivePage?.Key == "Weather";
    public bool HasWeatherPageData => _weatherPageInfo is not null;
    public bool WeatherPageEmpty => !HasWeatherPageData && !_weatherPageLoading && _weatherPageError.Length == 0;
    public bool WeatherPageLoading => _weatherPageLoading;
    public bool HasWeatherHours => WeatherHours.Count > 0;
    public bool HasWeatherAqi => _settings.Current.WeatherAirQualityEnabled
        && _weatherPageInfo?.AirQualityIndex is not null;
    public bool HasWeatherAstro => _settings.Current.WeatherAstroEnabled
        && (!string.IsNullOrWhiteSpace(_weatherPageInfo?.Sunrise) || !string.IsNullOrWhiteSpace(_weatherPageInfo?.Sunset));

    public string WeatherPageCity => _weatherPageInfo?.City is { Length: > 0 } c
        ? c
        : (WeatherCityList().FirstOrDefault() ?? Localization.Get("Weather_PageNoCity"));
    public string WeatherPageTemperature => _weatherPageInfo is null ? "--" : $"{_weatherPageInfo.Temperature:0}°";
    public string WeatherPageDescription => _weatherPageInfo is null
        ? Localization.Get("Weather_PageNoCity")
        : WeatherDesc(_weatherPageInfo.Code);
    public string WeatherPageRange => _weatherPageInfo is null
        ? ""
        : $"{Localization.Get("Weather_High")}{_weatherPageInfo.High:0}°  {Localization.Get("Weather_Low")}{_weatherPageInfo.Low:0}°";
    public string WeatherPageFeels => _weatherPageInfo is null ? ""
        : $"{Localization.Get("Weather_Feels")} {_weatherPageInfo.FeelsLike:0}°";
    public string WeatherPageHumidity => _weatherPageInfo is null ? ""
        : $"{Localization.Get("Weather_Humidity")} {_weatherPageInfo.Humidity:0}%";
    public string WeatherPageWind => _weatherPageInfo is null ? ""
        : $"{Localization.Get("Weather_Wind")} {_weatherPageInfo.WindSpeed:0} km/h";
    public string WeatherPageAqiText => _weatherPageInfo?.AirQualityIndex is int aqi
        ? $"AQI {aqi} · {AqiLevel(aqi)}"
        : "";
    public string WeatherPageAqiDetail => _weatherPageInfo?.Pm25 is double pm
        ? $"PM2.5 {pm:0.#} µg/m³"
        : "";
    public Brush WeatherPageAqiBrush => _weatherAqiBrush;
    public string WeatherPageSunrise => _weatherPageInfo?.Sunrise is { Length: > 0 } s
        ? $"{Localization.Get("Weather_Sunrise")} {FormatSunTime(s)}"
        : "";
    public string WeatherPageSunset => _weatherPageInfo?.Sunset is { Length: > 0 } s
        ? $"{Localization.Get("Weather_Sunset")} {FormatSunTime(s)}"
        : "";
    public string WeatherPageUpdated => _weatherPageInfo is null
        ? ""
        : $"{Localization.Get("Weather_Updated")} {_weatherPageInfo.Updated}";
    public string WeatherPageSetupHint => WeatherCityList().Count == 0 ? Localization.Get("Weather_PageSetup") : "";
    public string WeatherPageError => _weatherPageError;
    public bool HasWeatherPageError => _weatherPageError.Length > 0;
    public Brush WeatherPageGradient => _weatherGradient;

    public AsyncRelayCommand RefreshWeatherCommand { get; private set; } = null!;
    public RelayCommand OpenWeatherSettingsCommand { get; private set; } = null!;

    /// <summary>Called from the main constructor; creates page-local commands.</summary>
    private void InitWeatherPage()
    {
        RefreshWeatherCommand = new AsyncRelayCommand(_ => RefreshWeatherPageAsync(force: true));
        OpenWeatherSettingsCommand = new RelayCommand(_ => OpenSettingsRequested?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Fetches (or reuses the cached) weather snapshot for the page.</summary>
    public async Task RefreshWeatherPageAsync(bool force = false)
    {
        if (_weatherPreviewInjected)
        {
            ApplyWeatherPageFields();
            return;
        }

        var cities = WeatherCityList();
        if (cities.Count == 0)
        {
            _weatherPageInfo = null;
            _weatherPageError = "";
            ApplyWeatherPageFields();
            return;
        }

        if (_weatherPageLoading && !force) return;
        var version = ++_weatherPageVersion;
        _weatherPageLoading = true;
        _weatherPageError = "";
        OnPropertyChanged(nameof(WeatherPageLoading));
        OnPropertyChanged(nameof(WeatherPageEmpty));

        try
        {
            var s = _settings.Current;
            var wantExtras = s.WeatherAstroEnabled || s.WeatherHourlyEnabled;
            var start = Math.Clamp(_weatherCityIndex, 0, cities.Count - 1);
            // Current city first, then up to two fallbacks. A dead network must not stall the card
            // for every configured city before the last good snapshot can be shown again.
            var attempts = Math.Min(cities.Count, 3);
            var deadline = DateTime.UtcNow.AddSeconds(20);
            WeatherInfo? info = null;
            for (var attempt = 0; attempt < attempts && DateTime.UtcNow < deadline; attempt++)
            {
                var index = (start + attempt) % cities.Count;
                try
                {
                    info = await _weather.GetWeatherAsync(cities[index], s.WeatherAirQualityEnabled, wantExtras)
                        .ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn($"Weather page fetch failed for '{cities[index]}': {ex.Message}");
                }
                if (version != _weatherPageVersion) return; // a newer request superseded this one
                if (info is not null)
                {
                    _weatherCityIndex = index;
                    break;
                }
            }

            if (info is null)
            {
                // Keep the last good snapshot instead of blanking the card: the "updated"
                // timestamp already tells the user how fresh the data is.
                if (_weatherPageInfo is null) _weatherPageError = Localization.Get("Weather_PageOffline");
            }
            else
            {
                _weatherPageInfo = info;
                RebuildWeatherHours(info);
            }
        }
        catch (Exception ex)
        {
            if (version == _weatherPageVersion && _weatherPageInfo is null)
                _weatherPageError = Localization.Get("Weather_PageOffline");
            AppLogger.Warn($"Weather page refresh failed: {ex.Message}");
        }
        finally
        {
            if (version == _weatherPageVersion)
            {
                _weatherPageRotateAt = DateTime.UtcNow.AddMinutes(1);
                _weatherPageLoading = false;
                ApplyWeatherPageFields();
            }
        }
    }

    /// <summary>
    /// Weather page visible + multiple cities: rotate the shown city once a minute, matching
    /// the compact widget rotation. Called from the 1 s widget timer.
    /// </summary>
    private void TickWeatherPageRotation()
    {
        if (!IsWeatherPage || _weatherPreviewInjected) return;
        if (DateTime.UtcNow < _weatherPageRotateAt) return;
        var cities = WeatherCityList();
        _weatherPageRotateAt = DateTime.UtcNow.AddMinutes(1);
        if (cities.Count <= 1) return;
        _weatherCityIndex = (_weatherCityIndex + 1) % cities.Count;
        _ = RefreshWeatherPageAsync(force: true);
    }

    private void RebuildWeatherHours(WeatherInfo info)
    {
        WeatherHours.Clear();
        var s = _settings.Current;
        if (s.WeatherHourlyEnabled && info.Hourly is { Count: > 0 })
        {
            var start = 0;
            var nowHour = DateTime.Now.ToString("HH:00", CultureInfo.InvariantCulture);
            for (var i = 0; i < info.Hourly.Count; i++)
                if (string.Equals(info.Hourly[i].Time, nowHour, StringComparison.Ordinal)) { start = i; break; }
            foreach (var h in info.Hourly.Skip(start).Take(8))
            {
                WeatherHours.Add(new WeatherHourViewModel
                {
                    Time = h.Time,
                    Temperature = $"{h.Temperature:0}°",
                    Glyph = WeatherEmoji(h.Code),
                    Code = h.Code,
                    Precip = h.PrecipProbability >= 20 ? $"{h.PrecipProbability}%" : "",
                    IsNow = string.Equals(h.Time, nowHour, StringComparison.Ordinal),
                });
            }
        }
        OnPropertyChanged(nameof(HasWeatherHours));
    }

    private void ApplyWeatherPageFields()
    {
        var info = _weatherPageInfo;
        var key = info is null ? "none" : $"{info.Code}|{DateTime.Now.Hour / 6}";
        if (key != _weatherGradientKey)
        {
            _weatherGradientKey = key;
            _weatherGradient = BuildWeatherGradient(info?.Code ?? -1);
        }
        if (info?.AirQualityIndex is int aqi)
            _weatherAqiBrush = MakeAqiBrush(aqi);

        OnPropertyChanged(nameof(HasWeatherPageData));
        OnPropertyChanged(nameof(WeatherPageLoading));
        OnPropertyChanged(nameof(WeatherPageEmpty));
        OnPropertyChanged(nameof(WeatherPageCity));
        OnPropertyChanged(nameof(WeatherPageTemperature));
        OnPropertyChanged(nameof(WeatherPageDescription));
        OnPropertyChanged(nameof(WeatherPageRange));
        OnPropertyChanged(nameof(WeatherPageFeels));
        OnPropertyChanged(nameof(WeatherPageHumidity));
        OnPropertyChanged(nameof(WeatherPageWind));
        OnPropertyChanged(nameof(HasWeatherAqi));
        OnPropertyChanged(nameof(WeatherPageAqiText));
        OnPropertyChanged(nameof(WeatherPageAqiDetail));
        OnPropertyChanged(nameof(WeatherPageAqiBrush));
        OnPropertyChanged(nameof(HasWeatherAstro));
        OnPropertyChanged(nameof(WeatherPageSunrise));
        OnPropertyChanged(nameof(WeatherPageSunset));
        OnPropertyChanged(nameof(WeatherPageUpdated));
        OnPropertyChanged(nameof(WeatherPageSetupHint));
        OnPropertyChanged(nameof(WeatherPageError));
        OnPropertyChanged(nameof(HasWeatherPageError));
        OnPropertyChanged(nameof(WeatherPageGradient));
    }

    /// <summary>诊断/截图专用：注入一份本地天气快照，跳过网络请求。</summary>
    public void InjectPreviewWeather(WeatherInfo info)
    {
        _weatherPreviewInjected = true;
        _weatherPageLoading = false;
        _weatherPageError = "";
        _weatherPageInfo = info;
        RebuildWeatherHours(info);
        ApplyWeatherPageFields();
    }
    /// <summary>Settings changed: re-apply toggles and refresh data while the page is visible.</summary>
    public void OnWeatherSettingsChanged()
    {
        if (!IsWeatherPage) return;
        if (_weatherPageInfo is not null)
        {
            RebuildWeatherHours(_weatherPageInfo);
            ApplyWeatherPageFields();
        }
        _ = RefreshWeatherPageAsync(force: true);
    }

    private static string FormatSunTime(string raw)
    {
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out var dt) ? dt.ToString("HH:mm") : raw;
    }

    private static string AqiLevel(int aqi) => aqi switch
    {
        <= 50 => Localization.Get("Weather_AqiGood"),
        <= 100 => Localization.Get("Weather_AqiModerate"),
        <= 150 => Localization.Get("Weather_AqiUnhealthySensitive"),
        <= 200 => Localization.Get("Weather_AqiUnhealthy"),
        <= 300 => Localization.Get("Weather_AqiVeryUnhealthy"),
        _ => Localization.Get("Weather_AqiHazardous"),
    };

    private static Brush MakeAqiBrush(int aqi)
    {
        var color = aqi switch
        {
            <= 50 => Color.FromRgb(0x34, 0xC7, 0x59),
            <= 100 => Color.FromRgb(0xFF, 0xD6, 0x0A),
            <= 150 => Color.FromRgb(0xFF, 0x9F, 0x0A),
            <= 200 => Color.FromRgb(0xFF, 0x45, 0x3A),
            <= 300 => Color.FromRgb(0xAF, 0x52, 0xDE),
            _ => Color.FromRgb(0x8B, 0x00, 0x00),
        };
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush BuildWeatherGradient(int code)
    {
        var hour = DateTime.Now.Hour;
        var night = hour < 6 || hour >= 19;
        (int R, int G, int B, int R2, int G2, int B2) c = code switch
        {
            -1 => (0x5A, 0x6B, 0x7D, 0x8C, 0x9E, 0xAE),
            0 or 1 => night ? ((byte)0x16, 0x22, 0x3A, 0x2B, 0x3F, 0x63) : ((byte)0x2F, 0x80, 0xD0, 0x7B, 0xC4, 0xF0),
            2 => night ? ((byte)0x2A, 0x33, 0x4F, 0x4A, 0x57, 0x78) : ((byte)0x5A, 0x7F, 0xA6, 0x9B, 0xB8, 0xD0),
            3 => (0x5B, 0x66, 0x72, 0x93, 0x9E, 0xA8),
            45 or 48 => (0x7C, 0x87, 0x94, 0xB4, 0xBE, 0xC8),
            51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 =>
                night ? ((byte)0x1C, 0x2A, 0x38, 0x3A, 0x56, 0x6E) : ((byte)0x33, 0x47, 0x5B, 0x5B, 0x7C, 0x99),
            71 or 73 or 75 or 77 or 85 or 86 => (0x7F, 0xA6, 0xC9, 0xD6, 0xE8, 0xF5),
            95 or 96 or 99 => (0x2B, 0x21, 0x40, 0x5A, 0x4A, 0x7A),
            _ => (0x4A, 0x6F, 0x94, 0x8A, 0xAA, 0xC6),
        };
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb((byte)c.R, (byte)c.G, (byte)c.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb((byte)c.R2, (byte)c.G2, (byte)c.B2), 1));
        brush.Freeze();
        return brush;
    }
    private static string WeatherEmoji(int code) => code switch
    {
        0 or 1 => "☀",
        2 => "🌤",
        3 => "☁",
        45 or 48 => "🌫",
        51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "🌧",
        71 or 73 or 75 or 77 or 85 or 86 => "❄",
        95 or 96 or 99 => "⛈",
        _ => "☀",
    };
}
