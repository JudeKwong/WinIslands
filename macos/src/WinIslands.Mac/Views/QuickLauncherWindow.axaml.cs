using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using WinIslands.Mac.Services;
using WinIslands.Mac.UI;
using WinIslands.Services;

namespace WinIslands.Mac.Views;

/// <summary>
/// macOS 快速启动器（Spotlight 风格）：扫描 /Applications、/System/Applications 与
/// ~/Applications，支持应用名模糊搜索、算式求值、单位换算、剪贴板搜索与窗口切换。
/// 全部本地完成，不联网；与 Windows 版共用 <see cref="LauncherMath"/>。
/// 快捷键走 Carbon，窗口枚举走 osascript + lsappinfo 降级，macOS 11 可用。
/// </summary>
public partial class QuickLauncherWindow : Window
{
    private enum RowKind { LaunchApp, CopyText, ClipboardText, SwitchWindow }

    private sealed class AppEntry
    {
        public required string Name { get; init; }
        public required string Path { get; init; }
    }

    private sealed class Row
    {
        public required string Title { get; init; }
        public required string Subtitle { get; init; }
        public required string Glyph { get; init; }
        public required IBrush TileBrush { get; init; }
        public required RowKind Kind { get; init; }
        public required string Payload { get; init; }
    }

    private static readonly string[] TilePalette =
    {
        "#0A84FF", "#30D158", "#FF9F0A", "#FF375F", "#BF5AF2",
        "#64D2FF", "#FFD60A", "#FF453A", "#5E5CE6", "#32D74B",
    };

    private readonly SettingsService _settings;
    private readonly List<AppEntry> _apps = new();
    private readonly List<MacWindowEntry> _windows = new();
    private TextBox? _searchBox;
    private ListBox? _list;
    private TextBlock? _emptyText;
    private TextBlock? _hintText;
    private bool _scanStarted;
    private bool _suppressHide;

    // 性能：剪贴板与窗口列表都缓存，避免每次按键都读剪贴板 / 起 osascript 子进程。
    private string _clipboardText = string.Empty;
    private DateTime _clipboardCacheAtUtc = DateTime.MinValue;
    private bool _clipboardLoading;
    private DateTime _windowCacheAtUtc = DateTime.MinValue;
    private bool _windowLoading;
    private string _windowHintNote = string.Empty;

    public QuickLauncherWindow(SettingsService settings)
    {
        _settings = settings;
        InitializeComponent();

        // 屏幕阅读器名称（模板内元素在加载完成后再补一次）。
        Accessibility.Apply(this);
        Loaded += (_, _) => Accessibility.Apply(this);

#if NET8_0_OR_GREATER
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
#else
        SystemDecorations = SystemDecorations.None;
#endif
        try { TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }; }
        catch { /* 旧系统不支持透明窗口时保留不透明背景 */ }

        var root = this.FindControl<Border>("Root");
        if (root is not null) root.Background = IslandTheme.BackgroundBrush(settings.Current);

        _searchBox = this.FindControl<TextBox>("SearchBox");
        _list = this.FindControl<ListBox>("ResultList");
        _emptyText = this.FindControl<TextBlock>("EmptyText");
        _hintText = this.FindControl<TextBlock>("HintText");

