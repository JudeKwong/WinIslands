using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using WinIslands.Mac.UI;
using WinIslands.Services;

namespace WinIslands.Mac.Views;

/// <summary>
/// macOS 主题市场：索引与主题包都走 <see cref="ThemeMarketService"/> 的
/// HTTPS + SHA-256 + 白名单校验；应用后通过 SettingsService.Update 持久化并广播，
/// 岛窗口会立即重算底色、强调色与圆角。
/// </summary>
public partial class ThemeMarketWindow : Window
{
    private readonly SettingsService _settings;
    private readonly ThemeMarketService _market = new();
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<ThemeMarketEntry> _entries = Array.Empty<ThemeMarketEntry>();
    private bool _loading;
    private bool _busy;
    private bool _closed;

    private ListBox? _marketList;
    private TextBox? _searchBox;
    private TextBlock? _statusText, _countText, _emptyText;
    private Border? _loadingIndicator;
    private Button? _refreshButton, _applyButton, _homepageButton;

    private sealed class ThemeRow
    {
        public required ThemeMarketEntry Entry { get; init; }
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public string Author { get; init; } = "";
        public string Meta { get; init; } = "";
        public string Version { get; init; } = "";
        public IBrush SwatchBrush { get; init; } = Brushes.Gray;
    }

