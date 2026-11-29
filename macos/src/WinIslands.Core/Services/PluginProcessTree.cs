using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace WinIslands.Services;

/// <summary>ps 输出的一行：进程号、父进程号、常驻内存（KB）。</summary>
public readonly record struct PluginProcessRow(int Pid, int ParentPid, long RssKb);

/// <summary>
/// 插件进程树内存采样：macOS 用 /bin/ps 汇总自身 + 所有后代，
/// 避免插件通过 fork 子进程绕过 512 MB 上限。解析逻辑与系统无关，便于测试。
/// </summary>
public static class PluginProcessTree
{
    /// <summary>解析 `ps -A -o pid=,ppid=,rss=` 的输出；无法解析的行直接跳过。</summary>
    public static IReadOnlyList<PluginProcessRow> ParsePsOutput(string? output)
    {
        var rows = new List<PluginProcessRow>();
        if (string.IsNullOrWhiteSpace(output)) return rows;
        foreach (var line in output.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 3) continue;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) continue;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ppid)) continue;
            if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rss)) continue;
            if (pid <= 0 || rss < 0) continue;
            rows.Add(new PluginProcessRow(pid, ppid, rss));
        }
        return rows;
    }

    /// <summary>汇总 rootPid 及其所有后代的内存（字节）。找不到根进程时返回 0。</summary>
    public static long SumTreeRssBytes(IReadOnlyList<PluginProcessRow> rows, int rootPid)
    {
        if (rows.Count == 0 || rootPid <= 0) return 0;

        var byParent = new Dictionary<int, List<PluginProcessRow>>();
        long rootRss = -1;
        foreach (var row in rows)
        {
            if (row.Pid == rootPid) rootRss = row.RssKb;
            if (!byParent.TryGetValue(row.ParentPid, out var list))
            {
                list = new List<PluginProcessRow>();
                byParent[row.ParentPid] = list;
            }
            list.Add(row);
        }
        if (rootRss < 0) return 0;

        long totalKb = 0;
        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(rootPid);
        while (queue.Count > 0)
        {
            var pid = queue.Dequeue();
            if (!visited.Add(pid)) continue; // 防御异常 ppid 造成的环
            if (pid == rootPid) totalKb += rootRss;
            if (!byParent.TryGetValue(pid, out var children)) continue;
            foreach (var child in children)
            {
                if (child.Pid == rootPid) continue;
                totalKb += child.RssKb;
                queue.Enqueue(child.Pid);
            }
        }
        return totalKb * 1024L;
    }

    /// <summary>读取插件进程树当前内存；非 macOS 或失败时回退到进程自身 WorkingSet64。</summary>
    public static long ReadTreeBytes(Process process)
    {
        long self = 0;
        try { self = process.WorkingSet64; } catch { }

        if (!OperatingSystem.IsMacOS()) return self;

        try
        {
            var psi = new ProcessStartInfo("/bin/ps", "-A -o pid=,ppid=,rss=")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var ps = Process.Start(psi);
            if (ps is null) return self;
            var output = ps.StandardOutput.ReadToEnd();
            ps.StandardError.ReadToEnd();
            if (!ps.WaitForExit(1200))
            {
                try { ps.Kill(entireProcessTree: true); } catch { }
                return self;
            }
            var tree = SumTreeRssBytes(ParsePsOutput(output), process.Id);
            return Math.Max(self, tree);
        }
        catch
        {
            return self;
        }
    }
}
