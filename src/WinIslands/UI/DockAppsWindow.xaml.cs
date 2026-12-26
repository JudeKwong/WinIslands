using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>Dock 的「应用库」窗口：搜索开始菜单里的应用，双击 / 启动，或固定 / 取消固定到 Dock。</summary>
public partial class DockAppsWindow : Window
{
    private sealed class AppRow
    {
        public string Name { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public string PinPath { get; init; } = string.Empty;
        public string Initial { get; init; } = "?";
        public System.Windows.Media.ImageSource? Icon { get; init; }
    }

    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private List<AppRow> _all = new();

    public DockAppsWindow(SettingsService settings, ThemeService theme)
    {
        _settings = settings;
        _theme = theme;
        InitializeComponent();
        Loaded += (_, _) => Load();
    }

    private void Load()
    {
        var rows = new List<AppRow>();
        try
        {
            foreach (var app in DockInstalledApps.Enumerate())
            {
                var name = app.Name.Trim();
                if (name.Length == 0) continue;
                rows.Add(new AppRow
                {
                    Name = name,
                    Path = app.PinPath,
                    PinPath = app.PinPath,
                    Initial = char.ToUpperInvariant(name[0]).ToString(),
                    Icon = DockAppInfo.GetIcon(app.PinPath),
                });
            }
        }
        catch { /* 应用库枚举失败时保持空列表 */ }
        _all = rows;
        ApplyFilter();
    }

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyFilter();

    /// <summary>把焦点放到搜索框（菜单栏「搜索」按钮打开时调用）。</summary>
    public void FocusSearch()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            TxtSearch.Focus();
            TxtSearch.SelectAll();
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ApplyFilter()
    {
        var query = (TxtSearch?.Text ?? string.Empty).Trim();
        IEnumerable<AppRow> rows = _all;
        if (query.Length > 0)
            rows = rows.Where(r => r.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                   || r.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
        AppList.ItemsSource = rows.ToList();
        if (AppList.Items.Count > 0 && AppList.SelectedItem is null)
            AppList.SelectedIndex = 0;
        UpdatePinButton();
    }

    private void UpdatePinButton()
    {
        if (BtnPin is null) return;
        var row = AppList.SelectedItem as AppRow;
        BtnPin.IsEnabled = row is not null;
        BtnLaunch.IsEnabled = row is not null;
        if (row is null) return;
        BtnPin.Content = IsPinned(row.PinPath) ? "从 Dock 移除" : "固定到 Dock";
    }

    private bool IsPinned(string path) =>
        (_settings.Current.DockPinnedApps ?? new List<string>())
            .Any(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase));

    private void AppList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => LaunchSelected();

    private void Launch_Click(object sender, RoutedEventArgs e) => LaunchSelected();

    private void LaunchSelected()
    {
        if (AppList.SelectedItem is not AppRow row) return;
        DockAppLauncher.TryLaunch(row.Path);
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if (AppList.SelectedItem is not AppRow row) return;
        if (IsPinned(row.PinPath))
        {
            _settings.Update(s =>
            {
                s.DockPinnedApps ??= new List<string>();
                s.DockPinnedApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), row.PinPath, StringComparison.OrdinalIgnoreCase));
            });
        }
        else
        {
            _settings.Update(s =>
            {
                s.DockPinnedApps ??= new List<string>();
                s.DockRecentApps ??= new List<string>();
                s.DockRecentApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), row.PinPath, StringComparison.OrdinalIgnoreCase));
                if (!s.DockPinnedApps.Any(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), row.PinPath, StringComparison.OrdinalIgnoreCase)))
                    s.DockPinnedApps.Add(row.PinPath);
            });
        }
        UpdatePinButton();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
