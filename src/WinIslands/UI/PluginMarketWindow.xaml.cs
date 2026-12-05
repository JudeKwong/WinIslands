using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinIslands.Services;
using Color = System.Windows.Media.Color;

namespace WinIslands.UI;

/// <summary>One row in the plugin marketplace list.</summary>
public sealed class MarketEntryViewModel : ObservableObject
{
    public MarketEntryViewModel(PluginMarketEntry entry, PluginManifest? installed)
    {
        Entry = entry;
        Id = entry.Id;
        Name = entry.Name;
        Version = entry.Version;
        Description = entry.Description;
        Author = string.IsNullOrWhiteSpace(entry.Author) ? "Unknown" : entry.Author;
        Homepage = entry.Homepage;
        InstalledVersion = installed?.Version ?? "";
        IsInstalled = installed is not null;
        HasUpdate = installed is not null && PluginMarketService.IsNewerVersion(entry.Version, installed.Version);
    }

    public PluginMarketEntry Entry { get; }
    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public string Description { get; }
    public string Author { get; }
    public string Homepage { get; }
    public string InstalledVersion { get; }
    public bool IsInstalled { get; }
    public bool HasUpdate { get; }
    public bool CanInstall => !IsInstalled || HasUpdate;

    public string StatusText => HasUpdate
        ? $"可更新：v{InstalledVersion} → v{Version}"
        : IsInstalled
            ? $"已安装 v{InstalledVersion}"
            : "未安装";

    public string ActionText => HasUpdate ? "更新" : IsInstalled ? "已安装" : "安装";

    public string RatingText => Entry.Rating is { } rating ? $"★ {rating:0.0}" : "";

    public string DownloadsText => Entry.Downloads is { } downloads ? $"{FormatCount(downloads)} 次下载" : "";

    /// <summary>Signed marketplace entries carry a verified publisher key.</summary>
    public string PublisherText => Entry.HasPublisherSignature ? "已验证发布者" : "";

    private static string FormatCount(long value) => value switch
    {
        >= 1_000_000 => $"{value / 1_000_000.0:0.#}M",
        >= 1_000 => $"{value / 1_000.0:0.#}k",
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    public Brush StatusBrush => new SolidColorBrush(HasUpdate
        ? Color.FromRgb(0xFF, 0xA7, 0x26)
        : IsInstalled
            ? Color.FromRgb(0x34, 0xC7, 0x59)
            : Color.FromRgb(0xA8, 0xA8, 0xB8));
}

/// <summary>Verified, one-click plugin marketplace backed by the official HTTPS index.</summary>
public partial class PluginMarketWindow : Window
{
    private readonly PluginService _plugins;
    private readonly ThemeService _theme;
    private readonly Action _onInstalled;
    private readonly PluginMarketService _market = new();
    private List<MarketEntryViewModel> _cards = new();
    private bool _busy;

