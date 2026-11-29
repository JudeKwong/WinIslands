using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WinIslands.Services;

/// <summary>
/// 1.0.10 新增：文件复制/移动 与 下载进行中 的轻量本机检测器。
/// 纯启发式、纯本地：不联网、不上报任何数据。检测不到或被误判时不影响主流程。
/// </summary>

/// <summary>
/// 文件复制/移动检测：通过前台窗口标题识别（如资源管理器「正在复制 N 个项目…」）。
/// Windows 11 的复制/移动对话框标题通常含「正在复制/正在移动/Copying/Moving」等字样。
/// </summary>
public static class FileTransferMonitor
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    /// <summary>标题关键词（小写，包含匹配；中英各一组，避免误伤普通窗口）。</summary>
    private static readonly string[] CopyKeywords =
    {
        "正在复制", "正在移动", "正在将", "正在下载到", "复制到", "移动 ",
        "copying", "moving ", "copy to", "transferring",
    };

    /// <summary>当前前台窗口是否看起来正在执行文件复制/移动。</summary>
    public static bool IsCopyingOrMoving()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            var len = GetWindowTextLength(hwnd);
            if (len <= 0) return false;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            var title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title)) return false;
            foreach (var key in CopyKeywords)
                if (title.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        catch { return false; }
    }
}

/// <summary>
/// 下载进行中检测：扫描用户「下载」目录中的浏览器临时下载文件
/// （.crdownload / .part / .download / .partial / .opdownload），
/// 只统计最近 30 分钟内有写入的，避免把残留文件误判为进行中。
/// </summary>
public static class DownloadDetector
{
    private static readonly string[] TempExtensions =
    {
        ".crdownload", ".part", ".download", ".partial", ".opdownload",
    };

    /// <summary>扫描结果缓存：UI 每秒调用一次，下载目录很大时避免每秒 stat 整个目录。</summary>
    private const long CacheMs = 2_000;
    private static readonly object CacheGate = new();
    private static int _cachedCount;
    private static long _cachedAtTick = long.MinValue / 2;

    /// <summary>当前正在下载的文件个数（无法判断时返回 0）。结果缓存 2 秒。</summary>
    public static int ActiveDownloadCount()
    {
        var now = Environment.TickCount64;
        lock (CacheGate)
        {
            if (now - _cachedAtTick < CacheMs) return _cachedCount;
        }

        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var count = CountActiveDownloads(downloads, DateTime.Now);

        lock (CacheGate)
        {
            _cachedCount = count;
            _cachedAtTick = now;
        }
        return count;
    }

    /// <summary>纯目录扫描（可测试）：只统计最近 30 分钟内写入的下载临时文件。</summary>
    internal static int CountActiveDownloads(string downloads, DateTime now)
    {
        try
        {
            if (!Directory.Exists(downloads)) return 0;
            var count = 0;
            var dir = new DirectoryInfo(downloads);
            foreach (var file in dir.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
            {
                if (!IsTempDownloadExtension(file.Extension)) continue;
                try
                {
                    if ((now - file.LastWriteTime).TotalMinutes <= 30) count++;
                }
                catch { /* 文件被占用等，跳过 */ }
            }
            return count;
        }
        catch { return 0; }
    }

    /// <summary>是否为浏览器下载中的临时扩展名（大小写不敏感）。</summary>
    internal static bool IsTempDownloadExtension(string? extension)
    {
        if (string.IsNullOrEmpty(extension)) return false;
        foreach (var temp in TempExtensions)
            if (string.Equals(extension, temp, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
