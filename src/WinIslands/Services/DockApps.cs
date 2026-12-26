using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinIslands.Services;

/// <summary>Dock 图标类型：普通应用，或内置入口（应用库 / 下载 / 回收站）。</summary>
public enum DockSlotKind
{
    App = 0,
    Apps = 1,
    Downloads = 2,
    Trash = 3,
}

/// <summary>一个应用的可见窗口（标题与未读徽标）。</summary>
public sealed record DockWindowInfo(IntPtr Handle, string Title, int Badge = 0);

/// <summary>Dock 中一个图标（固定应用、最近应用、运行中应用或内置入口）的纯数据描述。</summary>
public sealed record DockAppItem(
    string Key,
    string? ExePath,
    string Name,
    bool IsPinned,
    bool IsRunning,
    IntPtr WindowHandle)
{
    /// <summary>该应用当前所有可见顶层窗口（右键窗口列表 / 全部最小化 / Show All 使用）。</summary>
    public IReadOnlyList<DockWindowInfo> Windows { get; init; } = Array.Empty<DockWindowInfo>();

    /// <summary>从窗口标题 (N) 解析的徽标数字（0 = 无）。</summary>
    public int Badge { get; init; }

    /// <summary>是否位于「最近使用」区。</summary>
    public bool IsRecent { get; init; }

    /// <summary>内置入口类型（默认普通应用）。</summary>
    public DockSlotKind Kind { get; init; } = DockSlotKind.App;
}

/// <summary>一个运行中的应用（按 exe 路径归并后的全部可见窗口）。</summary>
public sealed record RunningAppInfo(string ExePath, string Name, IntPtr WindowHandle)
{
    public IReadOnlyList<DockWindowInfo> Windows { get; init; } = Array.Empty<DockWindowInfo>();
    public int Badge { get; init; }
}

/// <summary>
/// Dock 固定/运行中应用的合并规则（纯函数，便于测试）。
/// 固定应用保持用户顺序；运行中但未固定的应用追加在后并按名称排序；同一 exe 只出现一次。
/// </summary>
public static class DockEntryBuilder
{
    public static List<DockAppItem> Build(IReadOnlyList<string>? pinnedPaths,
        IReadOnlyList<RunningAppInfo>? running, bool includeRunning,
        IReadOnlyList<string>? recentPaths = null, bool includeRecents = false, int maxRecents = 3)
    {
        var pinned = NormalizePaths(pinnedPaths);
        var seenPinned = new HashSet<string>(pinned, StringComparer.OrdinalIgnoreCase);

        var runningByPath = new Dictionary<string, RunningAppInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in running ?? Array.Empty<RunningAppInfo>())
        {
            if (app is null || string.IsNullOrWhiteSpace(app.ExePath)) continue;
            if (!runningByPath.ContainsKey(app.ExePath)) runningByPath[app.ExePath] = app;
        }

        var items = new List<DockAppItem>(pinned.Count + runningByPath.Count + 4);

        void Add(string path, bool isPinned, bool isRecent)
        {
            runningByPath.TryGetValue(path, out var match);
            items.Add(new DockAppItem(
                (isPinned ? "pin:" : isRecent ? "recent:" : "run:") + path.ToLowerInvariant(),
                path,
                string.IsNullOrWhiteSpace(match?.Name) ? DockAppInfo.GetDisplayName(path) : match!.Name,
                IsPinned: isPinned,
                IsRunning: match is not null,
                WindowHandle: match?.WindowHandle ?? IntPtr.Zero)
            {
                Windows = match?.Windows ?? Array.Empty<DockWindowInfo>(),
                Badge = match?.Badge ?? 0,
                IsRecent = isRecent,
            });
        }

        foreach (var path in pinned) Add(path, isPinned: true, isRecent: false);

