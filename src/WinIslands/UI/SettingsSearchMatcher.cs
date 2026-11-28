namespace WinIslands.UI;

/// <summary>One searchable settings location: a page title plus a concrete setting label.</summary>
public sealed record SettingsSearchEntry(int TabIndex, string TabTitle, string Label, string Aliases = "");

/// <summary>A ranked search hit returned by <see cref="SettingsSearchMatcher"/>.</summary>
public sealed record SettingsSearchMatch(SettingsSearchEntry Entry, int Score);

/// <summary>
/// Pure search logic for the settings window. Kept UI-free so it can be covered by tests
/// and reused if the settings UI is moved to another framework.
/// </summary>
public static class SettingsSearchMatcher
{
    private static readonly char[] TokenSeparators = { ' ', '\t', '\r', '\n', '，', ',', '、', ';', '；' };

    public static IReadOnlyList<SettingsSearchMatch> Search(
        IEnumerable<SettingsSearchEntry> entries,
        string? query,
        int maxResults = 12)
    {
        var normalizedQuery = Normalize(query);
        if (normalizedQuery.Length == 0 || maxResults <= 0)
            return Array.Empty<SettingsSearchMatch>();

        var tokens = normalizedQuery.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matches = new List<SettingsSearchMatch>();

        foreach (var entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Label)) continue;
            var label = Normalize(entry.Label);
            var tab = Normalize(entry.TabTitle);
            var aliases = Normalize(entry.Aliases);
            var haystack = string.Join(' ', new[] { label, tab, aliases }.Where(s => s.Length > 0));
            if (haystack.Length == 0) continue;

            // Every token must occur somewhere in the entry. This keeps multi-word
            // searches such as "开机 自启" useful instead of matching either word alone.
            if (tokens.Any(token => haystack.IndexOf(token, StringComparison.CurrentCultureIgnoreCase) < 0))
                continue;

            var key = entry.TabIndex.ToString() + "\u001f" + label;
            if (!seen.Add(key)) continue;

            matches.Add(new SettingsSearchMatch(entry, Score(label, tab, aliases, normalizedQuery, tokens.Length)));
        }

        return matches
            .OrderByDescending(m => m.Score)
            .ThenBy(m => m.Entry.TabIndex)
            .ThenBy(m => m.Entry.Label.Length)
            .ThenBy(m => m.Entry.Label, StringComparer.CurrentCultureIgnoreCase)
            .Take(maxResults)
            .ToArray();
    }

    private static int Score(string label, string tab, string aliases, string query, int tokenCount)
    {
        var score = 0;
        if (label.Equals(query, StringComparison.CurrentCultureIgnoreCase)) score += 1000;
        else if (label.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) score += 800;
        else if (label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0) score += 600;

        if (aliases.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0) score += 300;
        if (tab.Equals(query, StringComparison.CurrentCultureIgnoreCase)) score += 400;
        else if (tab.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) score += 250;
        else if (tab.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0) score += 180;

        // Prefer shorter, more specific labels when several controls match the same token.
        score += Math.Max(0, 80 - Math.Min(80, label.Length));
        score += tokenCount * 10;
        return score;
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return string.Join(' ', value
            .Replace("&", string.Empty, StringComparison.Ordinal)
            .Replace("_", " ", StringComparison.Ordinal)
            .Trim()
            .Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries));
    }
}