        if (_searchBox is not null)
        {
#if NET8_0_OR_GREATER
            _searchBox.PlaceholderText = "搜索应用/剪贴板/窗口，或输入 1+1、10 km to miles…";
#else
            _searchBox.Watermark = "搜索应用/剪贴板/窗口，或输入 1+1、10 km to miles…";
#endif
            _searchBox.TextChanged += (_, _) => RefreshRows();
        }
        if (_list is not null)
            _list.DoubleTapped += (_, _) => ActivateSelected();

        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            _suppressHide = true;
            _searchBox?.Focus();
            _searchBox?.SelectAll();
            RefreshRows();
            _suppressHide = false;
            if (!_scanStarted)
            {
                _scanStarted = true;
                await LoadAppsAsync();
            }
        };
        Deactivated += (_, _) =>
        {
            if (!_suppressHide) Hide();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>全局快捷键与菜单栏共用：可见时收起，否则定位到主屏上方并聚焦搜索框。</summary>
    public void ShowOrToggle()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        var screen = Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null);
        if (screen is not null)
        {
            var wa = screen.WorkingArea;
            var scaling = screen.Scaling <= 0 ? 1 : screen.Scaling;
            var w = (int)Math.Round(Width * scaling);
            var h = (int)Math.Round(Height * scaling);
            var left = wa.X + Math.Max(0, (wa.Width - w) / 2);
            var top = wa.Y + Math.Max(0, (int)Math.Round((wa.Height - h) * 0.28));
            Position = new PixelPoint(left, top);
        }

        Show();
        Activate();
        _searchBox?.Focus();
        _searchBox?.SelectAll();
    }

    private async Task LoadAppsAsync()
    {
        try
        {
            var scanned = await Task.Run(ScanApps);
            _apps.Clear();
            _apps.AddRange(scanned);
            if (IsVisible) RefreshRows();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("launcher scan failed: " + ex.Message);
        }
    }

    private static List<AppEntry> ScanApps()
    {
        var results = new List<AppEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new[]
        {
            "/Applications",
            "/System/Applications",
            Path.Combine(home, "Applications"),
        };

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            Walk(root, 2);
        }

        return results
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        void Walk(string dir, int depth)
        {
            try
            {
                foreach (var app in Directory.EnumerateDirectories(dir, "*.app", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileNameWithoutExtension(app);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (seen.Add(app)) results.Add(new AppEntry { Name = name, Path = app });
                }
            }
            catch { /* 权限不足的目录直接跳过 */ }

            if (depth <= 0) return;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (name.StartsWith(".", StringComparison.Ordinal) ||
                        name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                        continue;
                    Walk(sub, depth - 1);
                }
            }
            catch { }
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                e.Handled = true;
                break;
            case Key.Down:
                MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                ActivateSelected();
                e.Handled = true;
                break;
        }
    }

    private void MoveSelection(int delta)
    {
        if (_list is null || _list.ItemCount == 0) return;
        var index = Math.Clamp(_list.SelectedIndex + delta, 0, _list.ItemCount - 1);
        _list.SelectedIndex = index;
        _list.ScrollIntoView(index);
    }

    private void RefreshRows()
    {
        var query = (_searchBox?.Text ?? "").Trim();
        var settings = _settings.Current;
        var rows = new List<Row>();

        if (query.Length > 0)
        {
            if (settings.LauncherCalculatorEnabled && LauncherMath.TryCalculate(query, out var calculated))
                rows.Add(ResultRow("= " + calculated, "回车复制计算结果", "=", RowKind.CopyText, calculated));
            else if (settings.LauncherUnitConvertEnabled && LauncherMath.TryConvertUnit(query, out var converted))
                rows.Add(ResultRow(converted, "回车复制换算结果", "↔", RowKind.CopyText, converted));

            if (settings.LauncherClipboardEnabled)
            {
                EnsureClipboard();
                if (ClipboardRow(query) is { } clip) rows.Add(clip);
            }

            var matches = _apps
                .Where(a => a.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                            a.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
                .ThenBy(a => a.Name.Length)
                .Take(9);
            foreach (var app in matches)
                rows.Add(AppRow(app));

            if (settings.LauncherWindowSwitchEnabled)
            {
                EnsureWindows();
                foreach (var window in MatchWindows(query))
                    rows.Add(WindowRow(window));
            }
        }
        else
        {
            foreach (var app in _apps.Take(8))
                rows.Add(AppRow(app));
        }

        if (_list is not null)
        {
            _list.ItemsSource = rows;
            _list.SelectedIndex = rows.Count > 0 ? 0 : -1;
        }
        if (_emptyText is not null)
            _emptyText.IsVisible = rows.Count == 0;
        if (_hintText is not null)
        {
            _hintText.Text = _windowHintNote.Length > 0
                ? "↑↓ 选择 · ↵ 打开/复制 · esc 关闭 · " + _windowHintNote
                : "↑↓ 选择 · ↵ 打开/复制 · esc 关闭";
        }
    }

    /// <summary>剪贴板只在有查询时参与匹配，避免空状态出现噪音行。</summary>
    private Row? ClipboardRow(string query)
    {
        var text = _clipboardText;
        if (string.IsNullOrWhiteSpace(text) || text.Length >= 4000) return null;
        var flat = Flatten(text);
        if (flat.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0) return null;
        return new Row
        {
            Title = "剪贴板: " + Preview(flat),
            Subtitle = "回车复制完整文本",
            Glyph = "⎘",
            TileBrush = new SolidColorBrush(Color.Parse("#30D158")),
            Kind = RowKind.ClipboardText,
            Payload = text,
        };
    }

    private IEnumerable<MacWindowEntry> MatchWindows(string query)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var entry in _windows)
        {
            var title = entry.WindowTitle ?? string.Empty;
            if (!entry.AppName.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                !title.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                continue;
            if (!seen.Add(entry.ProcessId + "\u001f" + title)) continue;
            yield return entry;
            if (++count >= 6) yield break;
        }
    }

    private static Row WindowRow(MacWindowEntry entry)
    {
        var title = string.IsNullOrWhiteSpace(entry.WindowTitle) ? entry.AppName : entry.WindowTitle;
        return new Row
        {
            Title = "切换到窗口: " + title,
            Subtitle = string.IsNullOrWhiteSpace(entry.WindowTitle) ? "应用" : entry.AppName,
            Glyph = "▦",
            TileBrush = new SolidColorBrush(Color.Parse("#0A84FF")),
            Kind = RowKind.SwitchWindow,
            Payload = entry.ProcessId + "\u001f" + (entry.WindowTitle ?? string.Empty) + "\u001f" +
                      entry.BundleId + "\u001f" + entry.AppName,
        };
    }

    private static MacWindowEntry? TryParseWindowPayload(string payload)
    {
        var parts = payload.Split('\u001f');
        if (parts.Length < 4) return null;
        _ = int.TryParse(parts[0], out var pid);
        return new MacWindowEntry(parts[3], parts[1], pid, parts[2]);
    }

    private static string Flatten(string text)
        => text.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string Preview(string text)
        => text.Length <= 60 ? text : text[..60] + "…";

    private void EnsureClipboard()
    {
        if (_clipboardLoading) return;
        if ((DateTime.UtcNow - _clipboardCacheAtUtc) < TimeSpan.FromMilliseconds(700)) return;
        _clipboardLoading = true;
        _ = LoadClipboardAsync();
    }

    private async Task LoadClipboardAsync()
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) return;
#if NET8_0_OR_GREATER
            // Avalonia 12 把 GetTextAsync 换成了 TryGetTextAsync 扩展方法。
            var text = await clipboard.TryGetTextAsync().ConfigureAwait(true);
