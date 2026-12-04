using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinIslands.Services;
// UseWindowsForms 的隐式 using 会引入 System.Windows.Forms，这里显式消除事件参数类型歧义
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using Color = System.Windows.Media.Color;

namespace WinIslands.UI;

/// <summary>
/// 快速启动器（Spotlight 风格）：Ctrl+Space 弹出，模糊搜索开始菜单程序 / 系统工具 / 网址，
/// 回车用 ShellExecute 启动。只读取本地开始菜单，不联网、不收集任何数据。
/// </summary>
public partial class QuickLauncherWindow : Window
{
    private readonly ThemeService _theme;
    private readonly SettingsService? _settings;
    private readonly List<LauncherItem> _all = new();
    private bool _suppressHide; // 展示瞬间的 Deactivated 不触发隐藏

    // 性能：扫描/枚举/剪贴板都做缓存，避免每次按键都做磁盘与 Win32 调用。
    private readonly List<(IntPtr Hwnd, string Title)> _windowCache = new();
    private DateTime _windowCacheAtUtc = DateTime.MinValue;
    private string _clipboardCache = "";
    private DateTime _clipboardCacheAtUtc = DateTime.MinValue;

    public enum LauncherItemKind { Launch, CopyText, SwitchWindow }

    /// <summary>一条结果：Path 可能是 .lnk / 命令 / URL / 要复制的文本 / 窗口句柄。</summary>
    public sealed record LauncherItem(string Name, string Path, string Glyph, LauncherItemKind Kind = LauncherItemKind.Launch);

    public QuickLauncherWindow(ThemeService theme, SettingsService? settings = null)
    {
        InitializeComponent();
        _theme = theme;
        _settings = settings;
        _theme.ThemeChanged += (_, _) => ApplyTheme();
        ApplyTheme();
        // 系统工具立即可用；开始菜单在后台扫描，完成后自动刷新结果。
        foreach (var tool in SystemTools()) _all.Add(tool);
        _ = LoadAppsAsync();
        Localization.LanguageChanged += (_, _) => ApplyStrings();
        ApplyStrings();
    }

    private void ApplyStrings()
    {
        EmptyHint.Text = Localization.Get("Launcher_Empty");
        FootHint.Text = Localization.Get("Launcher_Foot");
        SearchBox.ToolTip = Localization.Get("Launcher_Placeholder");
    }

    private void ApplyTheme()
    {
        Root.Background = null;
        var glassTint = new SolidColorBrush(_theme.IsDark ? Color.FromRgb(0x14, 0x14, 0x1B) : Color.FromRgb(0xF2, 0xF4, 0xFA));
        glassTint.Freeze();
        GlassSurface.TintBrush = glassTint;
        GlassSurface.IsDark = _theme.IsDark;
        Root.BorderBrush = _theme.CardBorder;
        Foreground = _theme.TextPrimary;
        SearchBox.Foreground = _theme.TextPrimary;
        SearchBox.CaretBrush = _theme.TextPrimary;
        SearchShell.Background = _theme.ButtonHoverBrush;
        SearchShell.BorderBrush = _theme.CardBorder;
        if (FindResource("HighlightBrush") is SolidColorBrush hl && _theme.AccentBorderBrush is SolidColorBrush ab)
        {
            // 选中行用强调色（更醒目）
            hl.Color = Color.FromArgb(90, ab.Color.R, ab.Color.G, ab.Color.B);
        }
    }

    /// <summary>列出常用系统工具（可直接 ShellExecute 的 exe / URI）。</summary>
    private static IEnumerable<LauncherItem> SystemTools()
    {
        var tools = new (string Name, string Path, string Glyph)[]
        {
            ("Windows 设置", "ms-settings:", "\uE713"),
            ("记事本", "notepad.exe", "\uE8A5"),
            ("计算器", "calc.exe", "\uE8EF"),
            ("命令提示符", "cmd.exe", "\uE756"),
            ("控制面板", "control.exe", "\uE713"),
            ("任务管理器", "taskmgr.exe", "\uE71D"),
            ("画图", "mspaint.exe", "\uE71D"),
            ("远程桌面连接", "mstsc.exe", "\uE71D"),
        };
        foreach (var t in tools) yield return new LauncherItem(t.Name, t.Path, t.Glyph);
    }

