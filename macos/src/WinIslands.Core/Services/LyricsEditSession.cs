using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WinIslands.Services;

/// <summary>
/// 可编辑的逐字时间片。纯托管模型，Windows / macOS（含 Big Sur 兼容通道）共用。
/// </summary>
public sealed class EditableWord : INotifyPropertyChanged
{
    private string _text = "";
    private double _startSec;
    private double _endSec;

    public string Text
    {
        get => _text;
        set { if (_text == value) return; _text = value ?? ""; Raise(nameof(Text)); Raise(nameof(DisplayText)); }
    }

    public double StartSec
    {
        get => _startSec;
        set { var v = Math.Max(0, value); if (Math.Abs(_startSec - v) < 0.0005) return; _startSec = v; Raise(nameof(StartSec)); Raise(nameof(StartText)); Raise(nameof(DisplayText)); }
    }

    public double EndSec
    {
        get => _endSec;
        set { var v = Math.Max(0, value); if (Math.Abs(_endSec - v) < 0.0005) return; _endSec = v; Raise(nameof(EndSec)); Raise(nameof(EndText)); Raise(nameof(DisplayText)); }
    }

    public string StartText
    {
        get => LyricsTime.FormatEditable(_startSec);
        set { if (LyricsTime.TryParse(value, out var sec)) StartSec = sec; }
    }

    public string EndText
    {
        get => LyricsTime.FormatEditable(_endSec);
        set { if (LyricsTime.TryParse(value, out var sec)) EndSec = sec; }
    }

    public string DisplayText => $"{_text}  {StartText} – {EndText}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>可编辑的歌词行：文本、起止时间与逐字时间片。</summary>
public sealed class EditableLyricLine : INotifyPropertyChanged
{
    private string _text = "";
    private double _startSec;
    private double _endSec;

    public string Text
    {
        get => _text;
        set { if (_text == value) return; _text = value ?? ""; Raise(nameof(Text)); Raise(nameof(DisplayText)); }
    }

    public double StartSec
    {
        get => _startSec;
        set { var v = Math.Max(0, value); if (Math.Abs(_startSec - v) < 0.0005) return; _startSec = v; Raise(nameof(StartSec)); Raise(nameof(StartText)); Raise(nameof(DisplayText)); }
    }

    public double EndSec
    {
        get => _endSec;
        set { var v = Math.Max(0, value); if (Math.Abs(_endSec - v) < 0.0005) return; _endSec = v; Raise(nameof(EndSec)); Raise(nameof(EndText)); Raise(nameof(DisplayText)); }
    }

    public string StartText
    {
        get => LyricsTime.FormatEditable(_startSec);
        set { if (LyricsTime.TryParse(value, out var sec)) StartSec = sec; }
    }

    public string EndText
    {
        get => LyricsTime.FormatEditable(_endSec);
        set { if (LyricsTime.TryParse(value, out var sec)) EndSec = sec; }
    }

    public ObservableCollection<EditableWord> Words { get; } = new();

    public bool HasWords => Words.Count > 0;

    public string DisplayText
    {
        get
        {
            var prefix = _startSec <= 0 ? "--:--.--" : LyricsTime.FormatEditable(_startSec);
            return $"[{prefix}] {_text}";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void NotifyWordsChanged()
    {
        Raise(nameof(HasWords));
        Raise(nameof(DisplayText));
    }
}

/// <summary>格式化/解析编辑器里的时间文本（支持 mm:ss.xx、hh:mm:ss.xxx 与纯秒数）。</summary>
public static class LyricsTime
{
    public static string FormatEditable(double seconds)
    {
        seconds = Math.Max(0, seconds);
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}"
            : $"{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 10:00}";
    }

    public static string FormatLrc(double seconds)
    {
        seconds = Math.Max(0, seconds);
        var ts = TimeSpan.FromSeconds(seconds);
        return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 10:00}";
    }

