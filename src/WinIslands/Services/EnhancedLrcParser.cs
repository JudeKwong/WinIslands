using System.Globalization;
using System.Text.RegularExpressions;

namespace WinIslands.Services;

/// <summary>
/// 增强 LRC 解析器：在普通 LRC 基础上支持 &lt;mm:ss.xx&gt; 逐字标签，
/// 并同时产出 <see cref="TtmlDocument"/>，让本地逐字歌词可以驱动灵动岛卡拉OK。
/// 兼容双语 LRC：相邻且时间几乎相同的第二行视为翻译。
/// </summary>
public static class EnhancedLrcParser
{
    private static readonly Regex MetaRegex = new(
        @"^\[(?<tag>ti|ar|al|by|offset|length|re|ve):(?<value>.*)\]$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex LineStampRegex = new(
        @"\[(?<h>\d{1,2}:)?(?<m>\d{1,2}):(?<s>\d{1,2})(?:[.:](?<f>\d{1,3}))?\]",
        RegexOptions.Compiled);
    private static readonly Regex WordStampRegex = new(
        @"<(?<h>\d{1,2}:)?(?<m>\d{1,2}):(?<s>\d{1,2})(?:[.:](?<f>\d{1,3}))?>",
        RegexOptions.Compiled);

    private sealed record Entry(TimeSpan Time, string Text, List<TtmlWord> Words);

    public static (LrcDocument Document, TtmlDocument Ttml) Parse(string text)
    {
        var entries = new List<Entry>();
        string? title = null, artist = null, album = null;
        long offsetMs = 0;

        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(line)) continue;

                var meta = MetaRegex.Match(line);
                if (meta.Success)
                {
                    var tag = meta.Groups["tag"].Value.ToLowerInvariant();
                    var value = meta.Groups["value"].Value.Trim();
                    switch (tag)
                    {
                        case "ti": title = value; break;
                        case "ar": artist = value; break;
                        case "al": album = value; break;
                        case "offset":
                            long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out offsetMs);
                            break;
                    }
                    continue;
                }

                var stamps = LineStampRegex.Matches(line);
                if (stamps.Count == 0) continue;

                var content = LineStampRegex.Replace(line, string.Empty).Trim();
                var wordMatches = WordStampRegex.Matches(content).Cast<Match>().ToList();
                var plain = WordStampRegex.Replace(content, string.Empty).Trim();

                var words = new List<TtmlWord>();
                for (var i = 0; i < wordMatches.Count; i++)
                {
                    var m = wordMatches[i];
                    var begin = ParseStamp(m);
                    var segmentStart = m.Index + m.Length;
                    var segmentEnd = i + 1 < wordMatches.Count ? wordMatches[i + 1].Index : content.Length;
                    if (segmentEnd <= segmentStart) continue;
                    var wordText = content[segmentStart..segmentEnd];
                    if (string.IsNullOrEmpty(wordText)) continue;
                    var nextBegin = i + 1 < wordMatches.Count ? ParseStamp(wordMatches[i + 1]) : begin + TimeSpan.FromMilliseconds(300);
                    words.Add(new TtmlWord(wordText,
                        begin.TotalSeconds,
                        Math.Max(begin.TotalSeconds + 0.001, nextBegin.TotalSeconds)));
                }

                foreach (Match stamp in stamps)
                    entries.Add(new Entry(ParseStamp(stamp), plain, CloneWords(words)));
            }
        }

        entries.Sort((a, b) => a.Time.CompareTo(b.Time));

        var lyricLines = entries.Select(e => new LyricLine(e.Time, e.Text)).ToList();

        // 双语配对 → TtmlLine（翻译 + 逐字时间）
        var ttmlLines = new List<TtmlLine>();
        for (var i = 0; i < entries.Count; i++)
        {
            var main = entries[i];
            string? translation = null;
            if (i + 1 < entries.Count
                && entries[i + 1].Time - main.Time is { TotalMilliseconds: > -1 and <= 300 }
                && entries[i + 1].Words.Count == 0
                && !string.Equals(entries[i + 1].Text, main.Text, StringComparison.Ordinal))
            {
                translation = entries[i + 1].Text;
                i++;
            }

            var nextStart = i + 1 < entries.Count ? entries[i + 1].Time : main.Time + TimeSpan.FromSeconds(4);
            var end = nextStart > main.Time ? nextStart : main.Time + TimeSpan.FromSeconds(4);
            var words = main.Words.Count > 0 ? FixWordEnds(main.Words, main.Time.TotalSeconds, end.TotalSeconds) : main.Words;

            ttmlLines.Add(new TtmlLine(
                main.Text,
                main.Time.TotalSeconds,
                end.TotalSeconds,
                translation is null && words.Count == 0 ? Array.Empty<TtmlWord>() : words,
                translation,
                Empty: string.IsNullOrWhiteSpace(main.Text),
                IsDuet: false,
                IsBackground: false));
        }

        var document = new LrcDocument
        {
            Title = title,
            Artist = artist,
            Album = album,
            OffsetMs = offsetMs,
            Lines = lyricLines,
        };
        return (document, new TtmlDocument { Lines = ttmlLines });
    }

    private static List<TtmlWord> CloneWords(List<TtmlWord> words)
        => words.Select(w => new TtmlWord(w.Text, w.BeginSec, w.EndSec, w.IsBackground)).ToList();

    private static List<TtmlWord> FixWordEnds(List<TtmlWord> words, double lineStart, double lineEnd)
    {
        var result = new List<TtmlWord>(words.Count);
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var begin = Math.Max(lineStart, w.BeginSec);
            var next = i + 1 < words.Count ? words[i + 1].BeginSec : lineEnd;
            var end = next > begin ? next : Math.Max(begin + 0.001, lineEnd);
            result.Add(new TtmlWord(w.Text, begin, end, w.IsBackground));
        }
        return result;
    }

    private static TimeSpan ParseStamp(Match match)
    {
        var hours = match.Groups["h"].Success
            ? int.Parse(match.Groups["h"].Value.TrimEnd(':'), CultureInfo.InvariantCulture)
            : 0;
        var minutes = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture);
        var fraction = match.Groups["f"].Success ? match.Groups["f"].Value : string.Empty;
        var ms = fraction.Length == 0
            ? 0
            : (int)Math.Round(double.Parse("0." + fraction, CultureInfo.InvariantCulture) * 1000);
        return new TimeSpan(0, hours, minutes, seconds, ms);
    }
}