    /// <summary>后台扫描开始菜单 .lnk（用户 + 公共），完成后在 UI 线程合并，避免窗口首次弹出卡顿。</summary>
    private async Task LoadAppsAsync()
    {
        try
        {
            var scanned = await Task.Run(ScanApps).ConfigureAwait(true);
            var seen = new HashSet<string>(_all.Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var item in scanned)
                if (seen.Add(item.Name)) { _all.Add(item); added++; }
            if (added > 0 && IsVisible) Refilter();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"快速启动器扫描开始菜单失败: {ex.Message}");
        }
    }

    private static List<LauncherItem> ScanApps()
    {
        var list = new List<LauncherItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        foreach (var dir in dirs)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileNameWithoutExtension(lnk);
                    if (!seen.Add(name)) continue;
                    list.Add(new LauncherItem(name, lnk, "\uE71D"));
                }
            }
            catch { /* 无权限目录跳过 */ }
        }
        return list;
    }

    /// <summary>刷新结果列表：空查询显示前 20 个；否则前缀匹配优先，其次包含匹配；网址/路径放到最前。</summary>
    private void Refilter()
    {
        var q = SearchBox.Text.Trim();
        var list = new List<LauncherItem>();
        if (q.Length == 0)
        {
            list.AddRange(_all.Take(22));
        }
        else
        {
            var lower = q.ToLowerInvariant();
            list.AddRange(SmartQuery(q));
            if (IsUrlLike(q)) list.Add(new LauncherItem(q, q, "\uE774")); // 直接打开网址
            var starts = _all.Where(i => i.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                             .OrderBy(i => i.Name.Length);
            var contains = _all.Where(i => !i.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) &&
                                           i.Name.IndexOf(lower, StringComparison.OrdinalIgnoreCase) >= 0)
                               .OrderBy(i => i.Name.Length);
            list.AddRange(starts);
            list.AddRange(contains);
            if (list.Count > 30) list = list.Take(30).ToList();
        }
        ResultList.ItemsSource = list;
        if (list.Count > 0) ResultList.SelectedIndex = 0;
        EmptyHint.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool IsUrlLike(string q) =>
        q.Contains("://", StringComparison.OrdinalIgnoreCase) ||
        (q.Contains('.') && !q.Contains(' ') && !q.Contains('\\') && !Path.IsPathRooted(q));

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Refilter();

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down) { MoveSelection(1); e.Handled = true; }
        else if (e.Key == Key.Up) { MoveSelection(-1); e.Handled = true; }
        else if (e.Key == Key.Enter) { LaunchSelected(); e.Handled = true; }
        else if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
    }

    private void MoveSelection(int delta)
    {
        if (ResultList.Items.Count == 0) return;
        var idx = ResultList.SelectedIndex < 0 ? 0 : Math.Clamp(ResultList.SelectedIndex + delta, 0, ResultList.Items.Count - 1);
        ResultList.SelectedIndex = idx;
        ResultList.ScrollIntoView(ResultList.Items[idx]);
    }

    private void LaunchSelected()
    {
        if (ResultList.SelectedItem is LauncherItem item) { Launch(item); Hide(); }
        else
        {
            var q = SearchBox.Text.Trim();
            if (q.Length > 0 && IsUrlLike(q)) { Launch(q); Hide(); }
        }
    }

    private void ResultList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultList.SelectedItem is LauncherItem item) { Launch(item.Path); Hide(); }
    }

    private void Launch(LauncherItem item)
    {
        switch (item.Kind)
        {
            case LauncherItemKind.CopyText:
                try { Clipboard.SetText(item.Path); } catch (Exception ex) { AppLogger.Warn($"剪贴板写入失败: {ex.Message}"); }
                return;
            case LauncherItemKind.SwitchWindow:
                if (long.TryParse(item.Path, out var raw))
                {
                    var hwnd = new IntPtr(raw);
                    ShowWindow(hwnd, 9); // SW_RESTORE
                    SetForegroundWindow(hwnd);
                }
                return;
            default:
                Launch(item.Path);
                return;
        }
    }

    private void Launch(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"快速启动器启动失败: {path} ({ex.Message})");
            EmptyHint.Text = $"{Localization.Get("Launcher_Empty")}\n{path}";
        }
    }

    /// <summary>计算器 / 单位换算 / 剪贴板 / 窗口切换等智能结果（受设置开关控制）。</summary>
    private IEnumerable<LauncherItem> SmartQuery(string q)
    {
        var s = _settings?.Current;
        var results = new List<LauncherItem>();

        if (s?.LauncherCalculatorEnabled != false && LauncherMath.TryCalculate(q, out var calc))
            results.Add(new LauncherItem($"= {calc}", calc, "\uE8EF", LauncherItemKind.CopyText));

        if (s?.LauncherUnitConvertEnabled != false && LauncherMath.TryConvertUnit(q, out var conv))
            results.Add(new LauncherItem(conv, conv, "\uE8EF", LauncherItemKind.CopyText));

        if (s?.LauncherClipboardEnabled != false)
        {
            var text = GetClipboardTextCached();
            if (!string.IsNullOrWhiteSpace(text) && text.Length < 2000
                && (q.Length == 0 || text.Contains(q, StringComparison.OrdinalIgnoreCase)))
                results.Add(new LauncherItem("剪贴板: " + Preview(text), text, "\uE77F", LauncherItemKind.CopyText));
        }

        if (s?.LauncherWindowSwitchEnabled != false && q.Length > 0)
        {
            foreach (var (hwnd, title) in GetWindowsCached())
            {
                if (title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                results.Add(new LauncherItem("切换到窗口: " + title, hwnd.ToInt64().ToString(), "\uE737", LauncherItemKind.SwitchWindow));
                if (results.Count >= 6) break;
            }
        }
        return results;
    }

    private static string Preview(string text)
    {
        var one = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return one.Length <= 60 ? one : one[..60] + "…";
    }

    private string GetClipboardTextCached()
    {
        var now = DateTime.UtcNow;
        if ((now - _clipboardCacheAtUtc).TotalMilliseconds < 500) return _clipboardCache;
        _clipboardCacheAtUtc = now;
        try { _clipboardCache = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch { _clipboardCache = ""; /* 剪贴板被其它进程占用 */ }
        return _clipboardCache;
    }

    private IReadOnlyList<(IntPtr Hwnd, string Title)> GetWindowsCached()
    {
        var now = DateTime.UtcNow;
        if ((now - _windowCacheAtUtc).TotalSeconds < 1.5) return _windowCache;
        _windowCache.Clear();
        _windowCache.AddRange(EnumerateWindows());
        _windowCacheAtUtc = now;
        return _windowCache;
    }

    private static IEnumerable<(IntPtr Hwnd, string Title)> EnumerateWindows()
    {
        var list = new List<(IntPtr, string)>();
        var self = Process.GetCurrentProcess().Id;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var len = GetWindowTextLength(h);
            if (len <= 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            var title = sb.ToString().Trim();
            if (title.Length == 0 || title is "Program Manager" or "Windows Input Experience") return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == self) return true;
            list.Add((h, title));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>显示/隐藏（全局快捷键调用）。</summary>
    public void Toggle()
    {
        if (IsVisible) { Hide(); return; }
        SearchBox.Text = string.Empty;
        Refilter();
        ApplyStrings();
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Top + wa.Height * 0.16;
        _suppressHide = true;
        Show();
        Activate();
        _suppressHide = false;
        SearchBox.Focus();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (!_suppressHide && IsVisible) Hide(); // 点击其它窗口自动收起
    }
}