        var seenRecent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (includeRecents && maxRecents > 0)
        {
            foreach (var path in NormalizePaths(recentPaths))
            {
                if (seenPinned.Contains(path) || !seenRecent.Add(path)) continue;
                Add(path, isPinned: false, isRecent: true);
                if (seenRecent.Count >= maxRecents) break;
            }
        }

        if (includeRunning)
        {
            foreach (var app in runningByPath.Values
                         .Where(a => !seenPinned.Contains(a.ExePath) && !seenRecent.Contains(a.ExePath))
                         .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Add(app.ExePath, isPinned: false, isRecent: false);
            }
        }

        return items;
    }

    private static List<string> NormalizePaths(IReadOnlyList<string>? paths)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in paths ?? Array.Empty<string>())
        {
            var path = (raw ?? string.Empty).Trim().Trim('"');
            if (path.Length == 0) continue;
            if (seen.Add(path)) list.Add(path);
        }
        return list;
    }
}

/// <summary>应用显示名 / 图标的本地查询（带缓存；图标只在本机从 exe 资源提取，不联网）。</summary>
public static class DockAppInfo
{
    private static readonly Dictionary<string, string> NameCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    /// <summary>安装目录里常见、默认存在的几个系统程序（首次启动的默认 Dock 固定项）。</summary>
    public static List<string> CreateDefaultPinnedApps()
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate)) return;
            if (seen.Add(candidate)) list.Add(candidate);
        }

        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(windows))
            {
                Add(Path.Combine(windows, "explorer.exe"));
                Add(Path.Combine(windows, "System32", "notepad.exe"));
                Add(Path.Combine(windows, "System32", "mspaint.exe"));
                Add(Path.Combine(windows, "System32", "calc.exe"));
                Add(Path.Combine(windows, "System32", "cmd.exe"));
                var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WindowsApps", "wt.exe");
                Add(wt);
            }
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf86))
                Add(Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"));
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(pf))
                Add(Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"));
        }
        catch { /* 默认列表失败时保持空，用户仍可在设置里手动添加 */ }

        return list;
    }

    public static string GetDisplayName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        lock (Gate)
        {
            if (NameCache.TryGetValue(path, out var cached)) return cached;
        }

        var name = string.Empty;
        try
        {
            if (File.Exists(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                name = (info.FileDescription ?? string.Empty).Trim();
                if (name.Length == 0) name = (info.ProductName ?? string.Empty).Trim();
            }
        }
        catch { /* 受保护/无版本信息的程序回退到文件名 */ }
        if (name.Length == 0) name = Path.GetFileNameWithoutExtension(path);
        if (name.Length == 0) name = "App";

        lock (Gate)
        {
            if (NameCache.Count > 512) NameCache.Clear();
            NameCache[path] = name;
        }
        return name;
    }

    /// <summary>从 exe 的关联图标资源提取图标（缓存失败结果，避免反复尝试）。须在 STA 线程调用。</summary>
    public static ImageSource? GetIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        lock (Gate)
        {
            if (IconCache.TryGetValue(path, out var cached)) return cached;
        }

        ImageSource? image = null;
        try
        {
            if (File.Exists(path))
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    image = source;
                }
            }
        }
        catch { image = null; }

        lock (Gate)
        {
            if (IconCache.Count > 512) IconCache.Clear();
            IconCache[path] = image;
        }
        return image;
    }
}

