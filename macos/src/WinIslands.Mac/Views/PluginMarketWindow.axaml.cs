using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using WinIslands.Mac.UI;
using WinIslands.Services;

namespace WinIslands.Mac.Views;

/// <summary>
/// macOS plugin marketplace. The UI only orchestrates the verified install path in
/// <see cref="PluginMarketService"/>; it never exposes a raw package download action.
/// </summary>
public partial class PluginMarketWindow : Window
{
    private readonly PluginService _plugins;
    private readonly PluginMarketService _market = new();
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<PluginMarketEntry> _entries = Array.Empty<PluginMarketEntry>();
    private bool _loading;
    private bool _busy;
    private bool _closed;

    private ListBox? _marketList;
    private TextBox? _searchBox;
    private TextBlock? _statusText, _countText, _emptyText;
    private Border? _loadingIndicator;
    private Button? _refreshButton, _installButton, _homepageButton;

    private sealed class MarketRow
    {
        public required PluginMarketEntry Entry { get; init; }
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public string Meta { get; init; } = "";
        public string Stats { get; init; } = "";
        public string Version { get; init; } = "";
        public string Badge { get; init; } = "";
        public bool HasBadge { get; init; } = true;
        public string Installed { get; init; } = "";
        public bool IsInstalled { get; init; }
        public bool HasUpdate { get; init; }
    }

    public PluginMarketWindow(PluginService plugins)
    {
        _plugins = plugins;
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
        _installButton = this.FindControl<Button>("InstallButton");
        _homepageButton = this.FindControl<Button>("HomepageButton");

        if (_refreshButton is not null) _refreshButton.Click += async (_, _) => await LoadIndexAsync();
        if (_installButton is not null) _installButton.Click += async (_, _) => await InstallSelectedAsync();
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
        SetStatus("正在获取官方插件索引…");

        try
        {
            var (entries, error) = await _market.LoadIndexAsync(
                PluginMarketService.DefaultIndexUrl, _lifetime.Token);
            if (_closed) return;

            if (!string.IsNullOrWhiteSpace(error))
            {
                _entries = Array.Empty<PluginMarketEntry>();
                RefreshRows();
                SetStatus("插件索引加载失败：" + error);
                if (_emptyText is not null)
                {
                    _emptyText.Text = "暂时无法加载官方插件索引。\n" + error;
                    _emptyText.IsVisible = true;
                }
                return;
            }

            _entries = entries;
            RefreshRows();
            SetStatus(entries.Count == 0
                ? "官方索引当前为空，发布插件后会在这里显示。"
                : $"已加载 {entries.Count} 个插件；安装包会先校验 SHA-256 与发布者签名。");
        }
        catch (OperationCanceledException) when (_closed)
        {
            // Window closed while loading.
        }
        catch (Exception ex)
        {
            if (_closed) return;
            _entries = Array.Empty<PluginMarketEntry>();
            RefreshRows();
            SetStatus("插件索引加载失败：" + ex.Message);
        }
        finally
        {
            _loading = false;
            if (!_closed)
            {
                if (_loadingIndicator is not null) _loadingIndicator.IsVisible = false;
                if (_emptyText is not null)
                    _emptyText.IsVisible = _entries.Count == 0;
                SetBusyState();
            }
        }
    }

    private void RefreshRows()
    {
        if (_marketList is null) return;
        var selectedId = (_marketList.SelectedItem as MarketRow)?.Entry.Id ?? "";
        var query = _searchBox?.Text?.Trim() ?? "";

        IEnumerable<PluginMarketEntry> source = _entries;
        if (query.Length > 0)
        {
            source = source.Where(e =>
                e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Author.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var rows = source.Select(BuildRow).ToList();
        _marketList.ItemsSource = rows;
        if (_countText is not null) _countText.Text = $"{rows.Count} 个插件";

        if (_emptyText is not null && !_loading)
        {
            _emptyText.IsVisible = rows.Count == 0;
            if (rows.Count == 0)
                _emptyText.Text = _entries.Count == 0
                    ? "官方索引当前为空。"
                    : "没有找到匹配的插件。";
        }

        MarketRow? restore = null;
        if (selectedId.Length > 0)
            restore = rows.FirstOrDefault(r => string.Equals(r.Entry.Id, selectedId, StringComparison.OrdinalIgnoreCase));
        _marketList.SelectedItem = restore ?? rows.FirstOrDefault();
        UpdateSelectionState();
    }

    private MarketRow BuildRow(PluginMarketEntry entry)
    {
        var installed = _plugins.Plugins.FirstOrDefault(p =>
            string.Equals(p.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        var hasUpdate = installed is not null &&
                        PluginMarketService.IsNewerVersion(entry.Version, installed.Version);

        var stats = new List<string>();
        if (entry.Rating is double rating) stats.Add(rating.ToString("0.0", CultureInfo.CurrentCulture) + " 分");
        if (entry.Downloads is long downloads) stats.Add(downloads.ToString("N0", CultureInfo.CurrentCulture) + " 次安装");

        return new MarketRow
        {
            Entry = entry,
            Name = string.IsNullOrWhiteSpace(entry.Name) ? entry.Id : entry.Name,
            Description = string.IsNullOrWhiteSpace(entry.Description) ? "暂无描述。" : entry.Description,
            Meta = (string.IsNullOrWhiteSpace(entry.Author) ? "未知作者" : entry.Author) + " · " + entry.Id,
            Stats = stats.Count == 0 ? "暂无评分与安装量" : string.Join(" · ", stats),
            Version = "v" + entry.Version,
            Badge = installed is null ? "未安装" : hasUpdate ? "可更新" : "已安装",
            Installed = installed is null
                ? "尚未安装"
                : hasUpdate ? "当前 v" + installed.Version : "已安装 v" + installed.Version,
            IsInstalled = installed is not null,
            HasUpdate = hasUpdate,
        };
    }

    private async Task InstallSelectedAsync()
    {
        if (_busy || _closed || _marketList?.SelectedItem is not MarketRow row) return;
        _busy = true;
        SetBusyState();
        SetStatus((row.HasUpdate ? "正在更新 " : "正在安装 ") + row.Name + "…");

        try
        {
            var result = await _market.InstallAsync(row.Entry, _plugins, _lifetime.Token);
            if (_closed) return;
            if (result.Success)
            {
                SetStatus((row.HasUpdate ? "已更新：" : "已安装：") + row.Name +
                          "。插件会立即出现在设置 → 插件列表中。");
                RefreshRows();
            }
            else
            {
                SetStatus("安装失败：" + (result.Error ?? result.Status.ToString()));
            }
        }
        catch (OperationCanceledException) when (_closed)
        {
            // Window closed while installing.
        }
        catch (Exception ex)
        {
            if (!_closed) SetStatus("安装失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            if (!_closed) SetBusyState();
        }
    }

    private void UpdateSelectionState()
    {
        var row = _marketList?.SelectedItem as MarketRow;
        if (_installButton is not null)
        {
            _installButton.IsEnabled = !_busy && !_loading && row is not null;
            _installButton.Content = row is null
                ? "安装"
                : row.HasUpdate ? "更新" : row.IsInstalled ? "重新安装" : "安装";
        }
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
        if (_marketList?.SelectedItem is not MarketRow row || !IsHttpsUrl(row.Entry.Homepage)) return;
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
