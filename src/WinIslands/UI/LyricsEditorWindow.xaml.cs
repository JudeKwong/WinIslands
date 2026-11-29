using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 逐字歌词编辑器：导入 LRC / TTML、打点、分词、实时预览并保存回 LRC（增强逐字标签）或 TTML。
/// 保存后清空歌词缓存，正在播放的歌曲会立即重新读取。
/// </summary>
public partial class LyricsEditorWindow : Window, INotifyPropertyChanged
{
    private static readonly XNamespace Tt = "http://www.w3.org/ns/ttml";
    private static readonly XNamespace Ttm = "http://www.w3.org/ns/ttml#metadata";

    private static readonly Regex MetaRegex = new(
        @"^\[(?<tag>ti|ar|al|by|offset|length|re|ve):(?<value>.*)\]$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex LineStampRegex = new(
        @"\[(?<h>\d{1,2}:)?(?<m>\d{1,2}):(?<s>\d{1,2})(?:[.:](?<f>\d{1,3}))?\]",
        RegexOptions.Compiled);
    private static readonly Regex WordStampRegex = new(
        @"<(?<h>\d{1,2}:)?(?<m>\d{1,2}):(?<s>\d{1,2})(?:[.:](?<f>\d{1,3}))?>",
        RegexOptions.Compiled);
    private static readonly Regex TokenRegex = new(
        @"[\u4e00-\u9fff\u3040-\u30ff\uac00-\ud7af\u3400-\u4dbf]|[A-Za-z0-9]+(?:['’\-][A-Za-z0-9]+)*|[^\s]",
        RegexOptions.Compiled);

    private readonly IslandViewModel _vm;
    private readonly SettingsService _settings;
    private readonly LyricsService _lyrics;
    private readonly MediaCoordinator _media;
    private readonly DispatcherTimer _timer;
    private readonly ObservableCollection<EditableLyricLine> _lines = new();

    private string _positionText = "00:00.00";
    private double _durationSec = 1;
    private bool _updatingSlider;
    private DateTime _lastSeekAt = DateTime.MinValue;
    private string? _title;
    private string? _artist;
    private bool _subscribed;
    private bool _closing;

    public LyricsEditorWindow(IslandViewModel vm, SettingsService settings, LyricsService lyrics, MediaCoordinator media)
    {
        _vm = vm;
        _settings = settings;
        _lyrics = lyrics;
        _media = media;

        InitializeComponent();
        DataContext = this;
        LineGrid.ItemsSource = _lines;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(90),
        };
        _timer.Tick += OnTick;

        PositionSlider.ValueChanged += PositionSlider_ValueChanged;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    public string PositionText
    {
        get => _positionText;
        private set
        {
            if (string.Equals(_positionText, value, StringComparison.Ordinal)) return;
            _positionText = value;
            Raise();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _media.SnapshotChanged += OnSnapshotChanged;
            _subscribed = true;
        }
        _timer.Start();
        if (_media.Current is { } snapshot) UpdatePlayback(snapshot);
        SetStatus("就绪 · 导入 LRC/TTML，或点「载入当前歌曲歌词」开始编辑");
        UpdateLineCount();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _timer.Stop();
        if (_subscribed)
        {
            _media.SnapshotChanged -= OnSnapshotChanged;
            _subscribed = false;
        }
    }

