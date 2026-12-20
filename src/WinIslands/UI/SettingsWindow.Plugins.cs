using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WinIslands.Services;
using ThemeMode = WinIslands.Services.ThemeMode;

namespace WinIslands.UI;

/// <summary>
/// 设置 · 插件页：已安装与插件市场合并成一个页面，用分段控件切换。
/// 插件管理不再另开窗口——启用、重载、安装都在这页完成；只有「配置」与文件选择仍用对话框。
/// </summary>
public partial class SettingsWindow : Window
{
    private PluginMarketService? _market;
    private IReadOnlyList<PluginMarketEntry> _marketEntries = Array.Empty<PluginMarketEntry>();
    private List<MarketRow> _marketRows = new();
    private bool _marketLoaded;
    private bool _marketBusy;

    // ── 已安装 ──

    /// <summary>刷新设置页中的插件列表（名称、版本、状态与描述）。</summary>
    private void RefreshPluginList()
    {
        if (PluginList is null) return;
        RefreshPluginSurfaces();
        if (_plugins is null)
        {
            PluginList.ItemsSource = null;
            if (LblPluginCount is not null) LblPluginCount.Text = string.Empty;
            if (TxtPluginEmpty is not null)
            {
                TxtPluginEmpty.Text = Localization.Get("Plugins_Unavailable");
                TxtPluginEmpty.Visibility = Visibility.Visible;
            }
            return;
        }

        var rows = _plugins.Plugins
            .OrderBy(p => string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new PluginRow
            {
                Id = p.Id,
                Manifest = p,
                Name = string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name,
                VersionText = string.IsNullOrWhiteSpace(p.Version) ? string.Empty : "v" + p.Version,
                Description = string.IsNullOrWhiteSpace(p.Description)
                    ? Localization.Get("Plugins_NoDescription")
                    : p.Description,
                MetaText = BuildPluginMeta(p),
                StatusText = BuildPluginStatus(p),
                Enabled = p.Enabled,
                ToggleText = p.Enabled ? Localization.Get("Plugins_Disable") : Localization.Get("Plugins_Enable"),
                HasSettings = p.Config.Count > 0 || p.ConfigSchema is not null,
            })
            .ToList();

        PluginList.ItemsSource = rows;
        if (LblPluginCount is not null)
            LblPluginCount.Text = string.Format(Localization.Get("Plugins_Count"), rows.Count);
        if (TxtPluginEmpty is not null)
        {
            TxtPluginEmpty.Text = Localization.Get("Plugins_Empty");
            TxtPluginEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static string BuildPluginMeta(PluginManifest plugin)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(plugin.Author))
            parts.Add(string.Format(Localization.Get("Plugins_Author"), plugin.Author));
        var permissions = plugin.Permissions.Count == 0
            ? Localization.Get("Plugins_NoPermissions")
            : string.Join(", ", plugin.Permissions);
        parts.Add(string.Format(Localization.Get("Plugins_Permissions"), permissions));
        if (plugin.IntervalSeconds > 0)
            parts.Add(string.Format(Localization.Get("Plugins_Interval"), plugin.IntervalSeconds));
        if (!string.IsNullOrWhiteSpace(plugin.ValidationSummary))
            parts.Add(string.Format(Localization.Get("Plugins_ValidationWarn"), plugin.ValidationSummary));
        return string.Join("  ·  ", parts);
    }

    /// <summary>设置页状态列：未启用 → 已停用；运行中/最近成功/失败次数来自健康快照。</summary>
    private string BuildPluginStatus(PluginManifest plugin)
    {
        if (!plugin.Enabled) return Localization.Get("Plugins_Disabled");
        try
        {
            var health = _plugins?.GetHealth(plugin.Id);
            if (health is null) return Localization.Get("Plugins_Enabled");
            if (health.IsRunning) return Localization.Get("Plugins_Running");
            if (health.FailureCount > 0) return string.Format(Localization.Get("Plugins_HealthError"), health.FailureCount);
            if (health.LastSuccessTime is DateTime success)
                return string.Format(Localization.Get("Plugins_LastSuccess"), success.ToLocalTime().ToString("HH:mm:ss"));
        }
        catch { }
        return Localization.Get("Plugins_Enabled");
    }

