using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WinIslands.Services;

/// <summary>应用库中的一个已安装应用（来自开始菜单快捷方式）。</summary>
public sealed record InstalledApp(string Name, string LaunchPath, string PinPath);

/// <summary>
/// 枚举开始菜单里的应用快捷方式（所有用户 + 当前用户），供 Dock 的「应用库」窗口搜索 / 启动 / 固定。
/// 只读本地 .lnk；不联网。解析不到目标的快捷方式仍然可以直接启动（Shell 会处理 .lnk）。
/// </summary>
public static class DockInstalledApps
{
    public static List<InstalledApp> Enumerate()
    {
        var result = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in GetStartMenuDirs())
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var target = TryResolveShortcut(file);
                    var pinPath = !string.IsNullOrWhiteSpace(target) && File.Exists(target) ? target! : file;
                    if (!seen.Add(pinPath)) continue;
                    result.Add(new InstalledApp(name, file, pinPath));
                }
            }
            catch { /* 某个开始菜单目录不可读时继续 */ }
        }
        return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IEnumerable<string> GetStartMenuDirs()
    {
        string common = string.Empty, user = string.Empty;
        try { common = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu); } catch { }
        try { user = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu); } catch { }
        if (!string.IsNullOrWhiteSpace(common)) yield return Path.Combine(common, "Programs");
        if (!string.IsNullOrWhiteSpace(user)) yield return Path.Combine(user, "Programs");
    }

    private static string? TryResolveShortcut(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(lnk);
            string target = link.TargetPath ?? string.Empty;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch { return null; }
    }
}
