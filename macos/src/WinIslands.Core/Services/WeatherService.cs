using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace WinIslands.Services;

/// <summary>逐小时预报的一格（时间已格式化为 HH:mm）。</summary>
public sealed record WeatherHour(double Temperature, int Code, int PrecipProbability, string Time);

/// <summary>一次天气快照（Open-Meteo 数据，纯数值不含单位，展示文案由 UI 层本地化）。</summary>
public sealed record WeatherInfo(
    double Temperature, int Code, double FeelsLike, double Humidity,
    double WindSpeed, double Precipitation, double High, double Low, string Updated,
    IReadOnlyList<WeatherHour>? Hourly = null,
    int? AirQualityIndex = null,
    double? Pm25 = null,
    string? Sunrise = null,
    string? Sunset = null,
    string? City = null);

/// <summary>
/// 天气组件数据源：Open-Meteo（免费、无需 API Key、无账号）。
/// 地理编码 → 当前天气 + 今日高低 + 逐小时 + 日出日落，另取空气质量（AQI / PM2.5）。
/// 每个城市独立缓存 10 分钟，失败按城市指数退避（429 单独加长）。
/// 仅在用户开启“显示天气”并填写城市时才会联网。
/// </summary>
public sealed class WeatherService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, FailState> _fails = new(StringComparer.OrdinalIgnoreCase);
    private const int CacheMinutes = 10;
    // 失败冷却：限流/断网时避免每 60s 重复重试刷屏（指数退避）
    private const int FailBaseCooldownSec = 60;
    private const int RateLimitCooldownSec = 600;
    private const int MaxCooldownSec = 1800;

    private sealed record CacheEntry(WeatherInfo Info, DateTime AtUtc, bool WithAirQuality, bool WithAstro, bool WithHourly);
    private sealed class FailState
    {
        public DateTime UntilUtc;
        public int Consecutive;
    }

    public async Task<WeatherInfo?> GetWeatherAsync(
        string city, bool includeAirQuality = true, bool includeAstro = true, bool includeHourly = true)
    {
        if (string.IsNullOrWhiteSpace(city)) return null;
        city = city.Trim();

        if (_fails.TryGetValue(city, out var fail) && DateTime.UtcNow < fail.UntilUtc)
            return _cache.TryGetValue(city, out var old) ? old.Info : null;

        if (_cache.TryGetValue(city, out var cached)
            && DateTime.UtcNow - cached.AtUtc < TimeSpan.FromMinutes(CacheMinutes)
            && (!includeAirQuality || cached.WithAirQuality)
            && (!includeAstro || cached.WithAstro)
            && (!includeHourly || cached.WithHourly))
            return cached.Info;

        try
        {
            // 1) 地理编码（Open-Meteo geocoding，免费）
            var geoUrl = "https://geocoding-api.open-meteo.com/v1/search?name="
                + Uri.EscapeDataString(city) + "&count=1&language=zh";
            using var geoDoc = JsonDocument.Parse(await _http.GetStringAsync(geoUrl).ConfigureAwait(false));
            if (!geoDoc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                return null;
            var first = results[0];
            var lat = first.GetProperty("latitude").GetDouble();
            var lon = first.GetProperty("longitude").GetDouble();
            var displayCity = first.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : city;

            // 2) 当前天气、今日高低温、逐小时、日出日落
            var wUrl = "https://api.open-meteo.com/v1/forecast?latitude="
                + lat.ToString(CultureInfo.InvariantCulture)
                + "&longitude=" + lon.ToString(CultureInfo.InvariantCulture)
                + "&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m,precipitation"
                + "&hourly=temperature_2m,weather_code,precipitation_probability"
                + "&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset"
                + "&timezone=auto&forecast_days=2";
            using var wDoc = JsonDocument.Parse(await _http.GetStringAsync(wUrl).ConfigureAwait(false));
            var rootEl = wDoc.RootElement;
            var current = rootEl.GetProperty("current");
            var temp = current.GetProperty("temperature_2m").GetDouble();
            var code = TryInt(current, "weather_code", 0);
            var feels = TryDouble(current, "apparent_temperature", temp);
            var hum = TryDouble(current, "relative_humidity_2m", 0);
            var wind = TryDouble(current, "wind_speed_10m", 0);
            var precip = TryDouble(current, "precipitation", 0);

            double high = temp, low = temp;
            string? sunrise = null, sunset = null;
            if (rootEl.TryGetProperty("daily", out var daily))
            {
                high = FirstDouble(daily, "temperature_2m_max", high);
                low = FirstDouble(daily, "temperature_2m_min", low);
                if (includeAstro)
                {
                    sunrise = FirstString(daily, "sunrise");
                    sunset = FirstString(daily, "sunset");
                }
            }

            int? aqi = null;
            double? pm25 = null;
            if (includeAirQuality) (aqi, pm25) = await TryAirQualityAsync(lat, lon).ConfigureAwait(false);

            var hourly = includeHourly ? BuildHourly(rootEl) : null;
            var info = new WeatherInfo(
                temp, code, feels, hum, wind, precip, high, low,
                DateTime.Now.ToString("HH:mm"), hourly, aqi, pm25, sunrise, sunset, displayCity);

            _cache[city] = new CacheEntry(info, DateTime.UtcNow, includeAirQuality, includeAstro, includeHourly);
            _fails.TryRemove(city, out _);
            return info;
        }
        catch (Exception ex)
        {
            // 指数退避冷却：429 限流 10 分钟起，一般失败 1 分钟起，连续失败翻倍，上限 30 分钟
            var rateLimited = ex is HttpRequestException hre
                              && hre.StatusCode == System.Net.HttpStatusCode.TooManyRequests;
            _fails.AddOrUpdate(city, _ => new FailState
            {
                Consecutive = 1,
                UntilUtc = DateTime.UtcNow.AddSeconds(rateLimited ? RateLimitCooldownSec : FailBaseCooldownSec),
            }, (_, state) =>
            {
                state.Consecutive = Math.Min(state.Consecutive + 1, 8);
                var baseSec = rateLimited ? RateLimitCooldownSec : FailBaseCooldownSec;
                var cooldown = Math.Min(MaxCooldownSec, baseSec * (1 << (state.Consecutive - 1)));
                state.UntilUtc = DateTime.UtcNow.AddSeconds(cooldown);
                return state;
            });
            var cooldownSeconds = _fails.TryGetValue(city, out var currentFail)
                ? Math.Max(0, (int)Math.Ceiling((currentFail.UntilUtc - DateTime.UtcNow).TotalSeconds))
                : FailBaseCooldownSec;
            AppLogger.Warn($"Weather fetch failed{(rateLimited ? " (429 rate limited)" : "")}: {ex.Message}; retry in {cooldownSeconds}s");
            return _cache.TryGetValue(city, out var stale) ? stale.Info : null;
        }
    }

    private async Task<(int? Aqi, double? Pm25)> TryAirQualityAsync(double lat, double lon)
    {
        try
        {
            var url = "https://air-quality-api.open-meteo.com/v1/air-quality?latitude="
                + lat.ToString(CultureInfo.InvariantCulture)
                + "&longitude=" + lon.ToString(CultureInfo.InvariantCulture)
                + "&current=us_aqi,pm2_5&timezone=auto";
            using var doc = JsonDocument.Parse(await _http.GetStringAsync(url).ConfigureAwait(false));
            if (!doc.RootElement.TryGetProperty("current", out var cur)) return (null, null);
            int? aqi = cur.TryGetProperty("us_aqi", out var a) && a.ValueKind == JsonValueKind.Number
                ? (int)Math.Round(a.GetDouble())
                : null;
            double? pm = cur.TryGetProperty("pm2_5", out var p) && p.ValueKind == JsonValueKind.Number
                ? Math.Round(p.GetDouble(), 1)
                : null;
            return (aqi, pm);
        }
        catch (Exception ex)
        {
            // 空气质量是附加信息；失败不影响当前天气展示。
            AppLogger.Warn($"Air quality fetch failed: {ex.Message}");
            return (null, null);
        }
    }

    internal static IReadOnlyList<WeatherHour>? BuildHourly(JsonElement root)
    {
        if (!root.TryGetProperty("hourly", out var hourly)
            || !hourly.TryGetProperty("time", out var times)
            || times.ValueKind != JsonValueKind.Array)
            return null;

        var temps = hourly.TryGetProperty("temperature_2m", out var t) ? t : default;
        var codes = hourly.TryGetProperty("weather_code", out var c) ? c : default;
        var pops = hourly.TryGetProperty("precipitation_probability", out var p) ? p : default;

        var list = new List<WeatherHour>();
        var count = times.GetArrayLength();
        for (var i = 0; i < count; i++)
        {
            var raw = times[i].GetString();
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var time = DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt.ToString("HH:mm")
                : raw.Length >= 16 ? raw.Substring(11, 5) : raw;
            var temp = temps.ValueKind == JsonValueKind.Array && i < temps.GetArrayLength()
                ? temps[i].GetDouble()
                : 0;
            var code = codes.ValueKind == JsonValueKind.Array && i < codes.GetArrayLength()
                ? codes[i].GetInt32()
                : 0;
            var pop = pops.ValueKind == JsonValueKind.Array && i < pops.GetArrayLength()
                ? (int)Math.Round(pops[i].GetDouble())
                : 0;
            list.Add(new WeatherHour(temp, code, Math.Clamp(pop, 0, 100), time));
        }
        return list;
    }

    private static double FirstDouble(JsonElement element, string name, double fallback)
    {
        if (!element.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
            return fallback;
        var first = arr[0];
        return first.ValueKind == JsonValueKind.Number ? first.GetDouble() : fallback;
    }

    private static string? FirstString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
            return null;
        var first = arr[0];
        return first.ValueKind == JsonValueKind.String ? first.GetString() : null;
    }

    private static int TryInt(JsonElement el, string name, int fallback)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;

    private static double TryDouble(JsonElement el, string name, double fallback)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public void Dispose() => _http.Dispose();
}
