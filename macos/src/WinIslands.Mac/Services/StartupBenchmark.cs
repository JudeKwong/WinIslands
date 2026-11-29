using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using WinIslands.Services;

namespace WinIslands.Mac.Services;

/// <summary>
/// 冷启动 / 内存基准（诊断与 CI 用）：
/// 启动参数 --startup-benchmark=&lt;报告路径&gt; 时，等首帧与后台服务进入空闲约 1.5 秒后，
/// 写入耗时、工作集、私有内存与线程数并退出。仅使用托管 API，兼容 macOS 11。
/// </summary>
internal static class StartupBenchmark
{
    private const string Prefix = "--startup-benchmark=";
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static string? _reportPath;

    /// <summary>在主入口尽早调用，记录进程启动时间点。</summary>
    public static void CaptureArguments(string[] args)
    {
        foreach (var arg in args)
        {
            if (!arg.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            _reportPath = arg.Substring(Prefix.Length).Trim('"', '\'');
            break;
        }
    }

    public static bool IsEnabled => !string.IsNullOrWhiteSpace(_reportPath);

    /// <summary>首帧后调度采样；未启用时是空操作。</summary>
    public static void Schedule(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (!IsEnabled) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1.5)).ConfigureAwait(false);
            var exitCode = 1;
            try
            {
                using var process = Process.GetCurrentProcess();
                var report = new StartupBenchmarkReport
                {
                    Platform = "macos",
                    ElapsedMs = Clock.ElapsedMilliseconds,
                    WorkingSetBytes = process.WorkingSet64,
                    PrivateMemoryBytes = process.PrivateMemorySize64,
                    Threads = process.Threads.Count,
                    Runtime = Environment.Version.ToString(),
                };
                var path = Path.GetFullPath(_reportPath!);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                AppLogger.Info($"Startup benchmark: {report.ElapsedMs} ms, {report.WorkingSetBytes / (1024 * 1024)} MiB working set");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"Startup benchmark failed: {ex.Message}");
            }
            finally
            {
                Dispatcher.UIThread.Post(() => desktop.Shutdown(exitCode));
            }
        });
    }

    private sealed class StartupBenchmarkReport
    {
        public string Platform { get; set; } = "macos";
        public long ElapsedMs { get; set; }
        public long WorkingSetBytes { get; set; }
        public long PrivateMemoryBytes { get; set; }
        public int Threads { get; set; }
        public string Runtime { get; set; } = "";
    }
}
