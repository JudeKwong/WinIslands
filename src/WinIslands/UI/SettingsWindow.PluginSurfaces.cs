using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 插件声明的两处挂载点：
///   · components → 「组件」页的「插件组件」区：开关 + 上移/下移；
///   · pages      → 「页面管理」的「插件页面」区：开关 + 上移/下移 + 设置。
/// 状态写进 settings.json 的 PluginComponent*/PluginPage* 字典，键为 "插件id/条目id"。
/// </summary>
public partial class SettingsWindow : Window
{
    private List<PluginSurfaceRow> _pluginComponentRows = new();
    private List<PluginSurfaceRow> _pluginPageRows = new();

    internal sealed class PluginSurfaceRow
    {
        public string Key { get; init; } = "";
        public string PluginId { get; init; } = "";
        public string ItemId { get; init; } = "";
        public string PluginName { get; init; } = "";
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public int Order { get; init; }
        public bool Enabled { get; init; }
        public string ToggleText => Enabled ? Localization.Get("Plugins_Disable") : Localization.Get("Plugins_Enable");
        public PluginManifest? Manifest { get; init; }
    }

    internal void RefreshPluginSurfaces()
    {
        if (_plugins is null)
        {
            _pluginComponentRows = new List<PluginSurfaceRow>();
            _pluginPageRows = new List<PluginSurfaceRow>();
        }
        else
        {
            var settings = _service.Current;
            var components = new List<PluginSurfaceRow>();
            var pages = new List<PluginSurfaceRow>();

            foreach (var plugin in _plugins.Plugins)
            {
                foreach (var c in plugin.Components)
                {
                    var key = plugin.Id + "/" + c.Id;
                    var hidden = settings.PluginComponentDisabled.TryGetValue(key, out var disabled) && disabled;
                    components.Add(new PluginSurfaceRow
                    {
                        Key = key,
                        PluginId = plugin.Id,
                        ItemId = c.Id,
                        PluginName = plugin.Name,
                        Name = string.IsNullOrWhiteSpace(c.Name) ? c.Id : c.Name,
                        Description = c.Description,
                        Order = settings.PluginComponentOrder.TryGetValue(key, out var order) ? order : c.Order,
                        Enabled = !hidden,
                        Manifest = plugin,
                    });
                }

                foreach (var pg in plugin.Pages)
                {
                    var key = plugin.Id + "/" + pg.Id;
                    var hidden = settings.PluginPageHidden.TryGetValue(key, out var h) && h;
                    pages.Add(new PluginSurfaceRow
                    {
                        Key = key,
                        PluginId = plugin.Id,
                        ItemId = pg.Id,
                        PluginName = plugin.Name,
                        Name = string.IsNullOrWhiteSpace(pg.Title) ? pg.Id : pg.Title,
                        Description = pg.Description,
                        Order = settings.PluginPageOrder.TryGetValue(key, out var order) ? order : pg.Order,
                        Enabled = !hidden,
                        Manifest = plugin,
                    });
                }
            }

            _pluginComponentRows = components.OrderBy(r => r.Order).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToList();
            _pluginPageRows = pages.OrderBy(r => r.Order).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (PluginComponentList is not null) PluginComponentList.ItemsSource = _pluginComponentRows;
        if (PluginPageList is not null) PluginPageList.ItemsSource = _pluginPageRows;
        if (TxtPluginComponentsEmpty is not null)
        {
            TxtPluginComponentsEmpty.Text = "还没有插件声明组件。插件在 plugin.json 的 components 里声明后，这里会出现开关与排序。";
            TxtPluginComponentsEmpty.Visibility = _pluginComponentRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (TxtPluginPagesEmpty is not null)
        {
            TxtPluginPagesEmpty.Text = "还没有插件声明页面。插件在 plugin.json 的 pages 里声明后，这里会出现开关、排序与设置。";
            TxtPluginPagesEmpty.Visibility = _pluginPageRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void PluginComponentToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginSurfaceRow row) return;
        _service.Update(s => s.PluginComponentDisabled[row.Key] = row.Enabled);
        RefreshPluginSurfaces();
    }

    private void PluginPageToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginSurfaceRow row) return;
        _service.Update(s => s.PluginPageHidden[row.Key] = row.Enabled);
        RefreshPluginSurfaces();
    }

    private void PluginComponentUp_Click(object sender, RoutedEventArgs e) => MoveSurfaceRow(sender, _pluginComponentRows, -1, component: true);
    private void PluginComponentDown_Click(object sender, RoutedEventArgs e) => MoveSurfaceRow(sender, _pluginComponentRows, +1, component: true);
    private void PluginPageUp_Click(object sender, RoutedEventArgs e) => MoveSurfaceRow(sender, _pluginPageRows, -1, component: false);
    private void PluginPageDown_Click(object sender, RoutedEventArgs e) => MoveSurfaceRow(sender, _pluginPageRows, +1, component: false);

    private void MoveSurfaceRow(object sender, List<PluginSurfaceRow> rows, int delta, bool component)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginSurfaceRow row) return;
        var index = rows.FindIndex(r => r.Key == row.Key);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= rows.Count) return;

        // 交换两行的顺序值并落盘，下标本身不入库，避免插件增删后错位。
        var other = rows[target];
        var newOrder = new List<(string Key, int Order)>
        {
            (row.Key, other.Order),
            (other.Key, row.Order),
        };
        _service.Update(s =>
        {
            foreach (var (key, order) in newOrder)
            {
                if (component) s.PluginComponentOrder[key] = order;
                else s.PluginPageOrder[key] = order;
            }
        });
        RefreshPluginSurfaces();
    }

    private void PluginPageSettings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PluginSurfaceRow row || row.Manifest is null || _plugins is null) return;

        var dark = _service.Current.Theme switch
        {
            WinIslands.Services.ThemeMode.Light => false,
            WinIslands.Services.ThemeMode.Dark => true,
            _ => ThemeHelper.IsSystemDark(),
        };

        try
        {
            var dialog = new PluginConfigWindow(_plugins, row.Manifest, RefreshPluginSurfaces, dark) { Owner = this };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin page settings dialog failed: {ex.Message}");
        }
        RefreshPluginSurfaces();
    }
}