    private void OnSnapshotChanged(object? sender, MediaSnapshot snapshot)
    {
        if (_closing) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_closing) UpdatePlayback(snapshot);
            });
            return;
        }
        UpdatePlayback(snapshot);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_closing) return;
        if (_media.Current is { } snapshot) UpdatePlayback(snapshot);
    }

    private void UpdatePlayback(MediaSnapshot snapshot)
    {
        var position = Math.Max(0, snapshot.PositionSeconds);
        _durationSec = Math.Max(0.1, snapshot.DurationSeconds);
        PositionText = FormatClock(TimeSpan.FromSeconds(position));

        if (!PositionSlider.IsMouseCaptureWithin)
        {
            _updatingSlider = true;
            try
            {
                PositionSlider.Maximum = _durationSec;
                PositionSlider.Value = Math.Clamp(position, 0, _durationSec);
            }
            finally { _updatingSlider = false; }
        }

        PlayGlyph.Text = snapshot.Status == PlaybackStatus.Playing ? "\uE769" : "\uE768";
        FollowToPosition(position);
    }

    private async void PositionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider) return;
        var now = DateTime.UtcNow;
        if (now - _lastSeekAt < TimeSpan.FromMilliseconds(160)) return;
        _lastSeekAt = now;
        try { await _media.SeekAsync(e.NewValue); }
        catch (Exception ex) { SetStatus("跳转失败：" + ex.Message); }
    }

    private void FollowToPosition(double seconds)
    {
        if (FollowCheck.IsChecked != true) return;
        if (_media.Current?.Status != PlaybackStatus.Playing) return;
        if (_lines.Count == 0) return;

        var index = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].Start.TotalSeconds <= seconds + 0.001) index = i;
            else break;
        }
        if (index < 0 || LineGrid.SelectedIndex == index) return;
        LineGrid.SelectedIndex = index;
        LineGrid.ScrollIntoView(_lines[index]);
    }

    // ---------------- Toolbar ----------------

    private async void ImportLrc_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 LRC 歌词",
            Filter = "LRC 歌词 (*.lrc)|*.lrc|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = await File.ReadAllTextAsync(dialog.FileName);
            var (lines, title, artist) = ParseEnhancedLrc(text);
            _title = string.IsNullOrWhiteSpace(title) ? _title : title;
            _artist = string.IsNullOrWhiteSpace(artist) ? _artist : artist;
            ReplaceLines(lines);
            SetStatus("已导入 LRC：" + Path.GetFileName(dialog.FileName) + " · " + lines.Count + " 行");
        }
        catch (Exception ex)
        {
            SetStatus("导入 LRC 失败：" + ex.Message);
        }
    }

    private async void ImportTtml_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 TTML 歌词",
            Filter = "TTML 歌词 (*.ttml;*.xml)|*.ttml;*.xml|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = await File.ReadAllTextAsync(dialog.FileName);
            var doc = TtmlParser.Parse(text);
            if (doc.IsEmpty)
            {
                SetStatus("TTML 中没有可用的歌词行");
                return;
            }
            ReplaceLines(FromTtml(doc));
            SetStatus("已导入 TTML：" + Path.GetFileName(dialog.FileName) + " · " + doc.Lines.Count + " 行");
        }
        catch (Exception ex)
        {
            SetStatus("导入 TTML 失败：" + ex.Message);
        }
    }

    private async void LoadCurrent_Click(object sender, RoutedEventArgs e)
    {
        var snapshot = _media.Current;
        if (snapshot is null)
        {
            SetStatus("当前没有正在播放的歌曲");
            return;
        }

        SetStatus("正在读取当前歌曲歌词…");
        try
        {
            _title = snapshot.Track.Title;
            _artist = snapshot.Track.Artist;

            var localPath = _lyrics.FindLocalLrc(snapshot.Track);
            if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
            {
                var (localLines, _, _) = ParseEnhancedLrc(await File.ReadAllTextAsync(localPath));
                if (localLines.Count > 0)
                {
                    ReplaceLines(localLines);
                    SetStatus("已载入本地歌词：" + Path.GetFileName(localPath) + " · " + localLines.Count + " 行");
                    return;
                }
            }

            var result = await _lyrics.GetLyricsAsync(snapshot);
            if (result.Ttml is { IsEmpty: false } ttml)
            {
                ReplaceLines(FromTtml(ttml));
                SetStatus("已载入逐字歌词：" + result.SourceDetail + " · " + ttml.Lines.Count + " 行");
                return;
            }
            if (!result.Document.IsEmpty)
            {
                ReplaceLines(FromLrc(result.Document));
                SetStatus("已载入歌词：" + result.SourceDetail + " · " + result.Document.Lines.Count + " 行");
                return;
            }
            SetStatus("未找到当前歌曲的歌词，可导入 LRC/TTML 后编辑");
        }
        catch (Exception ex)
        {
            SetStatus("载入歌词失败：" + ex.Message);
        }
    }

    private async void SaveLrc_Click(object sender, RoutedEventArgs e)
    {
        if (_lines.Count == 0)
        {
            SetStatus("没有可保存的歌词行");
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = "保存 LRC 歌词",
            Filter = "LRC 歌词 (*.lrc)|*.lrc",
            DefaultExt = ".lrc",
            FileName = SuggestFileName() + ".lrc",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, BuildLrcText(), new UTF8Encoding(false));
            _lyrics.ClearCache();
            SetStatus("已保存 LRC（含逐字标签）并清空缓存：" + dialog.FileName);
        }
        catch (Exception ex)
        {
            SetStatus("保存 LRC 失败：" + ex.Message);
        }
    }

    private async void SaveTtml_Click(object sender, RoutedEventArgs e)
    {
        if (_lines.Count == 0)
        {
            SetStatus("没有可保存的歌词行");
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = "保存 TTML 歌词",
            Filter = "TTML 歌词 (*.ttml)|*.ttml",
            DefaultExt = ".ttml",
            FileName = SuggestFileName() + ".ttml",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, BuildTtmlText(), new UTF8Encoding(false));
            _lyrics.ClearCache();
            SetStatus("已保存 TTML 并清空缓存：" + dialog.FileName);
        }
        catch (Exception ex)
        {
            SetStatus("保存 TTML 失败：" + ex.Message);
        }
    }

    private void ApplyOffset_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(OffsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)
            || double.IsNaN(ms) || double.IsInfinity(ms))
        {
            SetStatus("偏移必须是毫秒数字，例如 120 或 -80");
            return;
        }
        ApplyOffset(ms);
    }

    private void OffsetMinus100_Click(object sender, RoutedEventArgs e) => ApplyOffset(-100);
    private void OffsetPlus100_Click(object sender, RoutedEventArgs e) => ApplyOffset(100);

    private void ApplyOffset(double milliseconds)
    {
        if (_lines.Count == 0)
        {
            SetStatus("没有歌词行可偏移");
            return;
        }
        var delta = TimeSpan.FromMilliseconds(milliseconds);
        foreach (var line in _lines) line.Shift(delta);
        SetStatus("已整体偏移 " + milliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms");
    }

    // ---------------- Playback ----------------

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var ok = await _media.TogglePlayPauseAsync();
            if (!ok) SetStatus("当前媒体不支持播放/暂停");
        }
        catch (Exception ex)
        {
            SetStatus("播放控制失败：" + ex.Message);
        }
    }

    private void PreviewLine_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null)
        {
            SetStatus("请先选择一行歌词");
            return;
        }
        SeekTo(line.Start, "预览：" + line.Text);
    }

    private async void SeekTo(TimeSpan position, string status)
    {
        try
        {
            var ok = await _media.SeekAsync(Math.Max(0, position.TotalSeconds));
            SetStatus(ok ? status : "当前媒体不支持跳转");
        }
        catch (Exception ex)
        {
            SetStatus("跳转失败：" + ex.Message);
        }
    }

    // ---------------- Line editing ----------------

    private void TapLineStart_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null)
        {
            SetStatus("请先选择一行歌词");
            return;
        }
        var pos = CurrentPosition();
        var delta = pos - line.Start;
        line.Shift(delta);
        if (line.End is { } end && end <= line.Start) line.End = line.Start + TimeSpan.FromSeconds(2);
        SetStatus("行起点 = " + FormatLrc(line.Start) + "（逐字时间同步平移）");
    }

    private void TapLineEnd_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null)
        {
            SetStatus("请先选择一行歌词");
            return;
        }
        var pos = CurrentPosition();
        if (pos <= line.Start)
        {
            SetStatus("播放位置需要晚于该行起点 " + FormatLrc(line.Start));
            return;
        }
        line.End = pos;
        var last = line.Words.LastOrDefault();
        if (last is not null && (last.End is null || last.End > pos)) last.End = pos;
        SetStatus("行终点 = " + FormatLrc(pos));
    }

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        var start = CurrentPosition();
        var line = new EditableLyricLine { Start = start, Text = string.Empty };
        var insertAt = _lines.Count;
        for (var i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].Start > start) { insertAt = i; break; }
        }
        _lines.Insert(insertAt, line);
        LineGrid.SelectedItem = line;
        LineGrid.ScrollIntoView(line);
        UpdateLineCount();
        SetStatus("已添加歌词行，开始时间 " + FormatLrc(start));
    }

    private void DeleteLine_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null)
        {
            SetStatus("请先选择要删除的歌词行");
            return;
        }
        var index = _lines.IndexOf(line);
        _lines.Remove(line);
        if (_lines.Count > 0) LineGrid.SelectedIndex = Math.Clamp(index, 0, _lines.Count - 1);
        WordGrid.ItemsSource = null;
        SelectedLineText.Text = "未选择歌词行";
        UpdateLineCount();
        SetStatus("已删除一行歌词");
    }

    private void LineGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var line = SelectedLine();
        WordGrid.ItemsSource = line?.Words;
        SelectedLineText.Text = line is null
            ? "未选择歌词行"
            : FormatLrc(line.Start) + "  " + Truncate(line.Text, 24);
    }

    private void LineGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (SelectedLine() is { } line) SeekTo(line.Start, "预览：" + line.Text);
    }

    // ---------------- Word editing ----------------

    private void SplitWords_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null)
        {
            SetStatus("请先选择一行歌词");
            return;
        }
        var tokens = Tokenize(line.Text);
        if (tokens.Count == 0)
        {
            SetStatus("该行没有可分词的文本");
            return;
        }
        line.Words.Clear();
        var (start, end) = LineRange(line);
        var per = Math.Max(0.05, (end - start) / tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var begin = start + per * i;
            line.Words.Add(new EditableLyricWord
            {
                Begin = FromSeconds(begin),
                End = FromSeconds(begin + per),
                Text = tokens[i],
            });
        }
        WordGrid.ItemsSource = line.Words;
        SetStatus("已自动分词：" + tokens.Count + " 个，时间在整行内均分");
    }

    private void DistributeWords_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null || line.Words.Count == 0)
        {
            SetStatus("请先选择有逐字内容的歌词行并分词");
            return;
        }
        var (start, end) = LineRange(line);
        var per = Math.Max(0.01, (end - start) / line.Words.Count);
        for (var i = 0; i < line.Words.Count; i++)
        {
            line.Words[i].Begin = FromSeconds(start + per * i);
            line.Words[i].End = FromSeconds(start + per * (i + 1));
        }
        SetStatus("已在该行时间范围内均分 " + line.Words.Count + " 个词");
    }

    private void AddWord_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null)
        {
            SetStatus("请先选择一行歌词");
            return;
        }
        var (start, end) = LineRange(line);
        var begin = line.Words.LastOrDefault()?.End ?? FromSeconds(start);
        var remaining = Math.Max(0.1, end - begin.TotalSeconds);
        var word = new EditableLyricWord
        {
            Begin = begin,
            End = FromSeconds(Math.Min(end, begin.TotalSeconds + Math.Min(0.6, remaining))),
            Text = "新词",
        };
        line.Words.Add(word);
        WordGrid.ItemsSource = line.Words;
        WordGrid.SelectedItem = word;
        WordGrid.ScrollIntoView(word);
        SetStatus("已添加词，可直接修改文本并打点");
    }

    private void DeleteWord_Click(object sender, RoutedEventArgs e)
    {
        var line = SelectedLine();
        if (line is null || WordGrid.SelectedItem is not EditableLyricWord word)
        {
            SetStatus("请先在逐字列表中选择要删除的词");
            return;
        }
        line.Words.Remove(word);
        SetStatus("已删除词：" + word.Text);
    }

    private void TapWordStart_Click(object sender, RoutedEventArgs e)
    {
        if (WordGrid.SelectedItem is not EditableLyricWord word)
        {
            SetStatus("请先选择一个词");
            return;
        }
        var pos = CurrentPosition();
        word.Begin = pos;
        if (word.End is null || word.End <= pos) word.End = pos + TimeSpan.FromMilliseconds(300);
        SetStatus("词起点 = " + FormatLrc(pos));
    }

    private void TapWordEnd_Click(object sender, RoutedEventArgs e)
    {
        if (WordGrid.SelectedItem is not EditableLyricWord word)
        {
            SetStatus("请先选择一个词");
            return;
        }
        var pos = CurrentPosition();
        if (pos <= word.Begin)
        {
            SetStatus("播放位置需要晚于该词起点 " + FormatLrc(word.Begin));
            return;
        }
        word.End = pos;
        SetStatus("词终点 = " + FormatLrc(pos));
    }

    // ---------------- Parsing / model helpers ----------------

    private EditableLyricLine? SelectedLine() => LineGrid.SelectedItem as EditableLyricLine;

    private TimeSpan CurrentPosition() => TimeSpan.FromSeconds(Math.Max(0, _media.Current?.PositionSeconds ?? 0));

    private void ReplaceLines(IEnumerable<EditableLyricLine> lines)
    {
        _lines.Clear();
        foreach (var line in lines.OrderBy(l => l.Start)) _lines.Add(line);
        NormalizeLineEnds();
        UpdateLineCount();
        if (_lines.Count > 0)
        {
            LineGrid.SelectedIndex = 0;
            LineGrid.ScrollIntoView(_lines[0]);
        }
        else
        {
            WordGrid.ItemsSource = null;
            SelectedLineText.Text = "未选择歌词行";
        }
    }

    private void NormalizeLineEnds()
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (line.End is null || line.End <= line.Start)
            {
                var next = i + 1 < _lines.Count ? _lines[i + 1].Start : line.Start + TimeSpan.FromSeconds(4);
                line.End = next > line.Start ? next : line.Start + TimeSpan.FromSeconds(4);
            }

            for (var w = 0; w < line.Words.Count; w++)
            {
                var word = line.Words[w];
                if (word.End is null || word.End <= word.Begin)
                {
                    word.End = w + 1 < line.Words.Count && line.Words[w + 1].Begin > word.Begin
                        ? line.Words[w + 1].Begin
                        : (line.End is { } end && end > word.Begin ? end : word.Begin + TimeSpan.FromMilliseconds(300));
                }
            }
        }
    }

    private (double Start, double End) LineRange(EditableLyricLine line)
    {
        var start = line.Start.TotalSeconds;
        var end = line.End is { } e && e.TotalSeconds > start ? e.TotalSeconds : start + 4.0;
        return (start, end);
    }

    private void UpdateLineCount() => LineCountText.Text = _lines.Count + " 行";

    private void SetStatus(string text) => StatusText.Text = text;

    private string SuggestFileName()
    {
        var name = string.IsNullOrWhiteSpace(_title) ? "lyrics" : _title!.Trim();
        if (!string.IsNullOrWhiteSpace(_artist)) name = _artist!.Trim() + " - " + name;
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    private static string Truncate(string text, int max)
        => string.IsNullOrEmpty(text) ? "（空行）"
            : text.Length <= max ? text : text[..max] + "…";

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return tokens;
        foreach (Match match in TokenRegex.Matches(text))
        {
            if (!string.IsNullOrWhiteSpace(match.Value)) tokens.Add(match.Value);
        }
        return tokens;
    }

    private static (List<EditableLyricLine> Lines, string? Title, string? Artist) ParseEnhancedLrc(string text)
    {
        var lines = new List<EditableLyricLine>();
        string? title = null, artist = null;
        if (string.IsNullOrWhiteSpace(text)) return (lines, null, null);

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line)) continue;

            var meta = MetaRegex.Match(line);
            if (meta.Success)
            {
                var tag = meta.Groups["tag"].Value.ToLowerInvariant();
                var value = meta.Groups["value"].Value.Trim();
                if (tag == "ti") title = value;
                else if (tag == "ar") artist = value;
                continue;
            }

            var stamps = LineStampRegex.Matches(line);
            if (stamps.Count == 0) continue;

            var content = LineStampRegex.Replace(line, string.Empty).Trim();
            var wordMatches = WordStampRegex.Matches(content).Cast<Match>().ToList();
            var plain = WordStampRegex.Replace(content, string.Empty).Trim();

            var words = new List<TtmlWord>();
            if (wordMatches.Count > 0)
            {
                for (var i = 0; i < wordMatches.Count; i++)
                {
                    var m = wordMatches[i];
                    var begin = ParseStamp(m);
                    var nextBegin = i + 1 < wordMatches.Count ? ParseStamp(wordMatches[i + 1]) : (TimeSpan?)null;
                    var end = nextBegin ?? begin + TimeSpan.FromMilliseconds(300);
                    var segmentStart = m.Index + m.Length;
                    var segmentEnd = i + 1 < wordMatches.Count ? wordMatches[i + 1].Index : content.Length;
                    var wordText = content[segmentStart..segmentEnd];
                    if (string.IsNullOrEmpty(wordText)) continue;
                    words.Add(new TtmlWord(wordText, begin.TotalSeconds, Math.Max(begin.TotalSeconds + 0.001, end.TotalSeconds)));
                }
            }

            foreach (Match stamp in stamps)
            {
                var time = ParseStamp(stamp);
                var editable = new EditableLyricLine { Start = ClampTime(time), Text = plain };
                foreach (var word in words)
                {
                    editable.Words.Add(new EditableLyricWord
                    {
                        Begin = FromSeconds(word.BeginSec),
                        End = FromSeconds(word.EndSec),
                        Text = word.Text,
                    });
                }
                lines.Add(editable);
            }
        }

        lines.Sort((a, b) => a.Start.CompareTo(b.Start));
        return (lines, title, artist);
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

    private static List<EditableLyricLine> FromTtml(TtmlDocument doc)
    {
        var result = new List<EditableLyricLine>();
        foreach (var line in doc.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text) && line.Words.Count == 0) continue;
            var editable = new EditableLyricLine
            {
                Start = FromSeconds(line.BeginSec),
                End = FromSeconds(Math.Max(line.BeginSec + 0.05, line.EndSec)),
                Text = line.Text,
                Translation = line.Translation,
            };
            foreach (var word in line.Words)
            {
                if (string.IsNullOrEmpty(word.Text)) continue;
                editable.Words.Add(new EditableLyricWord
                {
                    Begin = FromSeconds(word.BeginSec),
                    End = FromSeconds(Math.Max(word.BeginSec + 0.001, word.EndSec)),
                    Text = word.Text,
                });
            }
            result.Add(editable);
        }
        return result;
    }

    private static List<EditableLyricLine> FromLrc(LrcDocument doc)
    {
        var result = new List<EditableLyricLine>();
        var pairs = LrcParser.PairLines(doc.Lines, TimeSpan.FromMilliseconds(250), enable: true);
        foreach (var pair in pairs)
        {
            result.Add(new EditableLyricLine
            {
                Start = ClampTime(pair.Main.Time),
                Text = pair.Main.Text,
                Translation = pair.Translation,
            });
        }
        return result;
    }

    private string BuildLrcText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[ti:" + (_title ?? string.Empty) + "]");
        sb.AppendLine("[ar:" + (_artist ?? string.Empty) + "]");
        sb.AppendLine("[by:WinIslands Lyrics Editor]");
        sb.AppendLine("[offset:0]");
        foreach (var line in _lines)
        {
            var stamp = "[" + FormatLrc(ClampTime(line.Start)) + "]";
            if (line.Words.Count > 0 && !string.IsNullOrWhiteSpace(line.Text))
            {
                sb.Append(stamp);
                foreach (var word in line.Words)
                {
                    if (string.IsNullOrEmpty(word.Text)) continue;
                    sb.Append('<').Append(FormatLrc(ClampTime(word.Begin))).Append('>')
                      .Append(word.Text.Replace("<", "＜").Replace(">", "＞"));
                }
                sb.AppendLine();
            }
            else
            {
                sb.AppendLine(stamp + line.Text);
            }

            if (!string.IsNullOrWhiteSpace(line.Translation))
                sb.AppendLine(stamp + line.Translation.Trim());
        }
        return sb.ToString();
    }

    private string BuildTtmlText()
    {
        var title = _title ?? "Lyrics";
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null));
        var tt = new XElement(Tt + "tt",
            new XAttribute(XNamespace.Xml + "lang", "zh"),
            new XAttribute(XNamespace.Xmlns + "ttm", Ttm.NamespaceName));
        var metadata = new XElement(Tt + "metadata",
            new XElement(Ttm + "title", title));
        tt.Add(new XElement(Tt + "head", metadata));
        var div = new XElement(Tt + "div");
        foreach (var line in _lines)
        {
                var start = ClampTime(line.Start).TotalSeconds;
                var (_, end) = LineRange(line);
                var p = new XElement(Tt + "p",
                    new XAttribute("begin", FormatTtmlTime(FromSeconds(start))),
                    new XAttribute("end", FormatTtmlTime(FromSeconds(end))),
                    new XAttribute(Ttm + "agent", "v1"));

                if (line.Words.Count > 0 && !string.IsNullOrWhiteSpace(line.Text))
                {
                    foreach (var word in line.Words)
                    {
                        if (string.IsNullOrEmpty(word.Text)) continue;
                        var wb = ClampTime(word.Begin).TotalSeconds;
                        var we = word.End is { } wend && wend.TotalSeconds > wb ? wend.TotalSeconds : end;
                        p.Add(new XElement(Tt + "span",
                            new XAttribute("begin", FormatTtmlTime(FromSeconds(wb))),
                            new XAttribute("end", FormatTtmlTime(FromSeconds(we))),
                            word.Text));
                    }
                }
                else
                {
                    p.Add(new XText(line.Text));
                }

                if (!string.IsNullOrWhiteSpace(line.Translation))
                {
                    p.Add(new XElement(Tt + "span",
                        new XAttribute(Ttm + "role", "x-translation"),
                        new XAttribute("begin", FormatTtmlTime(FromSeconds(start))),
                        new XAttribute("end", FormatTtmlTime(FromSeconds(end))),
                        line.Translation.Trim()));
                }
            div.Add(p);
        }
        tt.Add(new XElement(Tt + "body", div));
        doc.Add(tt);
        return doc.Declaration + Environment.NewLine + doc.ToString();
    }

    internal static TimeSpan ClampTime(TimeSpan value)
    {
        if (value < TimeSpan.Zero) return TimeSpan.Zero;
        if (value > TimeSpan.FromHours(24)) return TimeSpan.FromHours(24);
        return value;
    }

    internal static TimeSpan FromSeconds(double seconds)
        => ClampTime(TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, seconds) : 0));

    internal static string FormatLrc(TimeSpan value)
    {
        value = ClampTime(value);
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:00}",
            (int)value.TotalMinutes, value.Seconds, value.Milliseconds / 10);
    }

    private static string FormatClock(TimeSpan value)
        => value.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)value.TotalHours, value.Minutes, value.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:00}", (int)value.TotalMinutes, value.Seconds, value.Milliseconds / 10);

    private static string FormatTtmlTime(TimeSpan value)
    {
        value = ClampTime(value);
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}.{3:000}",
            (int)value.TotalHours, value.Minutes, value.Seconds, value.Milliseconds);
    }
}