    public static string FormatTtml(double seconds)
    {
        seconds = Math.Max(0, seconds);
        var ts = TimeSpan.FromSeconds(seconds);
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}";
    }

    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw))
        {
            seconds = Math.Max(0, raw);
            return true;
        }

        var parts = text.Split(':');
        try
        {
            var ts = parts.Length switch
            {
                1 => TimeSpan.FromSeconds(double.Parse(parts[0].Replace(',', '.'), CultureInfo.InvariantCulture)),
                2 => TimeSpan.FromMinutes(int.Parse(parts[0], CultureInfo.InvariantCulture))
                        + TimeSpan.FromSeconds(double.Parse(parts[1].Replace(',', '.'), CultureInfo.InvariantCulture)),
                3 => new TimeSpan(int.Parse(parts[0], CultureInfo.InvariantCulture),
                        int.Parse(parts[1], CultureInfo.InvariantCulture),
                        (int)double.Parse(parts[2].Replace(',', '.'), CultureInfo.InvariantCulture)),
                _ => TimeSpan.MinValue,
            };
            if (ts == TimeSpan.MinValue) return false;
            seconds = Math.Max(0, ts.TotalSeconds);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// 逐字歌词编辑会话：LRC / TTML 导入、打轴、逐字拆分、排序与导出。
/// 不依赖任何 UI 或 macOS 12+ API，Big Sur 兼容。
/// </summary>
public sealed class LyricsEditSession : INotifyPropertyChanged
{
    private static readonly Regex WordRegex = new(
        @"[\u3400-\u4dbf\u4e00-\u9fff]|[A-Za-z0-9]+(?:['\u2019][A-Za-z0-9]+)?|\S",
        RegexOptions.Compiled);

    private string _title = "";
    private string _artist = "";

    public ObservableCollection<EditableLyricLine> Lines { get; } = new();

    public string Title
    {
        get => _title;
        set { if (_title == value) return; _title = value ?? ""; Raise(nameof(Title)); }
    }

    public string Artist
    {
        get => _artist;
        set { if (_artist == value) return; _artist = value ?? ""; Raise(nameof(Artist)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Clear()
    {
        Lines.Clear();
        Title = "";
        Artist = "";
    }

    public void LoadPlainText(string text, double gapSeconds = 4)
    {
        Lines.Clear();
        var index = 0;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            Lines.Add(new EditableLyricLine
            {
                Text = line,
                StartSec = index * Math.Max(1, gapSeconds),
                EndSec = (index + 1) * Math.Max(1, gapSeconds),
            });
            index++;
        }
        Raise(nameof(Lines));
    }

    public void LoadLrc(string lrcText)
    {
        Lines.Clear();
        var doc = LrcParser.Parse(lrcText ?? "");
        Title = doc.Title ?? "";
        Artist = doc.Artist ?? "";
        LoadDocument(doc);
    }

    public void LoadDocument(LrcDocument doc)
    {
        Lines.Clear();
        var lines = doc.Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            var start = Math.Max(0, lines[i].Time.TotalSeconds);
            var end = i + 1 < lines.Count
                ? Math.Max(start + 0.2, lines[i + 1].Time.TotalSeconds)
                : start + 4;
            Lines.Add(new EditableLyricLine { Text = lines[i].Text, StartSec = start, EndSec = end });
        }
        Raise(nameof(Lines));
    }

    public void LoadTtml(string ttmlXml)
    {
        Lines.Clear();
        var doc = TtmlParser.Parse(ttmlXml ?? "");
        foreach (var line in doc.Lines)
        {
            var item = new EditableLyricLine
            {
                Text = line.Text,
                StartSec = Math.Max(0, line.BeginSec),
                EndSec = Math.Max(line.BeginSec + 0.2, line.EndSec),
            };
            foreach (var word in line.Words)
            {
                item.Words.Add(new EditableWord
                {
                    Text = word.Text,
                    StartSec = Math.Max(0, word.BeginSec),
                    EndSec = Math.Max(word.BeginSec + 0.05, word.EndSec),
                });
            }
            item.NotifyWordsChanged();
            Lines.Add(item);
        }
        Raise(nameof(Lines));
    }

    public EditableLyricLine AddLine(string text = "", double startSec = 0)
    {
        var line = new EditableLyricLine
        {
            Text = text,
            StartSec = Math.Max(0, startSec),
            EndSec = Math.Max(0, startSec) + 4,
        };
        Lines.Add(line);
        return line;
    }

    public void RemoveLine(int index)
    {
        if (index < 0 || index >= Lines.Count) return;
        Lines.RemoveAt(index);
    }

    /// <summary>把某行开始时间打到 <paramref name="position"/>，并同步上一行的结束时间。</summary>
    public void StampLine(int index, double position)
    {
        if (index < 0 || index >= Lines.Count) return;
        position = Math.Max(0, position);
        var line = Lines[index];
        line.StartSec = position;
        if (line.EndSec < position + 0.05) line.EndSec = position + 0.05;
        if (index > 0)
        {
            var previous = Lines[index - 1];
            previous.EndSec = Math.Max(previous.StartSec + 0.02, position);
        }
    }

    public void StampEnd(int index, double position)
    {
        if (index < 0 || index >= Lines.Count) return;
        var line = Lines[index];
        line.EndSec = Math.Max(line.StartSec + 0.02, position);
    }

    /// <summary>给一行拆出逐字时间片；已有时保留，不重复拆。</summary>
    public void SplitWords(EditableLyricLine line)
    {
        if (line is null || line.Words.Count > 0) return;
        foreach (Match match in WordRegex.Matches(line.Text ?? ""))
        {
            if (string.IsNullOrWhiteSpace(match.Value)) continue;
            line.Words.Add(new EditableWord { Text = match.Value });
        }
        DistributeWords(line);
        line.NotifyWordsChanged();
    }

    /// <summary>把行时间平均分配到逐字时间片（用于先拆字再微调）。</summary>
    public void DistributeWords(EditableLyricLine line)
    {
        if (line is null || line.Words.Count == 0) return;
        var start = Math.Max(0, line.StartSec);
        var end = Math.Max(start + 0.2, line.EndSec);
        var span = Math.Max(0.05, (end - start) / line.Words.Count);
        for (var i = 0; i < line.Words.Count; i++)
        {
            line.Words[i].StartSec = start + (span * i);
            line.Words[i].EndSec = i == line.Words.Count - 1 ? end : start + (span * (i + 1));
        }
    }

    /// <summary>逐字打轴：把第 N 个字的开始时间打到当前位置，并让上一个字在此结束。</summary>
    public void StampWord(EditableLyricLine line, int wordIndex, double position)
    {
        if (line is null || wordIndex < 0 || wordIndex >= line.Words.Count) return;
        position = Math.Max(0, position);
        var word = line.Words[wordIndex];
        word.StartSec = position;
        if (word.EndSec < position + 0.03) word.EndSec = position + 0.03;
        if (wordIndex > 0)
        {
            var previous = line.Words[wordIndex - 1];
            previous.EndSec = Math.Max(previous.StartSec + 0.02, position);
        }
        if (line.StartSec <= 0)
        {
            line.StartSec = wordIndex == 0
                ? line.Words[0].StartSec
                : line.StartSec;
        }
        line.EndSec = Math.Max(line.EndSec, word.EndSec);
        line.NotifyWordsChanged();
    }

    public void SortByTime()
    {
        var ordered = Lines.OrderBy(l => l.StartSec).ThenBy(l => l.Text).ToList();
        Lines.Clear();
        foreach (var line in ordered) Lines.Add(line);
    }

    /// <summary>修正结束时间：空/倒挂/超过下一行时自动收敛。</summary>
    public void RenumberEnds(double defaultDuration = 4)
    {
        defaultDuration = Math.Max(0.5, defaultDuration);
        for (var i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            if (line.StartSec < 0) line.StartSec = 0;
            var nextStart = i + 1 < Lines.Count ? Lines[i + 1].StartSec : double.MaxValue;
            var minimumEnd = line.StartSec + 0.1;
            if (line.EndSec < minimumEnd) line.EndSec = minimumEnd;
            if (nextStart > line.StartSec && line.EndSec > nextStart) line.EndSec = nextStart;
            if (line.EndSec <= line.StartSec) line.EndSec = line.StartSec + defaultDuration;
        }
    }

    public string ExportLrc(bool includeWords = true)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(Title)) sb.Append("[ti:").Append(Title.Trim()).Append("]\n");
        if (!string.IsNullOrWhiteSpace(Artist)) sb.Append("[ar:").Append(Artist.Trim()).Append("]\n");
        sb.Append("[by:WinIslands]\n");

        foreach (var line in Lines.OrderBy(l => l.StartSec))
        {
            sb.Append('[').Append(LyricsTime.FormatLrc(line.StartSec)).Append(']');
            if (includeWords && line.Words.Count > 0)
            {
                foreach (var word in line.Words)
                {
                    sb.Append('<').Append(LyricsTime.FormatLrc(word.StartSec)).Append('>');
                    sb.Append(word.Text);
                }
            }
            else
            {
                sb.Append(line.Text);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public string ExportTtml()
    {
        XNamespace tt = "http://www.w3.org/ns/ttml";
        var pElements = new List<XElement>();
        foreach (var line in Lines.OrderBy(l => l.StartSec))
        {
            var p = new XElement(tt + "p",
                new XAttribute("begin", LyricsTime.FormatTtml(line.StartSec)),
                new XAttribute("end", LyricsTime.FormatTtml(Math.Max(line.StartSec + 0.05, line.EndSec))));
            if (line.Words.Count > 0)
            {
                foreach (var word in line.Words)
                {
                    p.Add(new XElement(tt + "span",
                        new XAttribute("begin", LyricsTime.FormatTtml(word.StartSec)),
                        new XAttribute("end", LyricsTime.FormatTtml(Math.Max(word.StartSec + 0.02, word.EndSec))),
                        word.Text));
                }
            }
            else
            {
                p.Value = line.Text ?? "";
            }
            pElements.Add(p);
        }

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(tt + "tt",
                new XAttribute(XNamespace.Xml + "lang", "zh"),
                new XElement(tt + "head",
                    new XElement(tt + "metadata",
                        new XElement(tt + "title", Title ?? ""))),
                new XElement(tt + "body", new XElement(tt + "div", pElements))));

        var sb = new StringBuilder();
        using (var writer = new StringWriter(sb))
        {
            doc.Save(writer);
        }
        return sb.ToString();
    }

    public string ExportPlainText()
        => string.Join("\n", Lines.OrderBy(l => l.StartSec).Select(l => l.Text));

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
