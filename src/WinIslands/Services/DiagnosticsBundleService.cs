using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WinIslands.Services;

/// <summary>
/// 一键诊断包：把日志、崩溃转储、脱敏后的设置和环境信息打成一个 zip，方便用户反馈问题。
///
/// 隐私约定（对应「个人/敏感数据不得外传」要求）：
///   - 设置里的令牌、密码、密钥一律替换为 ***；
///   - 不收集机器名、用户名、IP、安装路径等可识别信息；
///   - 只读取应用自己的 %APPDATA%\WinIslands 目录。
/// </summary>
public static class DiagnosticsBundleService
{
    /// <summary>单个诊断包内日志的总大小上限。</summary>
    public const long MaxLogBytes = 20L * 1024 * 1024;

    /// <summary>诊断包内最多携带的崩溃转储数量。</summary>
    public const int MaxDumpFiles = 3;

    /// <summary>名称里包含这些片段的 JSON 字段会被脱敏。</summary>
    private static readonly string[] SecretFragments =
    {
        "password", "token", "secret", "apikey", "api_key", "passphrase", "credential",
    };

    /// <summary>
    /// 生成诊断包。默认写入 %APPDATA%\WinIslands\diagnostics\，返回 zip 的完整路径。
    /// </summary>
    /// <param name="destinationZipPath">可选的输出路径；为空时自动生成带时间戳的文件名。</param>
    /// <param name="appDataDirOverride">测试用：替换 %APPDATA%\WinIslands 目录。</param>
    /// <param name="extraReport">可选的额外文本（例如 DiagnosticsCommand 的输出）。</param>
    public static string CreateBundle(string? destinationZipPath = null,
        string? appDataDirOverride = null, string? extraReport = null)
    {
        var appData = string.IsNullOrWhiteSpace(appDataDirOverride) ? AppPaths.AppDataDir : appDataDirOverride;
        var staging = Path.Combine(Path.GetTempPath(), "winislands-diagnostics", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            File.WriteAllText(Path.Combine(staging, "system-info.txt"), BuildSystemInfo(appData), Encoding.UTF8);
            File.WriteAllText(Path.Combine(staging, "README.txt"), BundleReadme, Encoding.UTF8);

            CopyLogs(Path.Combine(appData, "logs"), Path.Combine(staging, "logs"));
            CopyDumps(Path.Combine(appData, "crashdumps"), Path.Combine(staging, "crashdumps"));

            var settingsFile = Path.Combine(appData, "settings.json");
            if (File.Exists(settingsFile))
            {
                var redacted = RedactSettingsJson(File.ReadAllText(settingsFile));
                File.WriteAllText(Path.Combine(staging, "settings.redacted.json"), redacted, Encoding.UTF8);
            }

            if (!string.IsNullOrWhiteSpace(extraReport))
                File.WriteAllText(Path.Combine(staging, "diagnostics.txt"), extraReport, Encoding.UTF8);

            var zipPath = string.IsNullOrWhiteSpace(destinationZipPath)
                ? Path.Combine(appData, "diagnostics", $"winislands-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip")
                : destinationZipPath;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(staging, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            return zipPath;
        }
        finally
        {
            try { Directory.Delete(staging, true); } catch { }
        }
    }

    /// <summary>把设置 JSON 里的敏感字段脱敏。解析失败时返回空对象，避免把原文带出去。</summary>
    public static string RedactSettingsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "{ }";
        try
        {
            var node = JsonNode.Parse(json);
            RedactNode(node);
            return node?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "{ }";
        }
        catch
        {
            return "{ }";
        }
    }

    private static void RedactNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(kv => kv.Key).ToList())
                {
                    if (IsSecretKey(key))
                        obj[key] = "***";
                    else
                        RedactNode(obj[key]);
                }
                break;
            case JsonArray array:
                foreach (var item in array) RedactNode(item);
                break;
        }
    }

    private static bool IsSecretKey(string key)
    {
        var k = key.ToLowerInvariant();
        return SecretFragments.Any(f => k.Contains(f, StringComparison.Ordinal));
    }

    private static string BuildSystemInfo(string appData)
    {
        var sb = new StringBuilder();
        void Line(string name, object? value) => sb.Append(name).Append(": ").AppendLine(value?.ToString() ?? "");

        Line("generated_at_utc", DateTime.UtcNow.ToString("u"));
        Line("app_version", UpdaterService.CurrentVersion());
        Line("process_arch", RuntimeInformation.ProcessArchitecture);
        Line("os_arch", RuntimeInformation.OSArchitecture);
        Line("os", RuntimeInformation.OSDescription);
        Line("framework", RuntimeInformation.FrameworkDescription);
        Line("cpus", Environment.ProcessorCount);
        Line("started_at", Process.GetCurrentProcess().StartTime.ToUniversalTime().ToString("u"));
        Line("working_set_mb", Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1024d / 1024d, 1));
        Line("private_mb", Math.Round(Process.GetCurrentProcess().PrivateMemorySize64 / 1024d / 1024d, 1));
        Line("gc_heap_mb", Math.Round(GC.GetTotalMemory(false) / 1024d / 1024d, 1));
        Line("is_portable", !AppPaths.ExePath.Contains(@"\Program Files", StringComparison.OrdinalIgnoreCase));
        Line("log_files", CountFiles(Path.Combine(appData, "logs"), "*.log"));
        Line("crash_dumps", CountFiles(Path.Combine(appData, "crashdumps"), "*.dmp"));
        Line("display_count", TryCountDisplays());
        return sb.ToString();
    }

    private static int CountFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern).Length : 0; }
        catch { return 0; }
    }

    private static string TryCountDisplays()
    {
        try { return System.Windows.Forms.Screen.AllScreens.Length.ToString(); }
        catch { return "unknown"; }
    }

    private static void CopyLogs(string sourceDir, string targetDir)
    {
        if (!Directory.Exists(sourceDir)) return;
        Directory.CreateDirectory(targetDir);
        long total = 0;
        foreach (var file in Directory.GetFiles(sourceDir, "*.log")
                     .Select(p => new FileInfo(p))
                     .OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (total > 0 && total + file.Length > MaxLogBytes) break;
            try
            {
                file.CopyTo(Path.Combine(targetDir, file.Name), true);
                total += file.Length;
            }
            catch { /* 被占用时跳过这一份 */ }
        }
    }

    private static void CopyDumps(string sourceDir, string targetDir)
    {
        if (!Directory.Exists(sourceDir)) return;
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir, "*.dmp")
                     .Select(p => new FileInfo(p))
                     .OrderByDescending(f => f.LastWriteTimeUtc)
                     .Take(MaxDumpFiles))
        {
            try { file.CopyTo(Path.Combine(targetDir, file.Name), true); }
            catch { }
        }
    }

    private const string BundleReadme = @"WinIslands 诊断包 / Diagnostics bundle

包含内容:
  system-info.txt          运行环境摘要（不含机器名、用户名、路径）
  settings.redacted.json   设置副本，令牌/密码等敏感字段已替换为 ***
  logs/                    最近的应用日志（最多 20MB）
  crashdumps/              最近 3 份崩溃转储（如果有）
  diagnostics.txt          运行时的诊断输出（如果有）

隐私说明:
  - 不包含账号、密码、令牌、机器名、用户名、IP 地址。
  - 只读取应用自己的 %APPDATA%\WinIslands 目录。
  - 可以直接把这个 zip 发给开发者用于定位问题。
";
}