/// <summary>编辑器中的一行歌词；时间以文本绑定，支持整体平移。</summary>
public sealed class EditableLyricLine : INotifyPropertyChanged
{
    private TimeSpan _start;
    private TimeSpan? _end;
    private string _text = string.Empty;
    private string? _translation;

    public ObservableCollection<EditableLyricWord> Words { get; } = new();

    public TimeSpan Start
    {
        get => _start;
        set
        {
            var next = LyricsEditorWindow.ClampTime(value);
            if (_start == next) return;
            _start = next;
            Raise(nameof(Start));
            Raise(nameof(StartText));
        }
    }

    public TimeSpan? End
    {
        get => _end;
        set
        {
            var next = value is { } v ? LyricsEditorWindow.ClampTime(v) : (TimeSpan?)null;
            if (_end == next) return;
            _end = next;
            Raise(nameof(End));
            Raise(nameof(EndText));
        }
    }

    public string StartText
    {
        get => LyricsEditorWindow.FormatLrc(_start);
        set
        {
            if (TryParseTime(value, out var parsed)) Start = parsed;
        }
    }

    public string EndText
    {
        get => _end is { } e ? LyricsEditorWindow.FormatLrc(e) : string.Empty;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) End = null;
            else if (TryParseTime(value, out var parsed)) End = parsed;
        }
    }

    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (_text == next) return;
            _text = next;
            Raise();
        }
    }

    public string? Translation
    {
        get => _translation;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (_translation == next) return;
            _translation = next;
            Raise();
        }
    }

    public void Shift(TimeSpan delta)
    {
        Start = Start + delta;
        if (End is { } end) End = end + delta;
        foreach (var word in Words)
        {
            word.Begin = word.Begin + delta;
            if (word.End is { } wend) word.End = wend + delta;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    internal static bool TryParseTime(string? text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().Replace(',', '.');
        var negative = s.StartsWith('-');
        if (negative) s = s[1..].Trim();

        var parts = s.Split(':');
        double seconds;
        if (parts.Length == 1)
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) return false;
        }
        else if (parts.Length == 2)
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var secs)) return false;
            seconds = minutes * 60 + secs;
        }
        else if (parts.Length == 3)
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var hours)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var secs)) return false;
            seconds = hours * 3600 + minutes * 60 + secs;
        }
        else return false;

        if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return false;
        value = LyricsEditorWindow.ClampTime(TimeSpan.FromSeconds(negative ? -seconds : seconds));
        return true;
    }
}