/// <summary>
/// 枚举桌面上带标题的顶层窗口并按 exe 归并（本地 Win32，不联网）。
/// 跳过不可见 / 已 cloaked（UWP 影子窗口）/ 工具窗口 / 有 owner 的弹窗 / 本进程窗口。
/// </summary>
public static class DockRunningApps
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost",
        "SearchHost", "LockApp", "InputHost", "Widgets", "WidgetService",
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags,
        StringBuilder lpExeName, ref uint lpdwSize);

    /// <summary>当前桌面的运行中应用（每个 exe 一个条目，包含该应用的全部可见顶层窗口）。</summary>
    public static List<RunningAppInfo> Enumerate()
    {
        var byPath = new Dictionary<string, (string Name, List<DockWindowInfo> Windows)>(StringComparer.OrdinalIgnoreCase);
        var ownPid = (uint)Environment.ProcessId;
        try
        {
            EnumWindows((hWnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    if (GetWindow(hWnd, GW_OWNER) != IntPtr.Zero) return true;
                    if ((GetWindowLongPtrW(hWnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
                    if (GetWindowTextLengthW(hWnd) <= 0) return true;
                    if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
                        return true;

                    GetWindowThreadProcessId(hWnd, out var pid);
                    if (pid == 0 || pid == ownPid) return true;
                    var path = TryGetProcessPath(pid);
                    if (string.IsNullOrWhiteSpace(path)) return true;
                    var processName = Path.GetFileNameWithoutExtension(path);
                    if (IgnoredProcesses.Contains(processName)) return true;

                    var title = new StringBuilder(260);
                    GetWindowTextW(hWnd, title, title.Capacity);
                    if (title.Length == 0) return true;
                    var titleText = title.ToString();

                    if (!byPath.TryGetValue(path, out var entry))
                    {
                        entry = (DockAppInfo.GetDisplayName(path), new List<DockWindowInfo>());
                        byPath[path] = entry;
                    }
                    entry.Windows.Add(new DockWindowInfo(hWnd, titleText, ExtractBadge(titleText)));
                }
                catch { /* 单个窗口失败不影响其他窗口 */ }
                return true;
            }, IntPtr.Zero);
        }
        catch { /* 枚举失败返回已收集部分 */ }

        var result = new List<RunningAppInfo>(byPath.Count);
        foreach (var kv in byPath)
        {
            var windows = kv.Value.Windows;
            result.Add(new RunningAppInfo(kv.Key, kv.Value.Name, windows.Count > 0 ? windows[0].Handle : IntPtr.Zero)
            {
                Windows = windows,
                Badge = windows.Count > 0 ? windows.Max(w => w.Badge) : 0,
            });
        }
        return result;
    }

    /// <summary>从窗口标题提取 (N) / （N） 形式的未读数（1..999）；用于 Dock 图标徽标。</summary>
    public static int ExtractBadge(string? title)
    {
        if (string.IsNullOrEmpty(title)) return 0;
        var best = 0;
        for (var i = 0; i < title.Length; i++)
        {
            var open = title[i];
            if (open != '(' && open != '（') continue;
            var j = i + 1;
            var value = 0;
            var sawDigit = false;
            while (j < title.Length && title[j] >= '0' && title[j] <= '9')
            {
                sawDigit = true;
                value = Math.Min(1000, value * 10 + (title[j] - '0'));
                j++;
            }
            if (sawDigit && j < title.Length && (title[j] == ')' || title[j] == '）'))
                best = Math.Max(best, Math.Min(999, value));
        }
        return best;
    }

    /// <summary>取进程的可执行文件路径（供菜单栏显示当前应用等复用）。</summary>
    public static string? GetProcessPath(uint pid) => TryGetProcessPath(pid);

    private static string? TryGetProcessPath(uint pid)
    {
        var handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle != IntPtr.Zero)
            {
                var buffer = new StringBuilder(1024);
                var size = (uint)buffer.Capacity;
                if (QueryFullProcessImageNameW(handle, 0, buffer, ref size) && size > 0)
                    return buffer.ToString(0, (int)size);
            }
        }
        catch { /* 回退到 Process API */ }
        finally
        {
            if (handle != IntPtr.Zero) CloseHandle(handle);
        }

        try
        {
            using var process = Process.GetProcessById((int)pid);
            var file = process.MainModule?.FileName;
            return string.IsNullOrWhiteSpace(file) ? null : file;
        }
        catch { return null; }
    }
}

/// <summary>Dock 图标的点击行为：未运行 → 启动；运行中 → 激活/恢复；已是前台 → 最小化。</summary>
public static class DockAppLauncher
{
    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_CLOSE = 0xF060;

