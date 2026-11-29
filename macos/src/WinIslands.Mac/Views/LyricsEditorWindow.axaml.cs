using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WinIslands.Mac.Services;
using WinIslands.Mac.UI;
using WinIslands.Services;

namespace WinIslands.Mac.Views;

/// <summary>
/// macOS 逐字歌词编辑器：导入 LRC/TTML/纯文本、逐行与逐字打轴、实时预览，
/// 并保存为增强 LRC 或 TTML。全部基于 Avalonia 11 / .NET 7 可用 API，兼容 macOS 11。
/// </summary>
public partial class LyricsEditorWindow : Window
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private static readonly IBrush SungBrush = new SolidColorBrush(Color.Parse("#2AA5A0"));
    private static readonly IBrush UnsungBrush = new SolidColorBrush(Color.Parse("#8A8A8E"));

    private readonly SettingsService _settings;
    private readonly MacMediaCoordinator _media;
    private readonly Action? _lyricsSaved;
    private readonly LyricsEditSession _session = new();
    private readonly DispatcherTimer _timer;

    private ListBox? _lineList, _wordList;
    private TextBox? _titleBox, _artistBox, _lineTextBox, _lineStartBox, _lineEndBox;
    private TextBlock? _mediaInfoText, _positionText, _durationText, _statusText,
        _lineCountText, _previewCurrent, _previewNext, _wordHintText;
    private Slider? _positionSlider;
    private Button? _removeLineButton, _stampWordButton, _stampNextWordButton,
        _splitWordsButton, _evenWordsButton, _clearWordsButton;

    private EditableLyricLine? _selectedLine;
    private bool _syncing;
    private DateTime _lastSeekAt = DateTime.MinValue;

    public LyricsEditorWindow(SettingsService settings, MacMediaCoordinator media, Action? lyricsSaved = null)
    {
        _settings = settings;
        _media = media;
        _lyricsSaved = lyricsSaved;
        InitializeComponent();

        // 屏幕阅读器名称（模板内元素在加载完成后再补一次）。
        Accessibility.Apply(this);
        Loaded += (_, _) => Accessibility.Apply(this);

        _lineList = this.FindControl<ListBox>("LineList");
        _wordList = this.FindControl<ListBox>("WordList");
        _titleBox = this.FindControl<TextBox>("TitleBox");
        _artistBox = this.FindControl<TextBox>("ArtistBox");
        _lineTextBox = this.FindControl<TextBox>("LineTextBox");
        _lineStartBox = this.FindControl<TextBox>("LineStartBox");
        _lineEndBox = this.FindControl<TextBox>("LineEndBox");
        _mediaInfoText = this.FindControl<TextBlock>("MediaInfoText");
        _positionText = this.FindControl<TextBlock>("PositionText");
        _durationText = this.FindControl<TextBlock>("DurationText");
        _statusText = this.FindControl<TextBlock>("StatusText");
        _lineCountText = this.FindControl<TextBlock>("LineCountText");
        _previewCurrent = this.FindControl<TextBlock>("PreviewCurrent");
        _previewNext = this.FindControl<TextBlock>("PreviewNext");
        _wordHintText = this.FindControl<TextBlock>("WordHintText");
        _positionSlider = this.FindControl<Slider>("PositionSlider");
        _removeLineButton = this.FindControl<Button>("RemoveLineButton");
        _stampWordButton = this.FindControl<Button>("StampWordButton");
        _stampNextWordButton = this.FindControl<Button>("StampNextWordButton");
        _splitWordsButton = this.FindControl<Button>("SplitWordsButton");
        _evenWordsButton = this.FindControl<Button>("EvenWordsButton");
        _clearWordsButton = this.FindControl<Button>("ClearWordsButton");

        if (_lineList is not null)
        {
            _lineList.ItemsSource = _session.Lines;
            _lineList.SelectionChanged += (_, _) =>
            {
                if (_syncing) return;
                SelectLine(_lineList.SelectedIndex);
            };
        }
        if (_wordList is not null) _wordList.SelectionChanged += (_, _) => UpdateWordHint();

        WireButton("ImportButton", async () => await ImportAsync());
        WireButton("SaveLrcButton", async () => await ExportAsync("lrc"));
        WireButton("SaveTtmlButton", async () => await ExportAsync("ttml"));
        WireButton("SaveTextButton", async () => await ExportAsync("txt"));
        WireButton("SaveToFolderButton", async () => await SaveToLyricsFolderAsync());
        WireButton("OpenFolderButton", OpenLyricsFolder);
        WireButton("SortButton", () =>
        {
            _session.SortByTime();
            _session.RenumberEnds();
            SelectLine(_lineList?.SelectedIndex ?? 0);
            SetStatus("已按开始时间排序，并修正重叠的结束时间。");
        });
        WireButton("FixButton", () =>
        {
            _session.RenumberEnds();
            SelectLine(_lineList?.SelectedIndex ?? 0);
            SetStatus("已修正非法或重叠的结束时间。");
        });
        WireButton("AddLineButton", () =>
        {
            var line = _session.AddLine("新歌词", CurrentPosition);
            SelectLine(_session.Lines.Count - 1);
            UpdateLineCount();
            _lineTextBox?.Focus();
            SetStatus($"已新增第 {_session.Lines.Count} 行，开始时间跟随当前位置。");
        });
        WireButton("RemoveLineButton", RemoveSelectedLine);
        WireButton("StampLineStartButton", StampLineStart);
        WireButton("StampLineEndButton", StampLineEnd);
        WireButton("SplitWordsButton", () =>
        {
            if (_selectedLine is null) return;
            var before = _selectedLine.Words.Count;
            _session.SplitWords(_selectedLine);
            UpdateWordHint();
            if (_selectedLine.Words.Count > 0) _wordList!.SelectedIndex = 0;
            SetStatus(before == 0 && _selectedLine.Words.Count > 0
                ? $"已拆分为 {_selectedLine.Words.Count} 个逐字时间片，并均分当前行时长。"
                : "该行已有逐字时间片；如需重新拆分请先点“清除逐字”。");
        });
        WireButton("EvenWordsButton", () =>
        {
            if (_selectedLine is null) return;
            _session.DistributeWords(_selectedLine);
            UpdateWordHint();
            SetStatus("已按当前行的起止时间均分所有逐字时间片。");
        });
        WireButton("ClearWordsButton", () =>
        {
            if (_selectedLine is null) return;
            _selectedLine.Words.Clear();
            _selectedLine.NotifyWordsChanged();
            UpdateWordHint();
            SetStatus("已清除该行的逐字时间片。");
        });
        WireButton("StampWordButton", () => StampWord(0));
        WireButton("StampNextWordButton", () => StampWord(1));
        WireButton("SeekBackButton", async () => await SeekRelativeAsync(-1));
        WireButton("SeekForwardButton", async () => await SeekRelativeAsync(1));
        WireButton("PlayPauseButton", async () =>
        {
            await _media.TogglePlayPauseAsync();
            _ = _media.RefreshNowAsync();
        });
        WireButton("PrevButton", async () => { await _media.PreviousAsync(); _ = _media.RefreshNowAsync(); });
        WireButton("NextButton", async () => { await _media.NextAsync(); _ = _media.RefreshNowAsync(); });

        if (_titleBox is not null)
            _titleBox.TextChanged += (_, _) => { if (!_syncing) _session.Title = _titleBox.Text ?? ""; };
        if (_artistBox is not null)
            _artistBox.TextChanged += (_, _) => { if (!_syncing) _session.Artist = _artistBox.Text ?? ""; };
        if (_lineTextBox is not null)
            _lineTextBox.TextChanged += (_, _) =>
            {
                if (_syncing || _selectedLine is null) return;
                _selectedLine.Text = _lineTextBox.Text ?? "";
            };
        if (_lineStartBox is not null)
        {
            _lineStartBox.LostFocus += (_, _) => ApplyLineStart();
            _lineStartBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyLineStart(); e.Handled = true; } };
        }
        if (_lineEndBox is not null)
        {
            _lineEndBox.LostFocus += (_, _) => ApplyLineEnd();
            _lineEndBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyLineEnd(); e.Handled = true; } };
        }
        if (_positionSlider is not null)
            _positionSlider.ValueChanged += (_, _) =>
            {
                if (_syncing || _positionSlider is null) return;
                var now = DateTime.UtcNow;
                if ((now - _lastSeekAt).TotalMilliseconds < 220) return;
                _lastSeekAt = now;
                _ = _media.SeekAsync(_positionSlider.Value);
            };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _timer.Tick += (_, _) => OnTick();
        Opened += (_, _) =>
        {
            FillFromCurrentMedia();
            UpdateLineCount();
            UpdateMediaInfo();
            SelectLine(_session.Lines.Count > 0 ? 0 : -1);
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
        KeyDown += OnEditorKeyDown;
    }

    private void WireButton(string name, Action action)
    {
        var button = this.FindControl<Button>(name);
        if (button is not null) button.Click += (_, _) => action();
    }

    private void WireButton(string name, Func<Task> action)
    {
        var button = this.FindControl<Button>(name);
        if (button is not null) button.Click += async (_, _) => await action();
    }

    private double CurrentPosition
    {
        get
        {
            var snapshot = _media.Current;
            if (snapshot is null) return 0;
            var pos = snapshot.PositionSeconds;
            if (snapshot.Status == PlaybackStatus.Playing)
                pos += (DateTimeOffset.Now - snapshot.UpdatedAt).TotalSeconds;
            var duration = snapshot.DurationSeconds;
            if (duration > 0) pos = Math.Min(pos, duration);
            return Math.Max(0, pos);
        }
    }

    private void OnTick()
    {
        var snapshot = _media.Current;
        var position = CurrentPosition;
        var duration = snapshot?.DurationSeconds ?? 0;
        if (_positionSlider is not null)
        {
            _syncing = true;
            _positionSlider.Maximum = Math.Max(1, duration);
            _positionSlider.Value = Math.Min(position, _positionSlider.Maximum);
            _syncing = false;
        }
        if (_positionText is not null) _positionText.Text = LyricsTime.FormatEditable(position);
        if (_durationText is not null) _durationText.Text = LyricsTime.FormatEditable(duration);
        UpdateMediaInfo();
        UpdatePreview(position);
    }

    private void UpdateMediaInfo()
    {
        if (_mediaInfoText is null) return;
        var snapshot = _media.Current;
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.Track.Title))
            _mediaInfoText.Text = "未检测到正在播放的媒体（仍可导入、编辑与导出）";
        else
            _mediaInfoText.Text = $"{snapshot.Track.Title} — {snapshot.Track.Artist}";
    }

    private void FillFromCurrentMedia()
    {
        var snapshot = _media.Current;
        if (snapshot is null) return;
        if (string.IsNullOrWhiteSpace(_session.Title)) _session.Title = snapshot.Track.Title;
        if (string.IsNullOrWhiteSpace(_session.Artist)) _session.Artist = snapshot.Track.Artist;
        _syncing = true;
        if (_titleBox is not null) _titleBox.Text = _session.Title;
        if (_artistBox is not null) _artistBox.Text = _session.Artist;
        _syncing = false;
    }

    private void SelectLine(int index)
    {
        if (index >= 0 && index < _session.Lines.Count)
        {
            _selectedLine = _session.Lines[index];
            _syncing = true;
            if (_lineList is not null && _lineList.SelectedIndex != index) _lineList.SelectedIndex = index;
            if (_lineTextBox is not null) _lineTextBox.Text = _selectedLine.Text;
            if (_lineStartBox is not null) _lineStartBox.Text = LyricsTime.FormatEditable(_selectedLine.StartSec);
            if (_lineEndBox is not null) _lineEndBox.Text = LyricsTime.FormatEditable(_selectedLine.EndSec);
            _syncing = false;
            if (_wordList is not null)
            {
                _wordList.ItemsSource = _selectedLine.Words;
                _wordList.SelectedIndex = _selectedLine.Words.Count > 0 ? 0 : -1;
            }
        }
        else
        {
            _selectedLine = null;
            _syncing = true;
            if (_lineTextBox is not null) _lineTextBox.Text = "";
            if (_lineStartBox is not null) _lineStartBox.Text = "";
            if (_lineEndBox is not null) _lineEndBox.Text = "";
            _syncing = false;
            if (_wordList is not null)
            {
                _wordList.ItemsSource = null;
                _wordList.SelectedIndex = -1;
            }
        }
        UpdateWordHint();
        UpdatePreview(CurrentPosition);
    }

    private void UpdateWordHint()
    {
        var hasLine = _selectedLine is not null;
        if (_removeLineButton is not null) _removeLineButton.IsEnabled = hasLine;
        if (_splitWordsButton is not null) _splitWordsButton.IsEnabled = hasLine;
        if (_evenWordsButton is not null) _evenWordsButton.IsEnabled = hasLine;
        if (_clearWordsButton is not null) _clearWordsButton.IsEnabled = hasLine;
        var wordIndex = _wordList?.SelectedIndex ?? -1;
        var count = _selectedLine?.Words.Count ?? 0;
        if (_stampWordButton is not null) _stampWordButton.IsEnabled = wordIndex >= 0;
        if (_stampNextWordButton is not null) _stampNextWordButton.IsEnabled = wordIndex >= 0 && wordIndex + 1 < count;
        if (_wordHintText is null) return;
        _wordHintText.Text = !hasLine
            ? "未选中行"
            : count == 0
                ? "该行还没有逐字时间片，先点“拆分逐字”。"
                : wordIndex >= 0
                    ? $"已选第 {wordIndex + 1} / {count} 个字"
                    : $"共 {count} 个逐字时间片";
    }

    private void UpdatePreview(double position)
    {
        if (_previewCurrent is null) return;
        if (_session.Lines.Count == 0)
        {
            _previewCurrent.Inlines?.Clear();
            _previewCurrent.Text = "（导入歌词或新增一行开始）";
            if (_previewNext is not null) _previewNext.Text = "";
            return;
        }

        var index = -1;
        var bestStart = -1.0;
        for (var i = 0; i < _session.Lines.Count; i++)
        {
            var line = _session.Lines[i];
            if (line.StartSec <= position + 0.0005 && line.StartSec >= bestStart)
            {
                index = i;
                bestStart = line.StartSec;
            }
        }
        if (index < 0) index = 0;

        var active = _session.Lines[index];
        if (_previewCurrent.Inlines is null)
        {
            _previewCurrent.Text = active.Text ?? "";
        }
        else
        {
            _previewCurrent.Inlines.Clear();
            if (active.Words.Count > 0)
            {
                for (var i = 0; i < active.Words.Count; i++)
                {
                    var word = active.Words[i];
                    if (i > 0 && NeedsSpace(active.Words[i - 1].Text, word.Text))
                    {
                        _previewCurrent.Inlines.Add(new Run { Text = " " });
                    }
                    _previewCurrent.Inlines.Add(new Run
                    {
                        Text = word.Text,
                        Foreground = position + 0.0005 >= word.StartSec ? SungBrush : UnsungBrush,
                    });
                }
            }
            else
            {
                _previewCurrent.Inlines.Add(new Run { Text = active.Text ?? "" });
            }
        }
        if (_previewNext is not null)
            _previewNext.Text = index + 1 < _session.Lines.Count
                ? _session.Lines[index + 1].Text
                : "";
    }

    private static bool NeedsSpace(string? left, string? right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return false;
        return IsAsciiWordChar(left[^1]) && IsAsciiWordChar(right[0]);
    }

    private static bool IsAsciiWordChar(char c) =>
        (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private void ApplyLineStart()
    {
        if (_syncing || _selectedLine is null) return;
        if (LyricsTime.TryParse(_lineStartBox?.Text, out var seconds))
        {
            _selectedLine.StartSec = seconds;
            _syncing = true;
            if (_lineStartBox is not null) _lineStartBox.Text = LyricsTime.FormatEditable(seconds);
            _syncing = false;
            SetStatus($"第 {(_lineList?.SelectedIndex ?? 0) + 1} 行开始时间：{LyricsTime.FormatEditable(seconds)}");
        }
        else
        {
            _syncing = true;
            if (_lineStartBox is not null) _lineStartBox.Text = LyricsTime.FormatEditable(_selectedLine.StartSec);
            _syncing = false;
        }
    }

    private void ApplyLineEnd()
    {
        if (_syncing || _selectedLine is null) return;
        if (LyricsTime.TryParse(_lineEndBox?.Text, out var seconds))
        {
            _selectedLine.EndSec = seconds;
            _syncing = true;
            if (_lineEndBox is not null) _lineEndBox.Text = LyricsTime.FormatEditable(seconds);
            _syncing = false;
            SetStatus($"第 {(_lineList?.SelectedIndex ?? 0) + 1} 行结束时间：{LyricsTime.FormatEditable(seconds)}");
        }
        else
        {
            _syncing = true;
            if (_lineEndBox is not null) _lineEndBox.Text = LyricsTime.FormatEditable(_selectedLine.EndSec);
            _syncing = false;
        }
    }

    private void StampLineStart()
    {
        if (_selectedLine is null || _lineList is null) return;
        var index = _lineList.SelectedIndex;
        var position = CurrentPosition;
        _session.StampLine(index, position);
        _syncing = true;
        if (_lineStartBox is not null) _lineStartBox.Text = LyricsTime.FormatEditable(_selectedLine.StartSec);
        if (_lineEndBox is not null) _lineEndBox.Text = LyricsTime.FormatEditable(_selectedLine.EndSec);
        _syncing = false;
        SetStatus($"第 {index + 1} 行开始 = {LyricsTime.FormatEditable(position)}");
    }

    private void StampLineEnd()
    {
        if (_selectedLine is null || _lineList is null) return;
        var index = _lineList.SelectedIndex;
        var position = CurrentPosition;
        _session.StampEnd(index, position);
        _syncing = true;
        if (_lineEndBox is not null) _lineEndBox.Text = LyricsTime.FormatEditable(_selectedLine.EndSec);
        _syncing = false;
        SetStatus($"第 {index + 1} 行结束 = {LyricsTime.FormatEditable(position)}");
    }

    private void StampWord(int offset)
    {
        if (_selectedLine is null || _wordList is null) return;
        var index = _wordList.SelectedIndex + offset;
        if (index < 0 || index >= _selectedLine.Words.Count) return;
        var position = CurrentPosition;
        _session.StampWord(_selectedLine, index, position);
        _wordList.SelectedIndex = index;
        _syncing = true;
        if (_lineStartBox is not null) _lineStartBox.Text = LyricsTime.FormatEditable(_selectedLine.StartSec);
        if (_lineEndBox is not null) _lineEndBox.Text = LyricsTime.FormatEditable(_selectedLine.EndSec);
        _syncing = false;
        SetStatus($"第 {index + 1} 个字“{_selectedLine.Words[index].Text}”开始 = {LyricsTime.FormatEditable(position)}");
        UpdateWordHint();
    }

    private void RemoveSelectedLine()
    {
        var index = _lineList?.SelectedIndex ?? -1;
        if (index < 0) return;
        _session.RemoveLine(index);
        UpdateLineCount();
        SelectLine(Math.Min(index, _session.Lines.Count - 1));
        SetStatus($"已删除第 {index + 1} 行。");
    }

    private async Task SeekRelativeAsync(double delta)
    {
        var snapshot = _media.Current;
        var target = Math.Max(0, CurrentPosition + delta);
        if (snapshot is not null && snapshot.DurationSeconds > 0)
            target = Math.Min(target, snapshot.DurationSeconds);
        await _media.SeekAsync(target);
        _ = _media.RefreshNowAsync();
        SetStatus($"已跳转到 {LyricsTime.FormatEditable(target)}");
    }

    private async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入歌词",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("歌词文件（LRC / TTML / 文本）")
                {
                    Patterns = new[] { "*.lrc", "*.ttml", "*.xml", "*.txt" },
                },
            },
        });
        var file = files.FirstOrDefault();
        if (file is null) return;
        try
        {
            var text = await ReadAllTextAsync(file);
            var name = file.Name ?? "歌词";
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext is ".ttml" or ".xml") _session.LoadTtml(text);
            else if (ext == ".lrc") _session.LoadLrc(text);
            else _session.LoadPlainText(text);

            _syncing = true;
            if (_titleBox is not null) _titleBox.Text = _session.Title;
            if (_artistBox is not null) _artistBox.Text = _session.Artist;
            _syncing = false;
            UpdateLineCount();
            SelectLine(_session.Lines.Count > 0 ? 0 : -1);
            SetStatus($"已导入 {name}：{_session.Lines.Count} 行。");
        }
        catch (Exception ex)
        {
            SetStatus($"导入失败：{ex.Message}");
        }
    }

    private async Task ExportAsync(string kind)
    {
        var (text, extension, typeName) = kind switch
        {
            "ttml" => (_session.ExportTtml(), "ttml", "TTML 歌词"),
            "txt" => (_session.ExportPlainText(), "txt", "纯文本"),
            _ => (_session.ExportLrc(), "lrc", "增强 LRC 歌词"),
        };
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"导出 {typeName}",
            SuggestedFileName = DefaultFileName(extension),
            DefaultExtension = extension,
            FileTypeChoices = new[]
            {
                new FilePickerFileType(typeName) { Patterns = new[] { "*." + extension } },
            },
        });
        if (file is null) return;
        try
        {
            await WriteAllTextAsync(file, text);
            SetStatus($"已导出 {typeName}：{file.Name}");
        }
        catch (Exception ex)
        {
            SetStatus($"导出失败：{ex.Message}");
        }
    }

    private async Task SaveToLyricsFolderAsync()
    {
        try
        {
            var folder = ResolveLyricsFolder();
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, DefaultFileName("lrc"));
            await File.WriteAllTextAsync(path, _session.ExportLrc(), Utf8NoBom);
            _lyricsSaved?.Invoke();
            SetStatus($"已保存到歌词文件夹：{path}（当前歌曲的歌词缓存已刷新）");
        }
        catch (Exception ex)
        {
            SetStatus($"保存失败：{ex.Message}");
        }
    }

    private string ResolveLyricsFolder()
    {
        var configured = _settings.Current.LyricsFolder;
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        if (string.IsNullOrWhiteSpace(music))
            music = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music");
        return Path.Combine(music, "Lyrics");
    }

    private void OpenLyricsFolder()
    {
        try
        {
            var folder = ResolveLyricsFolder();
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = "open",
                Arguments = "\"" + folder + "\"",
                UseShellExecute = false,
            });
            SetStatus($"已打开歌词文件夹：{folder}");
        }
        catch (Exception ex)
        {
            SetStatus($"无法打开文件夹：{ex.Message}");
        }
    }

    private string DefaultFileName(string extension)
    {
        var artist = SafeFileNamePart(_session.Artist);
        var title = SafeFileNamePart(_session.Title);
        var name = string.Join(" - ", new[] { artist, title }.Where(s => s.Length > 0));
        if (name.Length == 0) name = "lyrics";
        return $"{name}.{extension}";
    }

    private static string SafeFileNamePart(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var c in value.Trim())
        {
            sb.Append(c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\0' ? '_' : c);
        }
        return sb.ToString().Trim();
    }

    private static async Task<string> ReadAllTextAsync(IStorageFile file)
    {
        var path = file.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path)) return await File.ReadAllTextAsync(path);
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync();
    }

    private static async Task WriteAllTextAsync(IStorageFile file, string text)
    {
        var path = file.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, text, Utf8NoBom);
            return;
        }
        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream, Utf8NoBom);
        await writer.WriteAsync(text);
    }

    private void UpdateLineCount()
    {
        if (_lineCountText is not null) _lineCountText.Text = $"{_session.Lines.Count} 行";
    }

    private void SetStatus(string message)
    {
        if (_statusText is not null) _statusText.Text = message;
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox) return;
        switch (e.Key)
        {
            case Key.Space:
                _ = _media.TogglePlayPauseAsync();
                e.Handled = true;
                break;
            case Key.S:
                StampLineStart();
                e.Handled = true;
                break;
            case Key.E:
                StampLineEnd();
                e.Handled = true;
                break;
            case Key.D:
                StampWord(0);
                e.Handled = true;
                break;
            case Key.Delete:
                RemoveSelectedLine();
                e.Handled = true;
                break;
        }
    }
}