/// <summary>编辑器中的一个逐字时间片。</summary>
public sealed class EditableLyricWord : INotifyPropertyChanged
{
    private TimeSpan _begin;
    private TimeSpan? _end;
    private string _text = string.Empty;

    public TimeSpan Begin
    {
        get => _begin;
        set
        {
            var next = LyricsEditorWindow.ClampTime(value);
            if (_begin == next) return;
            _begin = next;
            Raise(nameof(Begin));
            Raise(nameof(BeginText));
        }
    }

    public TimeSpan? End
    {
        get => _end;
        set
        {
            var next = value is { } v ? LyricsEditorWindow.ClampTime(v) : (TimeSpan?)null;
            if (_end == next) return;
            _end = next;
            Raise(nameof(End));
            Raise(nameof(EndText));
        }
    }

    public string BeginText
    {
        get => LyricsEditorWindow.FormatLrc(_begin);
        set
        {
            if (EditableLyricLine.TryParseTime(value, out var parsed)) Begin = parsed;
        }
    }

    public string EndText
    {
        get => _end is { } e ? LyricsEditorWindow.FormatLrc(e) : string.Empty;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) End = null;
            else if (EditableLyricLine.TryParseTime(value, out var parsed)) End = parsed;
        }
    }

    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (_text == next) return;
            _text = next;
            Raise();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