    /// <summary>当前前台窗口是否就是该条目（用于切换「再次点击最小化」）。</summary>
    public static bool IsForeground(IntPtr hWnd) => hWnd != IntPtr.Zero && GetForegroundWindow() == hWnd;

    /// <summary>
    /// 点击一个 Dock 条目的处理。运行中且不是前台 → 恢复并置于前台；已是前台 → 最小化；
    /// 未运行 → 通过 Shell 启动（UseShellExecute，支持 UWP 别名/快捷方式路径）。
    /// 返回是否已成功处理（启动器失败返回 false，由调用方决定是否抖动提示）。
    /// </summary>
    public static bool ActivateOrLaunch(DockAppItem item, Func<DockAppItem, DockAppItem>? refresh = null)
    {
        if (item is null) return false;
        var current = refresh is null ? item : refresh(item);
        var hWnd = current.WindowHandle;
        if (current.IsRunning && hWnd != IntPtr.Zero && IsWindow(hWnd))
        {
            if (GetForegroundWindow() == hWnd)
            {
                ShowWindow(hWnd, SW_MINIMIZE);
                return true;
            }
            if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
            else ShowWindow(hWnd, SW_SHOW);
            if (!SetForegroundWindow(hWnd)) SwitchToThisWindow(hWnd, true);
            return true;
        }
        return TryLaunch(current.ExePath);
    }

    /// <summary>恢复并激活一个窗口（右键窗口列表 / Show All 使用）。</summary>
    public static bool ActivateWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd)) return false;
        if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
        else ShowWindow(hWnd, SW_SHOW);
        if (!SetForegroundWindow(hWnd)) SwitchToThisWindow(hWnd, true);
        return true;
    }

    /// <summary>最小化单个窗口。</summary>
    public static bool MinimizeWindow(IntPtr hWnd)
        => hWnd != IntPtr.Zero && IsWindow(hWnd) && ShowWindow(hWnd, SW_MINIMIZE);

    /// <summary>最小化该应用的全部可见窗口（Alt+Click / 右键 Minimize All）。</summary>
    public static int MinimizeAll(IReadOnlyList<DockWindowInfo>? windows)
    {
        var n = 0;
        foreach (var w in windows ?? Array.Empty<DockWindowInfo>())
            if (MinimizeWindow(w.Handle)) n++;
        return n;
    }

    /// <summary>恢复并依次抬起该应用的全部窗口（右键 Show All）。</summary>
    public static int ShowAll(IReadOnlyList<DockWindowInfo>? windows)
    {
        if (windows is null || windows.Count == 0) return 0;
        var n = 0;
        foreach (var w in windows) if (ActivateWindow(w.Handle)) n++;
        return n;
    }

    /// <summary>向窗口发送 SC_CLOSE（优雅请求关闭，不强杀进程）。</summary>
    public static bool CloseWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd)) return false;
        return PostMessageW(hWnd, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero);
    }

    /// <summary>逐个向该应用的窗口发送 SC_CLOSE（右键「退出应用…」；不强杀进程）。</summary>
    public static int CloseAll(IReadOnlyList<DockWindowInfo>? windows)
    {
        var n = 0;
        foreach (var w in windows ?? Array.Empty<DockWindowInfo>())
            if (CloseWindow(w.Handle)) n++;
        return n;
    }

    /// <summary>再启动一次该 exe 以打开新窗口（Shift+Click / 中键 / 右键 New Window）。</summary>
    public static bool NewWindow(DockAppItem item) =>
        item is not null && TryLaunch(item.ExePath);

    public static bool IsWindowAlive(IntPtr hWnd) => hWnd != IntPtr.Zero && IsWindow(hWnd);

    public static bool TryLaunch(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        try
        {
            if (!File.Exists(exePath)) return false;
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
                UseShellExecute = true,
            });
            return true;
        }
        catch { return false; }
    }
}
