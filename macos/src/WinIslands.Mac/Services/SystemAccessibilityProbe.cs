using System;
using System.Diagnostics;
using WinIslands.Services;

namespace WinIslands.Mac.Services;

/// <summary>
/// 读取 macOS「辅助功能 → 显示 → 减少动态效果」。
/// 通过 /usr/bin/defaults read com.apple.universalaccess reduceMotion 读取，
/// 结果缓存 60 秒，避免每次动画都启动子进程。非 macOS 或读取失败时返回 false。
/// </summary>
public static class SystemAccessibilityProbe
{
    private static readonly object Gate = new();
    private static bool _cached;
    private static DateTime _cachedAtUtc = DateTime.MinValue;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    /// <summary>系统是否要求减少动态效果。</summary>
    public static bool ReduceMotionEnabled
    {
        get
        {
            lock (Gate)
            {
                if (DateTime.UtcNow - _cachedAtUtc < CacheLifetime) return _cached;
                _cached = ReadReduceMotion();
                _cachedAtUtc = DateTime.UtcNow;
                return _cached;
            }
        }
    }

    /// <summary>立即读取并刷新缓存（用户改完系统设置后可主动调用）。</summary>
    public static bool Refresh()
    {
        lock (Gate)
        {
            _cached = ReadReduceMotion();
            _cachedAtUtc = DateTime.UtcNow;
            return _cached;
        }
    }

    private static bool ReadReduceMotion()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/defaults", "read com.apple.universalaccess reduceMotion")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null) return false;
            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(1500))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                AppLogger.Warn("reduceMotion probe timed out");
                return false;
            }
            return MotionPreferences.ParseSystemReduceMotion(output);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("reduceMotion probe failed: " + ex.Message);
            return false;
        }
    }
}
