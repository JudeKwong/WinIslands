using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WinIslands.Mac.Services;

/// <summary>
/// 一条可切换的窗口/应用条目。<see cref="ProcessId"/> 为 0 时表示只能按 bundle id 激活应用。
/// </summary>
public sealed record MacWindowEntry(string AppName, string WindowTitle, int ProcessId, string BundleId)
{
    public string DisplayName => string.IsNullOrWhiteSpace(WindowTitle) ? AppName : AppName + " — " + WindowTitle;
}

/// <summary>
/// macOS 窗口/应用切换：优先用 System Events 读取前台应用与窗口标题（需要「自动化 + 辅助功能」
/// 授权），失败时退回 <c>lsappinfo</c> 仅列出前台应用（无需授权）。全部走 /usr/bin/osascript，
/// 只使用 macOS 11 Big Sur 已有的 API（osascript / lsappinfo / open）。
/// 所有子进程都异步 + 超时运行，绝不阻塞 UI 线程。
/// </summary>
public static class MacWindowSwitchService
{
    private const string Osascript = "/usr/bin/osascript";
    private const string LsAppInfo =
        "/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsappinfo";

    /// <summary>列出可见应用及其窗口。单个应用可能对应多行（每个窗口一行）。</summary>
    public static async Task<IReadOnlyList<MacWindowEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS()) return Array.Empty<MacWindowEntry>();

        var script = """
            on run
              set out to ""
              tell application "System Events"
                set procs to every application process whose background only is false
                repeat with p in procs
                  try
                    set pname to name of p
                    if pname is not "Dock" and pname is not "Control Center" then
                      set ppid to unix id of p
                      set bid to ""
                      try
                        set bid to bundle identifier of p
                      end try
                      set wnames to {}
                      try
                        set wnames to name of every window of p
                      end try
                      if (count of wnames) is 0 then
                        set out to out & pname & tab & ppid & tab & bid & tab & "" & linefeed
                      else
                        repeat with w in wnames
                          if w is missing value then set w to ""
                          set out to out & pname & tab & ppid & tab & bid & tab & w & linefeed
                        end repeat
                      end if
                    end if
                  end try
                end repeat
              end tell
              return out
            end run
            """;

        var (exitCode, output) = await RunAsync(Osascript, new[] { "-e", script }, 12_000, cancellationToken)
            .ConfigureAwait(false);
        var entries = exitCode == 0 ? ParseSystemEvents(output) : new List<MacWindowEntry>();
        if (entries.Count > 0) return entries;

        // 未授权辅助功能时 System Events 会报错：退回 lsappinfo，只列应用名（仍可切换）。
        var fallback = await RunAsync(LsAppInfo, new[] { "list" }, 4_000, cancellationToken).ConfigureAwait(false);
        return fallback.ExitCode == 0 ? ParseLsAppInfo(fallback.Output) : Array.Empty<MacWindowEntry>();
    }

    /// <summary>把目标窗口/应用置前。失败时静默返回 false（不弹错误、不打断输入）。</summary>
    public static async Task<bool> ActivateAsync(MacWindowEntry entry, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS()) return false;

        if (entry.ProcessId > 0)
        {
            var script = """
                on run argv
                  set targetPid to (item 1 of argv) as integer
                  set targetTitle to item 2 of argv
                  tell application "System Events"
                    set p to first application process whose unix id is targetPid
                    set frontmost of p to true
                    if targetTitle is not "" then
                      try
                        perform action "AXRaise" of window targetTitle of p
                      end try
                    end if
                  end tell
                  return "ok"
                end run
                """;
            var (exitCode, output) = await RunAsync(
                Osascript,
                new[] { "-e", script, entry.ProcessId.ToString(), entry.WindowTitle ?? string.Empty },
                5_000,
                cancellationToken).ConfigureAwait(false);
            if (exitCode == 0 && output.Trim() == "ok") return true;
        }

        // 退回 open：按 bundle id 激活整个应用（不需要辅助功能权限）。
        var args = string.IsNullOrWhiteSpace(entry.BundleId)
            ? new[] { "-a", entry.AppName }
            : new[] { "-b", entry.BundleId };
        var (code, _) = await RunAsync("/usr/bin/open", args, 4_000, cancellationToken).ConfigureAwait(false);
        return code == 0;
    }

    private static List<MacWindowEntry> ParseSystemEvents(string output)
    {
        var list = new List<MacWindowEntry>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var parts = line.Split('\t');
            if (parts.Length < 3) continue;
            var app = parts[0].Trim();
            if (app.Length == 0) continue;
            _ = int.TryParse(parts[1].Trim(), out var pid);
            var bundle = parts[2].Trim();
            var title = parts.Length > 3 ? parts[3].Trim() : string.Empty;
            list.Add(new MacWindowEntry(app, title, pid, bundle));
        }
        return list;
    }

    /// <summary>
    /// 解析 lsappinfo list 的字典输出：每个条目以 <c>N) "Name" ASN:...</c> 开头，
    /// 只保留 ApplicationType="Foreground" 的应用。
    /// </summary>
    private static List<MacWindowEntry> ParseLsAppInfo(string output)
    {
        var list = new List<MacWindowEntry>();
        string? currentName = null;
        string? currentBundle = null;
        var currentForeground = true;
        var currentIsUiElement = false;

        void Flush()
        {
            if (currentName is null) return;
            if (currentForeground && !currentIsUiElement &&
                !currentName.Equals("Dock", StringComparison.Ordinal)
                && list.All(e => e.AppName != currentName))
            {
                list.Add(new MacWindowEntry(currentName, string.Empty, 0, currentBundle ?? string.Empty));
            }
            currentName = null;
            currentBundle = null;
            currentForeground = true;
            currentIsUiElement = false;
        }

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            var headerStart = trimmed.IndexOf(") \"", StringComparison.Ordinal);
            if (trimmed.Length > 3 && char.IsDigit(trimmed[0]) && headerStart > 0)
            {
                Flush();
                var firstQuote = headerStart + 2;
                var lastQuote = trimmed.LastIndexOf('"');
                if (lastQuote > firstQuote)
                    currentName = trimmed.Substring(firstQuote + 1, lastQuote - firstQuote - 1);
                continue;
            }
            if (currentName is null) continue;
            if (trimmed.StartsWith("bundleID=\"", StringComparison.Ordinal))
                currentBundle = Between(trimmed, "bundleID=\"");
            else if (trimmed.StartsWith("ApplicationType=\"", StringComparison.Ordinal))
            {
                var type = Between(trimmed, "ApplicationType=\"");
                currentForeground = type.Equals("Foreground", StringComparison.OrdinalIgnoreCase);
            }
            else if (trimmed.StartsWith("ApplicationType=", StringComparison.Ordinal))
            {
                currentForeground = trimmed.Contains("Foreground", StringComparison.OrdinalIgnoreCase);
            }
            else if (trimmed.StartsWith("LSUIElement=\"", StringComparison.Ordinal) ||
                     trimmed.StartsWith("UIElement=\"", StringComparison.Ordinal))
            {
                currentIsUiElement = trimmed.Contains("1", StringComparison.Ordinal) ||
                                     trimmed.Contains("true", StringComparison.OrdinalIgnoreCase);
            }
        }
        Flush();
        return list;
    }

    private static string Between(string text, string prefix)
    {
        var start = text.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        var end = text.IndexOf('"', start);
        return end > start ? text[start..end] : string.Empty;
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(
        string fileName,
        IEnumerable<string> args,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        try
        {
            using var process = new Process { StartInfo = psi };
            if (!process.Start()) return (-1, string.Empty);

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeoutMs);
            try
            {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* 已退出 */ }
                return (-1, string.Empty);
            }

            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return (process.ExitCode, stdout.Result);
        }
        catch (Exception)
        {
            // 权限拒绝 / 二进制缺失：静默降级，绝不把异常抛给 UI。
            return (-1, string.Empty);
        }
    }
}