    public PluginMarketWindow(PluginService plugins, ThemeService theme, Action onInstalled)
    {
        _plugins = plugins;
        _theme = theme;
        _onInstalled = onInstalled;
        InitializeComponent();
        ApplyTheme();
        ToolWindowBackdrop.Apply(this, GlassSurface, RootBorder, _theme.IsDark);
        Loaded += async (_, _) => await RefreshAsync();
        Closed += (_, _) => _market.Dispose();
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        RefreshButton.IsEnabled = false;
        ShowStatus("正在加载插件索引…");
        try
        {
            var (entries, error) = await _market.LoadIndexAsync(PluginMarketService.DefaultIndexUrl);
            if (error is not null)
            {
                _cards = new List<MarketEntryViewModel>();
                ApplyFilter();
                EmptyText.Visibility = Visibility.Visible;
                EmptyText.Text = "无法加载插件市场。";
                ShowStatus(DescribeError(error));
                return;
            }

            var installed = _plugins.Plugins.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
            _cards = entries.Select(e =>
            {
                installed.TryGetValue(e.Id, out var manifest);
                return new MarketEntryViewModel(e, manifest);
            }).ToList();
            ApplyFilter();
            ShowStatus(_cards.Count == 0 ? "插件索引为空。" : $"已加载 {_cards.Count} 个插件。");
        }
        finally
        {
            _busy = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || (sender as FrameworkElement)?.DataContext is not MarketEntryViewModel card) return;
        if (!card.CanInstall) return;
        if (card.HasUpdate)
        {
            var answer = MessageBox.Show(
                $"将 {card.Name} 从 v{card.InstalledVersion} 更新到 v{card.Version}。\n\n已导入的配置和启用状态会保留，是否继续？",
                "WinIslands", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;
        }

        _busy = true;
        InstallButtonState(false);
        ShowStatus($"正在下载并校验 {card.Name}…");
        try
        {
            var result = await _market.InstallAsync(card.Entry, _plugins);
            if (result.Success)
            {
                _onInstalled();
                // Release the busy guard before reloading the index so the refreshed
                // installed/update badges are reflected immediately.
                _busy = false;
                InstallButtonState(true);
                await RefreshAsync();
                ShowStatus($"已安装 {card.Name} v{card.Version}，可在插件管理器中校验并启用。");
            }
            else
            {
                ShowStatus(DescribeInstallError(result));
            }
        }
        finally
        {
            _busy = false;
            InstallButtonState(true);
        }
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (SearchHint is not null)
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (MarketList is not null) ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (MarketList is null) return;
        var query = SearchBox?.Text?.Trim() ?? "";
        IEnumerable<MarketEntryViewModel> view = _cards;
        if (query.Length > 0)
        {
            view = _cards.Where(c =>
                c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.Author.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        }
        var list = view.ToList();
        MarketList.ItemsSource = list;
        if (EmptyText is not null)
        {
            EmptyText.Text = _cards.Count == 0 ? "市场暂时没有插件。" : "没有匹配的插件。";
            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void InstallButtonState(bool enabled)
    {
        RefreshButton.IsEnabled = enabled;
        MarketList.IsEnabled = enabled;
    }

    private string DescribeInstallError(PluginMarketInstallResult result)
    {
        var prefix = result.Status switch
        {
            PluginMarketInstallStatus.HashMismatch => "SHA-256 校验失败，已拒绝安装。",
            PluginMarketInstallStatus.SignatureInvalid => "发布者签名校验失败，已拒绝安装。",
            PluginMarketInstallStatus.TooLarge => "插件包超过 20 MB，已拒绝安装。",
            PluginMarketInstallStatus.DownloadFailed => "下载失败。",
            PluginMarketInstallStatus.InvalidEntry => "索引条目不合法。",
            _ => "安装失败。",
        };
        return string.IsNullOrWhiteSpace(result.Error) ? prefix : prefix + " " + result.Error;
    }

    private string DescribeError(string error)
    {
        if (error.Contains("timed out", StringComparison.OrdinalIgnoreCase)) return "连接超时，请稍后重试。";
        if (error.Contains("https", StringComparison.OrdinalIgnoreCase)) return "插件索引必须使用 HTTPS。";
        return "加载失败：" + error;
    }

    private void ShowStatus(string text) => StatusText.Text = text;

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    private void Homepage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MarketEntryViewModel card) return;
        try
        {
            if (Uri.TryCreate(card.Homepage, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Open plugin homepage failed: {ex.Message}");
        }
    }

    private void ApplyTheme()
    {
        var dark = _theme.IsDark;
        var glassTint = new SolidColorBrush(dark ? Color.FromRgb(0x16, 0x17, 0x1E) : Color.FromRgb(0xF6, 0xF6, 0xFA));
        glassTint.Freeze();
        RootBorder.Background = null;
        GlassSurface.TintBrush = glassTint;
        GlassSurface.IsDark = dark;
        RootBorder.BorderBrush = new SolidColorBrush(dark
            ? Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x66, 0x00, 0x00, 0x00));
        var text = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF7) : Color.FromRgb(0x1D, 0x1D, 0x24));
        var secondary = new SolidColorBrush(dark ? Color.FromRgb(0xB8, 0xB8, 0xC8) : Color.FromRgb(0x5B, 0x5B, 0x68));
        var control = new SolidColorBrush(dark ? Color.FromArgb(0x35, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        var border = new SolidColorBrush(dark ? Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0x00, 0x00, 0x00));
        Resources["TextPrimaryBrush"] = text;
        Resources["TextSecondaryBrush"] = secondary;
        Resources["ControlBgBrush"] = control;
        Resources["ControlBorderBrush"] = border;
        Foreground = text;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}