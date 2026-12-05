using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinIslands.Services;
using Color = System.Windows.Media.Color;

namespace WinIslands.UI;

/// <summary>One theme card in the marketplace list.</summary>
public sealed class ThemeMarketEntryViewModel
{
    public ThemeMarketEntryViewModel(ThemeMarketEntry entry)
    {
        Entry = entry;
        Id = entry.Id;
        Name = entry.Name;
        Version = entry.Version;
        Description = entry.Description;
        Author = string.IsNullOrWhiteSpace(entry.Author) ? "Unknown" : entry.Author;
        Homepage = entry.Homepage;
        SwatchBrush = new SolidColorBrush(ParseAccent(entry.Accent));
        SwatchBrush.Freeze();
    }

    public ThemeMarketEntry Entry { get; }
    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public string Description { get; }
    public string Author { get; }
    public string Homepage { get; }
    public Brush SwatchBrush { get; }
    public string SwatchGlyph => "Aa";
    public bool CanApply => true;
    public string StatusText => "已验证来源 · 点击应用";
    public string ActionText => "应用";
    public Brush StatusBrush => new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59));

    private static Color ParseAccent(string value)
    {
        if (value.Length == 7 && value[0] == '#'
            && byte.TryParse(value.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out var r)
            && byte.TryParse(value.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
            && byte.TryParse(value.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            return Color.FromRgb(r, g, b);
        return Color.FromRgb(0x6C, 0x5C, 0xE7);
    }
}

/// <summary>
/// Verified theme marketplace: loads the official HTTPS index, downloads a pack,
/// checks SHA-256 and the strict appearance whitelist before asking the caller to apply it.
/// </summary>
public partial class ThemeMarketWindow : Window
{
    private readonly SettingsService _settings;
    private readonly ThemeService _theme = new();
    private readonly Action<ThemePack> _onApply;
    private readonly ThemeMarketService _market = new();
    private List<ThemeMarketEntryViewModel> _cards = new();
    private bool _busy;

    public ThemeMarketWindow(SettingsService settings, Action<ThemePack> onApply)
    {
        _settings = settings;
        _onApply = onApply;
        InitializeComponent();
        _theme.Apply(_settings.Current);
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
        ShowStatus("正在加载主题索引…");
        try
        {
            var (entries, error) = await _market.LoadIndexAsync(
                string.IsNullOrWhiteSpace(_settings.Current.ThemeMarketUrl)
                    ? ThemeMarketService.DefaultIndexUrl
                    : _settings.Current.ThemeMarketUrl);
            if (error is not null)
            {
                _cards = new List<ThemeMarketEntryViewModel>();
                ApplyFilter();
                EmptyText.Visibility = Visibility.Visible;
                EmptyText.Text = "无法加载主题市场。";
                ShowStatus(DescribeError(error));
                return;
            }

            _cards = entries.Select(e => new ThemeMarketEntryViewModel(e)).ToList();
            ApplyFilter();
            ShowStatus(_cards.Count == 0 ? "主题索引为空。" : $"已加载 {_cards.Count} 个主题。");
        }
        finally
        {
            _busy = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || (sender as FrameworkElement)?.DataContext is not ThemeMarketEntryViewModel card) return;
        if (MessageBox.Show(this,
                $"要应用主题“{card.Name}”吗？\n\n当前外观设置会被覆盖，应用前的设置仍可通过设置页重新调整。",
                "主题市场", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _busy = true;
        RefreshButton.IsEnabled = false;
        MarketList.IsEnabled = false;
        ShowStatus($"正在下载并校验 {card.Name}…");
        try
        {
            var result = await _market.DownloadAsync(card.Entry);
            if (!result.Success || result.Pack is null)
            {
                ShowStatus(DescribeApplyError(result));
                return;
            }

            _onApply(result.Pack);
            ShowStatus($"已应用 {result.Pack.Name ?? card.Name} v{card.Version}。");
        }
        catch (Exception ex)
        {
            ShowStatus("应用失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RefreshButton.IsEnabled = true;
            MarketList.IsEnabled = true;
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
        IEnumerable<ThemeMarketEntryViewModel> view = _cards;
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
            EmptyText.Text = _cards.Count == 0 ? "市场暂时没有主题。" : "没有匹配的主题。";
            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private string DescribeApplyError(ThemeMarketResult result)
    {
        var prefix = result.Status switch
        {
            ThemeMarketStatus.HashMismatch => "SHA-256 校验失败，已拒绝应用。",
            ThemeMarketStatus.TooLarge => "主题包超过 64 KB，已拒绝应用。",
            ThemeMarketStatus.DownloadFailed => "下载失败。",
            ThemeMarketStatus.InvalidEntry => "索引条目不合法。",
            ThemeMarketStatus.InvalidPack => "主题包格式校验失败。",
            _ => "应用失败。",
        };
        return string.IsNullOrWhiteSpace(result.Error) ? prefix : prefix + " " + result.Error;
    }

    private string DescribeError(string error)
    {
        if (error.Contains("timed out", StringComparison.OrdinalIgnoreCase)) return "连接超时，请稍后重试。";
        if (error.Contains("https", StringComparison.OrdinalIgnoreCase)) return "主题索引必须使用 HTTPS。";
        return "加载失败：" + error;
    }

    private void ShowStatus(string text) => StatusText.Text = text;

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    private void Homepage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ThemeMarketEntryViewModel card) return;
        try
        {
            if (Uri.TryCreate(card.Homepage, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Open theme homepage failed: {ex.Message}");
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
