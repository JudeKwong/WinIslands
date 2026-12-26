using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinIslands.Services;

/// <summary>Windows 任务栏固定项（只表示固定项；仅因运行而出现在任务栏上的窗口不在 Taskband 列表里）。</summary>
public sealed record TaskbarPinInfo(string DisplayName, string? LaunchPath);

/// <summary>
/// 读取 Windows 原生任务栏「固定到任务栏」的应用及顺序。
/// 数据源是 <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband\Favorites</c>：
/// 版本字节之后，依次是 [u32 长度][该项的绝对 Item ID List][分隔字节 0x00，最后 0xFF]。
/// 用 shell（SHGetNameFromIDList）把每个 Item ID 解析成显示名 / 快捷方式路径，再解析到可启动的 exe。
/// 这样得到的只是「已固定」的项，不含仅因正在运行而出现的任务栏按钮。
/// </summary>
public static class WindowsTaskbarPins
{
    private const string TaskbandKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
    private const uint SigdnNormalDisplay = 0x00000000;
    private const uint SigdnDesktopAbsoluteParsing = 0x80058000;

    [DllImport("shell32.dll")]
    private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdnName, out IntPtr ppszName);

    /// <summary>按任务栏从左到右的顺序返回所有固定项（包括暂时无法解析为 exe 的 Store 应用，其 LaunchPath 为 null）。</summary>
    public static List<TaskbarPinInfo> ReadPinnedApps()
    {
        var result = new List<TaskbarPinInfo>();
        byte[]? blob;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandKey);
            blob = key?.GetValue("Favorites") as byte[];
        }
        catch { blob = null; }
        if (blob is null || blob.Length < 5) return result;

        foreach (var list in SplitPinnedItemLists(blob))
        {
            var display = ReadName(list, SigdnNormalDisplay);
            var parsing = ReadName(list, SigdnDesktopAbsoluteParsing);
            var launch = ResolveLaunchPath(display, parsing);
            result.Add(new TaskbarPinInfo((display ?? string.Empty).Trim(), launch));
        }
        return result;
    }

    /// <summary>
    /// 把任务栏固定项的顺序合并进 Dock 的固定列表：任务栏上的项按任务栏顺序排在前面（解析不到 exe 的项跳过），
    /// Dock 里已有但未固定在任务栏上的项按原顺序保留在后面。返回去重后的新列表。
    /// </summary>
    public static List<string> MergePinnedOrder(
        IReadOnlyList<string>? currentPinned,
        IReadOnlyList<TaskbarPinInfo>? taskbarPins,
        out int syncedCount,
        out List<string> skippedDisplayNames)
    {
        syncedCount = 0;
        skippedDisplayNames = new List<string>();
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pin in taskbarPins ?? Array.Empty<TaskbarPinInfo>())
        {
            if (pin is null) continue;
            var launch = (pin.LaunchPath ?? string.Empty).Trim().Trim('"');
            if (launch.Length == 0)
            {
                var name = (pin.DisplayName ?? string.Empty).Trim();
                if (name.Length > 0) skippedDisplayNames.Add(name);
                continue;
            }
            if (!seen.Add(launch)) continue;
            result.Add(launch);
            syncedCount++;
        }

        foreach (var raw in currentPinned ?? Array.Empty<string>())
        {
            var path = (raw ?? string.Empty).Trim().Trim('"');
            if (path.Length == 0) continue;
            if (seen.Add(path)) result.Add(path);
        }
        return result;
    }

    /// <summary>把 Favorites 二进制拆成一个个 Item ID List（格式不对时停在上一项，返回已解析部分）。</summary>
    internal static List<byte[]> SplitPinnedItemLists(byte[] blob)
    {
        var lists = new List<byte[]>();
        if (blob is null || blob.Length < 5) return lists;
        var offset = 1; // 版本字节
        while (offset + 4 <= blob.Length)
        {
            var size = BitConverter.ToInt32(blob, offset);
            var remaining = blob.Length - offset - 4;
            if (size <= 0 || size > remaining) break;
            var list = new byte[size];
            Buffer.BlockCopy(blob, offset + 4, list, 0, size);
            if (!IsItemIdList(list)) break;
            lists.Add(list);
            offset += 4 + size;
            if (offset < blob.Length && blob[offset] == 0x00) offset++;
            else break;
        }
        return lists;
    }

    private static bool IsItemIdList(byte[] list)
    {
        var offset = 0;
        var items = 0;
        while (true)
        {
            if (offset + 2 > list.Length) return false;
            var size = list[offset] | (list[offset + 1] << 8);
            if (size == 0) return items > 0;
            if (size < 2) return false;
            offset += size;
            items++;
        }
    }

    private static string? ReadName(byte[] list, uint kind)
    {
        var ptr = IntPtr.Zero;
        try
        {
            ptr = Marshal.AllocHGlobal(list.Length);
            Marshal.Copy(list, 0, ptr, list.Length);
            if (SHGetNameFromIDList(ptr, kind, out var name) != 0 || name == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(name); }
            finally { Marshal.FreeCoTaskMem(name); }
        }
        catch { return null; }
        finally { if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr); }
    }

    private static string? ResolveLaunchPath(string? display, string? parsing)
    {
        var parse = (parsing ?? string.Empty).Trim();
        var name = (display ?? string.Empty).Trim();

        // Windows 11 的「文件资源管理器」固定项可能是 AppId，或目标为空的快捷方式。
        if (string.Equals(parse, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase)
            || (parse.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && name.StartsWith("File Explorer", StringComparison.OrdinalIgnoreCase))
            || (name.Contains("文件资源管理器") && parse.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
            return ExplorerPath();

        if (parse.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(parse))
        {
            var target = ResolveShortcut(parse);
            if (!string.IsNullOrWhiteSpace(target) && File.Exists(target) && !IsExplorerStub(target, name))
                return target;
            return null;
        }

        if (parse.Length > 0)
        {
            var expanded = SafeExpand(parse);
            if (File.Exists(expanded) && expanded.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return expanded;
        }

        // Store / 网页应用等没有路径的固定项：按显示名到「User Pinned\TaskBar」里找同名快捷方式再解析。
        if (name.Length > 0)
        {
            try
            {
                var pinnedDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                if (Directory.Exists(pinnedDir))
                {
                    foreach (var lnk in Directory.EnumerateFiles(pinnedDir, "*.lnk"))
                    {
                        var stem = Path.GetFileNameWithoutExtension(lnk);
                        if (!string.Equals(stem, name, StringComparison.OrdinalIgnoreCase)) continue;
                        var target = ResolveShortcut(lnk);
                        if (!string.IsNullOrWhiteSpace(target) && File.Exists(target)) return target;
                    }
                }
            }
            catch { /* 忽略 */ }
        }
        return null;
    }

    private static bool IsExplorerStub(string target, string displayName)
    {
        // explorer.exe 仅用于启动 shell:AppsFolder 的 Store 应用；不把它当作一个可运行的 Dock 固定项。
        return Path.GetFileName(target).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
               && !string.IsNullOrWhiteSpace(displayName)
               && !displayName.Contains("Explorer") && !displayName.Contains("资源管理器");
    }

    private static string ExplorerPath()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows)) windows = Environment.SystemDirectory;
        return Path.Combine(windows, "explorer.exe");
    }

    private static string SafeExpand(string path)
    {
        try { return Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')); }
        catch { return path; }
    }

    private static string? ResolveShortcut(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(lnk);
            string target = shortcut.TargetPath ?? string.Empty;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch { return null; }
    }
}
