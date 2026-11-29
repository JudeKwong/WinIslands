using System;

namespace WinIslands.Services;

/// <summary>WMO weather code → compact glyph used by the island widget.</summary>
public static class WeatherGlyph
{
    public static string Emoji(int code) => code switch
    {
        0 => "☀️",
        1 => "🌤️",
        2 => "⛅",
        3 => "☁️",
        45 or 48 => "🌫️",
        >= 51 and <= 57 => "🌦️",
        >= 61 and <= 67 => "🌧️",
        >= 71 and <= 77 => "🌨️",
        >= 80 and <= 82 => "🌦️",
        >= 85 and <= 86 => "🌨️",
        >= 95 and <= 99 => "⛈️",
        _ => "🌡️",
    };

    public static string Describe(int code) => code switch
    {
        0 => "晴",
        1 => "大部晴朗",
        2 => "多云",
        3 => "阴",
        45 or 48 => "雾",
        >= 51 and <= 57 => "毛毛雨",
        >= 61 and <= 67 => "雨",
        >= 71 and <= 77 => "雪",
        >= 80 and <= 82 => "阵雨",
        >= 85 and <= 86 => "阵雪",
        >= 95 and <= 99 => "雷雨",
        _ => "未知",
    };
}
