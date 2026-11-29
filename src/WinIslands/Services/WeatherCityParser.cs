namespace WinIslands.Services;

/// <summary>
/// Parses the multi-city weather setting (Windows). Mirrors the macOS
/// WinIslands.Core implementation so both platforms rotate cities identically.
/// Accepts English/Chinese commas, ideographic commas, semicolons and newlines.
/// </summary>
public static class WeatherCityParser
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

    /// <summary>Returns the city at <paramref name="currentIndex"/> with wrap-around; empty list yields "".</summary>
    public static string Next(IReadOnlyList<string> cities, int currentIndex)
    {
        if (cities.Count == 0) return "";
        var index = ((currentIndex % cities.Count) + cities.Count) % cities.Count;
        return cities[index];
    }
}