    private void PluginToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginRow row || _plugins is null) return;
        try { _plugins.SetEnabled(row.Id, !row.Enabled); } catch { }
        RefreshPluginList();
    }

    private void PluginRestart_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginRow row || _plugins is null) return;
        try { _plugins.Restart(row.Id); } catch { }
        RefreshPluginList();
    }

    private void PluginSettings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginRow row || row.Manifest is null || _plugins is null) return;

        var dark = _service.Current.Theme switch
        {
            WinIslands.Services.ThemeMode.Light => false,
            WinIslands.Services.ThemeMode.Dark => true,
            _ => ThemeHelper.IsSystemDark(),
        };

        try
        {
            var dialog = new PluginConfigWindow(_plugins, row.Manifest, RefreshPluginList, dark) { Owner = this };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin settings dialog failed: {ex.Message}");
        }
        RefreshPluginList();
    }

    /// <summary>
    /// 页面管理里的「设置…」：切到该卡片设置所在的页签，滚动到控件并聚焦。
    /// 设置控件名写在 <see cref="PageManageRow.SettingsElement"/> 里；没有就隐藏按钮。
    /// </summary>
    private void PageSettings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PageManageRow row || string.IsNullOrEmpty(row.SettingsElement)) return;
        ActivateNamedSetting(row.SettingsElement);
    }

    /// <summary>
    /// 逐个页签切换（未选中页签的内容不在可视树里），找到目标控件后滚动并聚焦。
    /// 页签在查找前就已经选中，所以不会出现「找到了但没跳过去」。
    /// </summary>
    private void ActivateNamedSetting(string name)
    {
        for (var i = 0; i < (MainTabs?.Items.Count ?? 0); i++)
        {
            if (MainTabs.Items[i] is not TabItem tab) continue;
            if (MainTabs.SelectedItem != tab) MainTabs.SelectedItem = tab;
            UpdateLayout();

            var found = FindByName(tab, name) ?? FindName(name) as FrameworkElement;
            if (found is null) continue;

            // 设置项可能收在折叠面板里：先展开所有祖先 Expander，再滚动。
            for (var p = VisualTreeHelper.GetParent(found); p is not null; p = VisualTreeHelper.GetParent(p))
                if (p is Expander expander) expander.IsExpanded = true;

            UpdateLayout();

            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                found.BringIntoView();
                if (found is Control control) control.Focus();
            }));
            return;
        }
    }

    /// <summary>在某个页签的可视树里按 Name 找控件。</summary>
    private static FrameworkElement? FindByName(DependencyObject root, string name)
    {
        if (root is FrameworkElement element && element.Name == name) return element;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindByName(VisualTreeHelper.GetChild(root, i), name);
            if (found is not null) return found;
        }
        return null;
    }

    // ── 页内切换：已安装 / 市场 ──

    private void PluginSeg_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag) return;
        var market = string.Equals(tag, "market", StringComparison.Ordinal);
        if (PluginInstalledPane is not null) PluginInstalledPane.Visibility = market ? Visibility.Collapsed : Visibility.Visible;
        if (PluginMarketPane is not null) PluginMarketPane.Visibility = market ? Visibility.Visible : Visibility.Collapsed;
        StyleSegButton(BtnSegInstalled, !market);
        StyleSegButton(BtnSegMarket, market);
        if (market) _ = RefreshMarketAsync(force: !_marketLoaded);
    }

    private void StyleSegButton(Button? button, bool active)
    {
        if (button is null) return;
        button.Background = active
            ? (Brush)Resources["ControlBgBrush"]
            : Brushes.Transparent;
        button.Foreground = active
            ? (Brush)Resources["TextPrimaryBrush"]
            : (Brush)Resources["TextSecondaryBrush"];
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    // ── 市场 ──

    private PluginMarketService Market => _market ??= new PluginMarketService();

    /// <summary>供 App 在插件页「设置…」时把设置窗口切到插件页。</summary>
    internal void ShowPluginsTab()
    {
        if (MainTabs is not null && TabPlugins is not null) MainTabs.SelectedItem = TabPlugins;
    }

    private async Task RefreshMarketAsync(bool force)
    {
        if (_marketBusy) return;
        if (_marketLoaded && !force)
        {
            RenderMarketRows();
            return;
        }
        _marketBusy = true;
        if (TxtMarketStatus is not null) TxtMarketStatus.Text = Localization.Get("Plugins_MarketLoading");
        if (TxtMarketEmpty is not null) TxtMarketEmpty.Visibility = Visibility.Collapsed;
        try
        {
            var (entries, error) = await Market.LoadIndexAsync(PluginMarketService.DefaultIndexUrl);
            _marketEntries = entries;
            _marketLoaded = error is null;
            if (TxtMarketStatus is not null)
            {
                TxtMarketStatus.Text = error is null
                    ? string.Format(Localization.Get("Plugins_MarketCount"), entries.Count)
                    : string.Format(Localization.Get("Plugins_MarketError"), error);
            }
            RenderMarketRows();
        }
        catch (Exception ex)
        {
            if (TxtMarketStatus is not null)
                TxtMarketStatus.Text = string.Format(Localization.Get("Plugins_MarketError"), ex.Message);
        }
        finally
        {
            _marketBusy = false;
        }
    }

    private void RenderMarketRows()
    {
        if (MarketList is null) return;
        var query = (TxtMarketSearch?.Text ?? string.Empty).Trim();
        var installed = _plugins?.Plugins.ToDictionary(p => p.Id, p => p.Version ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                        ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        _marketRows = _marketEntries
            .Where(e => string.IsNullOrEmpty(query)
                        || (e.Name ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                        || (e.Author ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                        || (e.Description ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .Select(e =>
            {
                installed.TryGetValue(e.Id, out var current);
                var hasCurrent = current is not null;
                var hasUpdate = hasCurrent && PluginMarketService.IsNewerVersion(e.Version, current ?? string.Empty);
                return new MarketRow
                {
                    Entry = e,
                    Name = string.IsNullOrWhiteSpace(e.Name) ? e.Id : e.Name,
                    VersionText = string.IsNullOrWhiteSpace(e.Version) ? string.Empty : "v" + e.Version,
                    AuthorText = string.IsNullOrWhiteSpace(e.Author) ? string.Empty : e.Author,
                    Description = e.Description ?? string.Empty,
                    StatsText = BuildMarketStats(e),
                    ActionText = hasUpdate
                        ? Localization.Get("Plugins_MarketUpdate")
                        : hasCurrent ? Localization.Get("Plugins_MarketInstalled") : Localization.Get("Plugins_MarketInstall"),
                    CanInstall = !hasCurrent || hasUpdate,
                };
            })
            .ToList();

        MarketList.ItemsSource = _marketRows;
        if (TxtMarketEmpty is not null)
        {
            TxtMarketEmpty.Text = Localization.Get("Plugins_MarketEmpty");
            TxtMarketEmpty.Visibility = _marketRows.Count == 0 && _marketLoaded ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static string BuildMarketStats(PluginMarketEntry entry)
    {
        var parts = new List<string>();
        if (entry.Rating is double rating) parts.Add(string.Format(Localization.Get("Plugins_Rating"), rating.ToString("0.0")));
        if (entry.Downloads is long downloads) parts.Add(string.Format(Localization.Get("Plugins_Downloads"), downloads));
        if (entry.HasPublisherSignature) parts.Add(Localization.Get("Plugins_Signed"));
        return string.Join("  ·  ", parts);
    }

    private async void MarketInstall_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not MarketRow row || _plugins is null) return;
        if (row.CanInstall is false) return;

        var button = sender as Button;
        if (button is not null) button.IsEnabled = false;
        try
        {
            var result = await Market.InstallAsync(row.Entry, _plugins);
            if (TxtMarketStatus is not null)
            {
                TxtMarketStatus.Text = result.Success
                    ? string.Format(Localization.Get("Plugins_MarketInstalledOk"), row.Name)
                    : string.Format(Localization.Get("Plugins_MarketInstallFailed"), result.Status.ToString());
            }
            RefreshPluginList();
            RenderMarketRows();
        }
        catch (Exception ex)
        {
            if (TxtMarketStatus is not null)
                TxtMarketStatus.Text = string.Format(Localization.Get("Plugins_MarketInstallFailed"), ex.Message);
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    private void MarketSearch_TextChanged(object sender, TextChangedEventArgs e) => RenderMarketRows();

    private void DisposeMarket()
    {
        _market?.Dispose();
        _market = null;
    }

    // ── 其它入口 ──

    private void InstallPluginFromFile_Click(object sender, RoutedEventArgs e)
    {
        if (_plugins is null) return;
        var dialog = new OpenFileDialog
        {
            Title = Localization.Get("Plugins_InstallFromFile"),
            Filter = "Plugin package (*.zip)|*.zip|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            if (!_plugins.ImportPlugin(dialog.FileName, replaceExisting: true, out var error))
            {
                MessageBox.Show(this, string.IsNullOrWhiteSpace(error) ? Localization.Get("Plugins_ImportFailed") : error,
                    Localization.Get("Plugins_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Localization.Get("Plugins_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RefreshPluginList();
        if (TxtMarketStatus is not null) TxtMarketStatus.Text = string.Empty;
    }

    private void OpenPluginFolder_Click(object sender, RoutedEventArgs e)
    {
        _openPluginFolder?.Invoke();
        RefreshPluginList();
    }

    private void OpenPluginGuide_Click(object sender, RoutedEventArgs e) => _openPluginGuide?.Invoke();

    private void ReloadPlugins_Click(object sender, RoutedEventArgs e)
    {
        try { _plugins?.Reload(); } catch { }
        RefreshPluginList();
        RenderMarketRows();
    }

    private sealed class PluginRow
    {
        public string Id { get; init; } = string.Empty;
        public PluginManifest? Manifest { get; init; }
        public string Name { get; init; } = string.Empty;
        public string VersionText { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string MetaText { get; init; } = string.Empty;
        public string StatusText { get; init; } = string.Empty;
        public bool Enabled { get; init; }
        public string ToggleText { get; init; } = string.Empty;
        public bool HasSettings { get; init; }
    }

    private sealed class MarketRow
    {
        public PluginMarketEntry Entry { get; init; } = new();
        public string Name { get; init; } = string.Empty;
        public string VersionText { get; init; } = string.Empty;
        public string AuthorText { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string StatsText { get; init; } = string.Empty;
        public string ActionText { get; init; } = string.Empty;
        public bool CanInstall { get; init; }
    }
}
