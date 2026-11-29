namespace WinIslands.Services;

/// <summary>
/// 把用户填写的多城市字符串拆成规范列表。支持中英文逗号、顿号、分号与换行，
/// 去空白、去重（忽略大小写），供 Windows 与 macOS 共用。
/// </summary>
public static class WeatherCityList
{
    private static readonly char[] Separators = { ',', '，', '、', ';', '；', '\n', '\r' };

    public static IReadOnlyList<string> Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Array.Empty<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in value.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var city = part.Trim();
            if (city.Length == 0 || city.Length > 80) continue;
            if (seen.Add(city)) result.Add(city);
            if (result.Count >= 8) break;
        }
        return result;
    }

    /// <summary>返回列表中的下一个城市；列表为空时返回空字符串。</summary>
    public static string Next(IReadOnlyList<string> cities, int currentIndex)
    {
        if (cities.Count == 0) return "";
        var index = ((currentIndex % cities.Count) + cities.Count) % cities.Count;
        return cities[index];
    }
}