#else
            var text = await clipboard.GetTextAsync().ConfigureAwait(true);
#endif
            _clipboardText = text ?? string.Empty;
            _clipboardCacheAtUtc = DateTime.UtcNow;
            if (IsVisible) RefreshRows();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("launcher clipboard read failed: " + ex.Message);
        }
        finally
        {
            _clipboardLoading = false;
        }
    }

    private void EnsureWindows()
    {
        if (_windowLoading) return;
        if ((DateTime.UtcNow - _windowCacheAtUtc) < TimeSpan.FromSeconds(4)) return;
        _windowLoading = true;
        _ = LoadWindowsAsync();
    }

    private async Task LoadWindowsAsync()
    {
        try
        {
            var entries = await MacWindowSwitchService.ListAsync().ConfigureAwait(true);
            _windows.Clear();
            _windows.AddRange(entries);
            _windowCacheAtUtc = DateTime.UtcNow;
            _windowHintNote = entries.Count == 0 ? "窗口列表需在系统设置授权辅助功能" : string.Empty;
            if (IsVisible) RefreshRows();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("launcher window list failed: " + ex.Message);
        }
        finally
        {
            _windowLoading = false;
        }
    }

    private static Row AppRow(AppEntry app)
    {
        var glyph = app.Name.Length > 0 ? app.Name[0].ToString().ToUpperInvariant() : "?";
        var color = TilePalette[(int)((uint)app.Name.GetHashCode(StringComparison.OrdinalIgnoreCase) % TilePalette.Length)];
        return new Row
        {
            Title = app.Name,
            Subtitle = ShortenPath(app.Path),
            Glyph = glyph,
            TileBrush = new SolidColorBrush(Color.Parse(color)),
            Kind = RowKind.LaunchApp,
            Payload = app.Path,
        };
    }

    private static Row ResultRow(string title, string subtitle, string glyph, RowKind kind, string payload)
        => new()
        {
            Title = title,
            Subtitle = subtitle,
            Glyph = glyph,
            TileBrush = new SolidColorBrush(Color.Parse("#5E5CE6")),
            Kind = kind,
            Payload = payload,
        };

    private static string ShortenPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0 && path.StartsWith(home, StringComparison.Ordinal))
            return "~" + path[home.Length..];
        return path;
    }

    private void ActivateSelected()
    {
        if (_list?.SelectedItem is not Row row) return;
        try
        {
            switch (row.Kind)
            {
                case RowKind.CopyText:
                case RowKind.ClipboardText:
                    var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                    if (clipboard is not null) _ = clipboard.SetTextAsync(row.Payload);
                    break;
                case RowKind.SwitchWindow:
                    if (TryParseWindowPayload(row.Payload) is { } entry)
                        _ = MacWindowSwitchService.ActivateAsync(entry);
                    break;
                default:
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "/usr/bin/open",
                        UseShellExecute = false,
                        ArgumentList = { row.Payload },
                    });
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("launcher action failed: " + ex.Message);
        }
        Hide();
    }
}