    public ThemeMarketWindow(SettingsService settings)
    {
        _settings = settings;
        InitializeComponent();

        // 屏幕阅读器名称（模板内元素在加载完成后再补一次）。
        Accessibility.Apply(this);
        Loaded += (_, _) => Accessibility.Apply(this);

        _marketList = this.FindControl<ListBox>("MarketList");
        _searchBox = this.FindControl<TextBox>("SearchBox");
        _statusText = this.FindControl<TextBlock>("StatusText");
        _countText = this.FindControl<TextBlock>("CountText");
        _emptyText = this.FindControl<TextBlock>("EmptyText");
        _loadingIndicator = this.FindControl<Border>("LoadingIndicator");
        _refreshButton = this.FindControl<Button>("RefreshButton");
        _applyButton = this.FindControl<Button>("ApplyButton");
        _homepageButton = this.FindControl<Button>("HomepageButton");

        if (_refreshButton is not null) _refreshButton.Click += async (_, _) => await LoadIndexAsync();
        if (_applyButton is not null) _applyButton.Click += async (_, _) => await ApplySelectedAsync();
        if (_homepageButton is not null) _homepageButton.Click += (_, _) => OpenHomepage();
        if (_marketList is not null) _marketList.SelectionChanged += (_, _) => UpdateSelectionState();
        if (_searchBox is not null) _searchBox.TextChanged += (_, _) => RefreshRows();

        Opened += async (_, _) => await LoadIndexAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            try { _lifetime.Cancel(); } catch { }
            _market.Dispose();
            _lifetime.Dispose();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private async Task LoadIndexAsync()
    {
        if (_loading || _closed) return;
        _loading = true;
        SetBusyState();
        if (_loadingIndicator is not null) _loadingIndicator.IsVisible = true;
        if (_emptyText is not null) _emptyText.IsVisible = false;
        SetStatus("正在获取官方主题索引…");

        try
        {
            var (entries, error) = await _market.LoadIndexAsync(
                ThemeMarketService.DefaultIndexUrl, _lifetime.Token);
            if (_closed) return;

            if (!string.IsNullOrWhiteSpace(error))
            {
                _entries = Array.Empty<ThemeMarketEntry>();
                RefreshRows();
                SetStatus("主题索引加载失败：" + error);
                if (_emptyText is not null)
                {
                    _emptyText.Text = "暂时无法加载官方主题索引。\n" + error;
                    _emptyText.IsVisible = true;
                }
                return;
            }

            _entries = entries;
            RefreshRows();
            SetStatus(entries.Count == 0
                ? "官方索引当前为空，发布主题后会在这里显示。"
                : $"已加载 {entries.Count} 个主题；应用前会校验 SHA-256 与主题包结构。");
        }
        catch (OperationCanceledException) when (_closed)
        {
            // 窗口在加载期间关闭。
        }
        catch (Exception ex)
        {
            if (_closed) return;
            _entries = Array.Empty<ThemeMarketEntry>();
            RefreshRows();
            SetStatus("主题索引加载失败：" + ex.Message);
        }
        finally
        {
            _loading = false;
            if (!_closed)
            {
                if (_loadingIndicator is not null) _loadingIndicator.IsVisible = false;
                SetBusyState();
            }
        }
    }

    private void RefreshRows()
    {
        if (_marketList is null) return;
        var query = _searchBox?.Text?.Trim() ?? "";
        var rows = _entries
            .Where(e => query.Length == 0 ||
                        (e.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (e.Id?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (e.Author?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (e.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(BuildRow)
            .ToList();

        var selectedId = (_marketList.SelectedItem as ThemeRow)?.Entry.Id ?? "";
        _marketList.ItemsSource = rows;
        if (_countText is not null) _countText.Text = $"{rows.Count} / {_entries.Count}";

        if (_emptyText is not null)
        {
            _emptyText.IsVisible = rows.Count == 0;
            if (rows.Count == 0)
                _emptyText.Text = _entries.Count == 0
                    ? "官方索引当前为空。"
                    : "没有找到匹配的主题。";
        }

        ThemeRow? restore = null;
        if (selectedId.Length > 0)
            restore = rows.FirstOrDefault(r => string.Equals(r.Entry.Id, selectedId, StringComparison.OrdinalIgnoreCase));
        _marketList.SelectedItem = restore ?? rows.FirstOrDefault();
        UpdateSelectionState();
    }

    private static ThemeRow BuildRow(ThemeMarketEntry entry)
    {
        var meta = new List<string> { entry.Id };
        if (!string.IsNullOrWhiteSpace(entry.Homepage)) meta.Add("可打开主页");

        IBrush swatch = Brushes.Gray;
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.Accent))
            {
                var hex = entry.Accent.Trim();
                if (!hex.StartsWith("#")) hex = "#" + hex;
                swatch = new SolidColorBrush(Color.Parse(hex));
            }
        }
        catch
        {
            swatch = Brushes.Gray;
        }

        return new ThemeRow
        {
            Entry = entry,
            Name = string.IsNullOrWhiteSpace(entry.Name) ? entry.Id : entry.Name,
            Description = string.IsNullOrWhiteSpace(entry.Description) ? "暂无描述。" : entry.Description,
            Author = string.IsNullOrWhiteSpace(entry.Author) ? "未知作者" : entry.Author,
            Meta = string.Join(" · ", meta),
            Version = "v" + entry.Version,
            SwatchBrush = swatch,
        };
    }

    private async Task ApplySelectedAsync()
    {
        if (_busy || _closed || _marketList?.SelectedItem is not ThemeRow row) return;
        _busy = true;
        SetBusyState();
        SetStatus("正在下载并校验 " + row.Name + "…");

        try
        {
            var result = await _market.DownloadAsync(row.Entry, _lifetime.Token);
            if (_closed) return;
            if (!result.Success || result.Pack is null)
            {
                SetStatus("应用失败：" + (result.Error ?? result.Status.ToString()));
                return;
            }

            _settings.Update(s => ThemePackService.Apply(s, result.Pack));
            SetStatus("已应用：" + row.Name + "。岛体颜色、强调色与圆角已更新。");
        }
        catch (OperationCanceledException) when (_closed)
        {
            // 窗口在应用期间关闭。
        }
        catch (Exception ex)
        {
            if (!_closed) SetStatus("应用失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            if (!_closed) SetBusyState();
        }
    }

    private void UpdateSelectionState()
    {
        var row = _marketList?.SelectedItem as ThemeRow;
        if (_applyButton is not null) _applyButton.IsEnabled = !_busy && !_loading && row is not null;
        if (_homepageButton is not null)
            _homepageButton.IsEnabled = row is not null && IsHttpsUrl(row.Entry.Homepage);
    }

    private void SetBusyState()
    {
        if (_refreshButton is not null) _refreshButton.IsEnabled = !_busy && !_loading;
        if (_marketList is not null) _marketList.IsEnabled = !_busy && !_loading;
        if (_searchBox is not null) _searchBox.IsEnabled = !_busy && !_loading;
        UpdateSelectionState();
    }

    private void SetStatus(string text)
    {
        if (_statusText is not null) _statusText.Text = text;
    }

    private static bool IsHttpsUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private void OpenHomepage()
    {
        if (_marketList?.SelectedItem is not ThemeRow row || !IsHttpsUrl(row.Entry.Homepage)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                UseShellExecute = false,
                ArgumentList = { row.Entry.Homepage },
            });
        }
        catch (Exception ex)
        {
            SetStatus("无法打开主页：" + ex.Message);
        }
    }
}
