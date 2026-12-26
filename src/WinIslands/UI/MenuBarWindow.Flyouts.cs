using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 菜单栏右侧状态项的可点击面板：后台应用（后台窗口列表）、电池、网络、搜索、控制中心、日历。
/// 每个面板都是圆角 + 液态玻璃的 ContextMenu（复用 <see cref="GlassMenuStyler"/>），
/// 点击菜单栏右侧对应的按钮 / 日期 / 时钟时打开。
/// </summary>
public partial class MenuBarWindow
{
    private ContextMenu? _calendarMenu, _batteryMenu, _networkMenu, _controlCenterMenu, _backgroundAppsMenu;
    private MenuItem? _calendarHost, _batteryHost, _networkHost, _controlCenterHost, _backgroundAppsHost;
    private DockAppsWindow? _searchWindow;

    private bool IsZh => (Localization.CurrentLanguage ?? "zh-CN").StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private TextBlock FlyLabel(string text, double size = 12.5, bool bold = false, double opacity = 1.0) => new()
    {
        Text = text,
        Foreground = _textBrush,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Opacity = opacity,
    };

    private Button FlyButton(string text, Action click)
    {
        var b = new Button
        {
            Content = text,
            Style = (Style)FindResource("MenuBarButton"),
            Foreground = _textBrush,
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 2),
            Cursor = Cursors.Hand,
            Focusable = false,
        };
        b.Click += (_, _) => click();
        return b;
    }

    private ContextMenu EnsureFlyout(ref ContextMenu? menu, ref MenuItem? host, Button anchor)
    {
        if (menu is null)
        {
            menu = GlassMenuStyler.CreateMenu(_settings, IsDarkTheme(), out var glass);
            _menus.Add(menu);
            _menuGlasses.Add(glass);
            host = new MenuItem { StaysOpenOnClick = true, Focusable = false };
            menu.Items.Add(host);
            anchor.ContextMenu = menu;
        }
        return menu;
    }

    private void ShowFlyout(ref ContextMenu? menu, ref MenuItem? host, Button anchor, Func<FrameworkElement> build)
    {
        EnsureFlyout(ref menu, ref host, anchor);
        var content = build();
        host!.Header = content;
        menu!.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        var width = double.IsFinite(content.Width) && content.Width > 0 ? content.Width : 260;
        // 这些按钮都在右侧：让面板右缘与按钮右缘对齐（WPF 会自动把面板推回屏幕内）。
        menu.HorizontalOffset = -Math.Max(0, width + 30 - anchor.ActualWidth);
        menu.VerticalOffset = 3;
        _activeMenu = menu;
        _activeMenuAnchor = anchor;
        menu.IsOpen = true;
    }

    // ── 日历（日期 / 时钟） ─────────────────────────────────────

    private void CalendarButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b) ShowFlyout(ref _calendarMenu, ref _calendarHost, b, BuildCalendarContent);
    }

    private FrameworkElement BuildCalendarContent()
    {
        var now = DateTime.Now;
        var root = new StackPanel { Width = 262 };
        root.Children.Add(FlyLabel(IsZh ? now.ToString("yyyy年M月") : now.ToString("MMMM yyyy"), 14, true));
        root.Children.Add(FlyLabel(IsZh ? now.ToString("M月d日 dddd") : now.ToString("dddd, MMM d"), 11.5, false, 0.65));

        var grid = new UniformGrid { Columns = 7, Rows = 6, Margin = new Thickness(0, 8, 0, 0) };
        var names = IsZh ? new[] { "一", "二", "三", "四", "五", "六", "日" } : new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" };
        foreach (var n in names)
        {
            grid.Children.Add(new TextBlock
            {
                Text = n,
                Foreground = _textBrush,
                Opacity = 0.55,
                FontSize = 10.5,
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(0, 2, 0, 4),
            });
        }

        var today = DateTime.Today;
        var first = new DateTime(today.Year, today.Month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7; // 周一为一周的开始
        var days = DateTime.DaysInMonth(today.Year, today.Month);
        for (var i = 0; i < 42; i++)
        {
            var day = i - offset + 1;
            if (day < 1 || day > days) { grid.Children.Add(new Border()); continue; }
            var isToday = day == today.Day;
            grid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = isToday ? _theme.AccentBrush : new SolidColorBrush(Colors.Transparent),
                Height = 28,
                Child = new TextBlock
                {
                    Text = day.ToString(),
                    Foreground = isToday ? Brushes.White : _textBrush,
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }
        root.Children.Add(grid);
        return root;
    }

    // ── 电池 ───────────────────────────────────────────────────

    private void BatteryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b) ShowFlyout(ref _batteryMenu, ref _batteryHost, b, BuildBatteryContent);
    }

    private FrameworkElement BuildBatteryContent()
    {
        var root = new StackPanel { Width = 250 };
        root.Children.Add(FlyLabel(IsZh ? "电池" : "Battery", 13.5, true));
        root.Children.Add(FlyLabel(_hasBattery && _batteryPercent >= 0 ? $"{_batteryPercent}%" : "—", 26, true));
        string status;
        if (!_hasBattery) status = IsZh ? "未检测到电池（可能是台式机）" : "No battery detected";
        else if (_batteryCharging) status = IsZh ? "已接通电源 · 正在充电" : "Plugged in · Charging";
        else status = IsZh ? "使用电池" : "On battery";
        root.Children.Add(FlyLabel(status, 12, false, 0.75));
        root.Children.Add(FlyButton(IsZh ? "电源和电池设置…" : "Power & battery settings…", () => OpenUrl("ms-settings:batterysaver")));
        return root;
    }

    // ── 网络 ───────────────────────────────────────────────────

    private void NetworkButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b) ShowFlyout(ref _networkMenu, ref _networkHost, b, BuildNetworkContent);
    }

    private FrameworkElement BuildNetworkContent()
    {
        var root = new StackPanel { Width = 280 };
        root.Children.Add(FlyLabel(IsZh ? "网络" : "Network", 13.5, true));
        var online = false;
        try { online = NetworkInterface.GetIsNetworkAvailable(); } catch { }
        root.Children.Add(FlyLabel(online ? (IsZh ? "已连接" : "Connected") : (IsZh ? "未连接" : "Not connected"), 12, false, 0.85));

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()
                         .Where(n => n.OperationalStatus == OperationalStatus.Up
                                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                                     && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                         .Take(3))
            {
                var type = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    ? "Wi‑Fi"
                    : ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                        ? (IsZh ? "以太网" : "Ethernet")
                        : ni.NetworkInterfaceType.ToString();
                root.Children.Add(FlyLabel($"{type} · {ni.Name}", 11.5, false, 0.7));
            }
        }
        catch { /* 忽略 */ }

        var wifiInfo = FlyLabel(IsZh ? "正在读取 Wi‑Fi 信息…" : "Reading Wi‑Fi info…", 11, false, 0.6);
        root.Children.Add(wifiInfo);
        var wifiList = new StackPanel();
        root.Children.Add(wifiList);

        // netsh 查询可能要几百毫秒到几秒（Wi‑Fi 服务未运行 / 正在扫描）：放到后台线程，不阻塞面板弹出与悬停切换。
        _ = Task.Run(() => (TryGetCurrentWifiSsid(), TryGetWifiNetworks())).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    wifiInfo.Visibility = Visibility.Collapsed;
                    var (ssid, networks) = task.Result;
                    if (!string.IsNullOrWhiteSpace(ssid))
                        wifiList.Children.Add(FlyLabel(IsZh ? $"当前 Wi‑Fi：{ssid}" : $"Wi‑Fi: {ssid}", 12, false, 0.9));
                    if (networks.Count > 0)
                    {
                        wifiList.Children.Add(FlyLabel(IsZh ? "可用网络（点击连接）" : "Available networks (click to join)", 11.5, true, 0.75));
                        foreach (var ssidName in networks.Take(8))
                        {
                            var target = ssidName;
                            wifiList.Children.Add(FlyButton(target, () => ConnectWifi(target)));
                        }
                    }
                    else
                    {
                        wifiList.Children.Add(FlyLabel(IsZh ? "没有可用的 Wi‑Fi 网络列表（无线服务未运行或没有无线网卡）。" : "No Wi‑Fi network list available.", 11, false, 0.6));
                    }
                }
                catch { /* 面板可能已关闭 */ }
            }));
        }, TaskScheduler.Default);

        root.Children.Add(FlyButton(IsZh ? "网络和 Internet 设置…" : "Network & Internet settings…", () => OpenUrl("ms-settings:network-wifi")));
        return root;
    }

    private static string RunNetsh(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c chcp 65001>nul & netsh {args}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p is null) return string.Empty;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return output;
        }
        catch { return string.Empty; }
    }

    private static string TryGetCurrentWifiSsid()
    {
        try
        {
            foreach (var line in RunNetsh("wlan show interfaces").Split('\n'))
            {
                var t = line.Trim();
                if (!t.StartsWith("SSID", StringComparison.OrdinalIgnoreCase) || t.StartsWith("BSSID", StringComparison.OrdinalIgnoreCase)) continue;
                var idx = t.IndexOf(':');
                if (idx < 0) continue;
                var value = t[(idx + 1)..].Trim();
                if (value.Length > 0) return value;
            }
        }
        catch { /* 忽略 */ }
        return string.Empty;
    }

    private static List<string> TryGetWifiNetworks()
    {
        var names = new List<string>();
        try
        {
            foreach (var line in RunNetsh("wlan show networks mode=bssid").Split('\n'))
            {
                var t = line.Trim();
                if (!t.StartsWith("SSID ", StringComparison.OrdinalIgnoreCase)) continue;
                var idx = t.IndexOf(':');
                if (idx < 0) continue;
                var value = t[(idx + 1)..].Trim();
                if (value.Length > 0 && !names.Contains(value)) names.Add(value);
            }
        }
        catch { /* 忽略 */ }
        return names;
    }

    private void ConnectWifi(string ssid)
    {
        try
        {
            Process.Start(new ProcessStartInfo("netsh", $"wlan connect name=\"{ssid.Replace("\"", string.Empty)}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }
        catch { /* 忽略 */ }
        _networkMenu!.IsOpen = false;
    }

    // ── 控制中心 ───────────────────────────────────────────────

    private void ControlCenterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b) ShowFlyout(ref _controlCenterMenu, ref _controlCenterHost, b, BuildControlCenterContent);
    }

    private FrameworkElement BuildControlCenterContent()
    {
        var root = new StackPanel { Width = 292 };
        root.Children.Add(FlyLabel(IsZh ? "控制中心" : "Control Center", 13.5, true));
        _ = QuickSwitchService.RefreshRadiosAsync();

        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 4) };

        Button? wifi = null;
        wifi = FlyButton(string.Empty, async () =>
        {
            var target = !QuickSwitchService.IsWifiOn;
            wifi!.IsEnabled = false;
            await QuickSwitchService.SetRadioAsync(false, target);
            wifi.Content = FlyLabel($"Wi‑Fi：{(QuickSwitchService.IsWifiOn ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
            wifi.IsEnabled = true;
        });
        wifi.Content = FlyLabel($"Wi‑Fi：{(QuickSwitchService.IsWifiOn ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
        grid.Children.Add(wifi);

        Button? bt = null;
        bt = FlyButton(string.Empty, async () =>
        {
            var target = !QuickSwitchService.IsBluetoothOn;
            bt!.IsEnabled = false;
            await QuickSwitchService.SetRadioAsync(true, target);
            bt.Content = FlyLabel($"蓝牙：{(QuickSwitchService.IsBluetoothOn ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
            bt.IsEnabled = true;
        });
        bt.Content = FlyLabel($"蓝牙：{(QuickSwitchService.IsBluetoothOn ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
        grid.Children.Add(bt);

        Button? night = null;
        night = FlyButton(string.Empty, () =>
        {
            QuickSwitchService.ToggleNightMode();
            night!.Content = FlyLabel($"夜间模式：{(QuickSwitchService.IsNightMode ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
        });
        night.Content = FlyLabel($"夜间模式：{(QuickSwitchService.IsNightMode ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
        grid.Children.Add(night);

        Button? mute = null;
        mute = FlyButton(string.Empty, () =>
        {
            QuickSwitchService.ToggleMute();
            mute!.Content = FlyLabel($"静音：{(QuickSwitchService.IsMuted ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
        });
        mute.Content = FlyLabel($"静音：{(QuickSwitchService.IsMuted ? (IsZh ? "开" : "On") : (IsZh ? "关" : "Off"))}", 12);
        grid.Children.Add(mute);
        root.Children.Add(grid);

        root.Children.Add(FlyLabel(IsZh ? "音量" : "Volume", 11.5, true, 0.75));
        try
        {
            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Width = 262,
                Margin = new Thickness(0, 2, 0, 6),
                IsMoveToPointEnabled = true,
                Value = Math.Clamp((SystemVolume.GetVolume() ?? 0.5) * 100.0, 0, 100),
            };
            slider.ValueChanged += (_, args) =>
            {
                try { SystemVolume.SetVolume(Math.Clamp(args.NewValue / 100.0, 0, 1)); } catch { /* 忽略 */ }
            };
            root.Children.Add(slider);
        }
        catch { /* 忽略音量读取失败 */ }

        root.Children.Add(FlyButton(IsZh ? "Windows 设置…" : "Windows settings…", () => OpenUrl("ms-settings:")));
        root.Children.Add(FlyButton(IsZh ? "任务管理器" : "Task Manager", () => LaunchTool("taskmgr.exe")));
        return root;
    }

    // ── 后台应用（托盘位置） ─────────────────────────────────────

    private void BackgroundAppsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b) ShowFlyout(ref _backgroundAppsMenu, ref _backgroundAppsHost, b, BuildBackgroundAppsContent);
    }

    private FrameworkElement BuildBackgroundAppsContent()
    {
        var root = new StackPanel { Width = 330 };
        root.Children.Add(FlyLabel(IsZh ? "后台应用" : "Background apps", 13.5, true));

        List<RunningAppInfo> running;
        try { running = DockRunningApps.Enumerate(); } catch { running = new List<RunningAppInfo>(); }

        var shown = 0;
        foreach (var app in running)
        {
            foreach (var window in app.Windows)
            {
                if (shown >= 16) break;
                var title = string.IsNullOrWhiteSpace(window.Title) ? app.Name : window.Title;
                if (title.Length > 46) title = title[..45] + "…";
                var handle = window.Handle;
                root.Children.Add(FlyButton($"{app.Name} — {title}", () =>
                {
                    DockAppLauncher.ActivateWindow(handle);
                    if (_backgroundAppsMenu is { } menu) menu.IsOpen = false;
                }));
                shown++;
            }
            if (shown >= 16) break;
        }
        if (shown == 0)
            root.Children.Add(FlyLabel(IsZh ? "没有正在运行的应用窗口。" : "No app windows are running.", 12, false, 0.7));
        return root;
    }

    // ── 搜索（打开应用库窗口） ───────────────────────────────────

    private void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_searchWindow is { IsLoaded: true })
            {
                _searchWindow.Activate();
                _searchWindow.FocusSearch();
                return;
            }
            var w = new DockAppsWindow(_settings, _theme);
            _searchWindow = w;
            w.Closed += (_, _) => { if (ReferenceEquals(_searchWindow, w)) _searchWindow = null; };
            w.Show();
            w.FocusSearch();
        }
        catch { /* 忽略 */ }
    }
}
