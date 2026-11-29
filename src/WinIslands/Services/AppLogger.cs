using System.IO;
using System.Text;

namespace WinIslands.Services;

/// <summary>
/// 轻量级、零依赖的文件日志器。每条日志写入一行到
/// %APPDATA%\WinIslands\logs\app-yyyyMMdd.log（超过 5MB 自动轮转为
/// app-yyyyMMdd-1.log、app-yyyyMMdd-2.log ……）。启动时自动清理 30 天前的旧日志。
/// 永不抛出异常。
/// </summary>
public static class AppLogger
{
    private static readonly object Gate = new();
    /// <summary>是否输出 DEBUG 日志。Release 默认关闭，避免高频日志拖慢磁盘 IO；
    /// 可用环境变量 WINISLANDS_LOG_LEVEL=DEBUG 开启。</summary>
    private static readonly bool DebugEnabled = ResolveDebugEnabled();

    private static bool ResolveDebugEnabled()
    {
        try
        {
            var level = System.Environment.GetEnvironmentVariable("WINISLANDS_LOG_LEVEL");
            if (!string.IsNullOrWhiteSpace(level))
            {
                var v = level.Trim();
                return v.Equals("DEBUG", StringComparison.OrdinalIgnoreCase) || v.Equals("TRACE", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { }
#if DEBUG
        return true;
#else
        return false;
#endif
    }
    private static string _currentDay = string.Empty;
    private static StreamWriter? _writer;
    private static int _pendingLines;              // 未落盘行数（批量 flush，减少 UI 线程同步磁盘写）
    private static DateTime _lastFlushUtc = DateTime.UtcNow;
    private static bool _shutdown;
    private const int FlushThreshold = 20;         // 每 20 行强制落盘
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(2); // 或每 2 秒落盘

    /// <summary>单文件最大字节数（5MB），超过后自动轮转到下一个序列文件。</summary>
    private const long MaxFileSize = 5 * 1024 * 1024;

    /// <summary>日志保留天数，超过则启动时自动清理。</summary>
    private const int MaxLogAgeDays = 30;

    /// <summary>日志目录总量上限（50 MB），与单文件 5 MB 轮转配合使用。</summary>
    public const long MaxTotalLogBytes = 50L * 1024 * 1024;

    /// <summary>当前序列号：0 表示 app-{day}.log，1+ 表示 app-{day}-{n}.log。</summary>
    private static int _currentSeq;

    /// <summary>当前已写入文件的近似字节数，用于判断是否触发轮转。</summary>
    private static long _currentFileSize;

    /// <summary>是否已执行过启动清理（只做一次）。</summary>
    private static bool _startupCleanupDone;

    public static void Info(string message) => Write("INFO", message);
    public static void Debug(string message)
    {
        if (!DebugEnabled) return;
        Write("DEBUG", message);
    }
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null)
        => Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    /// <summary>
    /// Flushes and closes the current log file. Safe to call more than once.
    /// </summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            _shutdown = true;
            try { _writer?.Flush(); }
            catch { }
            finally
            {
                _writer?.Dispose();
                _writer = null;
                _pendingLines = 0;
            }
        }
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                if (_shutdown) return;
                // 启动时清理旧日志（线程安全：在锁内只执行一次）
                EnsureStartupCleanup();

                var now = DateTime.Now;
                var day = now.ToString("yyyyMMdd");

                // 跨天或首次写入：打开当天日志文件
                if (_writer is null || day != _currentDay)
                    OpenWriter(day);

                var line = $"[{now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
                _writer!.WriteLine(line);
                _pendingLines++;
                _currentFileSize += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

                // ERROR/WARN 立即落盘：崩溃或启动失败时缓冲内容会随进程一起丢失，导致无从排查
                var urgent = level is "ERROR" or "WARN";
                if (urgent || _pendingLines >= FlushThreshold || DateTime.UtcNow - _lastFlushUtc >= FlushInterval)
                {
                    _writer.Flush();
                    _pendingLines = 0;
                    _lastFlushUtc = DateTime.UtcNow;
                }

                // 文件超过 5MB：轮转到下一个序列文件
                if (_currentFileSize >= MaxFileSize)
                    RotateWriter(day);
            }
        }
        catch
        {
            // 日志记录绝不能让应用崩溃。
        }
    }

    /// <summary>打开当天的日志文件，自动找到未满 5MB 的最新序列文件追加写入。</summary>
    private static void OpenWriter(string day)
    {
        _writer?.Dispose();

        _currentDay = day;

        // 从序列 0（app-{day}.log）开始查找第一个未满阈值的文件，没有则新建
        int seq = 0;
        while (true)
        {
            var path = GetLogPath(day, seq);
            if (!File.Exists(path)) break;          // 新文件，直接使用
            var len = new FileInfo(path).Length;
            if (len < MaxFileSize) break;           // 仍有空间
            seq++;                                 // 满了，尝试下一个序列
        }

        _currentSeq = seq;
        var fullPath = GetLogPath(day, seq);
        _writer = new StreamWriter(fullPath, append: true, Encoding.UTF8)
        {
            AutoFlush = false                       // 批量落盘：避免每次写日志同步刷磁盘卡顿（动画更流畅）
        };
        _currentFileSize = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
        _lastFlushUtc = DateTime.MinValue;          // 新建日志首行立即落盘，保证启动记录一定存在
    }

    /// <summary>当前文件已满，关闭并切换到下一个序列文件。</summary>
    private static void RotateWriter(string day)
    {
        try { _writer?.Flush(); } catch { /* 轮转前尽量落盘 */ }
        _writer?.Dispose();

        _currentSeq++;
        var newPath = GetLogPath(day, _currentSeq);
        _writer = new StreamWriter(newPath, append: true, Encoding.UTF8)
        {
            AutoFlush = false
        };
        _currentFileSize = 0;
        _pendingLines = 0;
        _lastFlushUtc = DateTime.UtcNow;
        // 轮转后立刻执行总量治理，避免长期运行堆积几百个 5 MB 分片。
        PruneOldestFiles(AppPaths.LogsDir, MaxTotalLogBytes, newPath);
    }

    /// <summary>获取日志文件路径：序列 0 为 app-{day}.log，1+ 为 app-{day}-{n}.log。</summary>
    private static string GetLogPath(string day, int seq) =>
        seq == 0
            ? Path.Combine(AppPaths.LogsDir, $"app-{day}.log")
            : Path.Combine(AppPaths.LogsDir, $"app-{day}-{seq}.log");

    /// <summary>启动时执行一次：清理超过 30 天的旧日志文件。</summary>
    private static void EnsureStartupCleanup()
    {
        if (_startupCleanupDone) return;
        _startupCleanupDone = true;

        try
        {
            var dir = AppPaths.LogsDir;
            if (!Directory.Exists(dir)) return;

            var cutoff = DateTime.Now.AddDays(-MaxLogAgeDays);
            foreach (var file in Directory.EnumerateFiles(dir, "app-*.log"))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (info.LastWriteTime < cutoff)
                        info.Delete();
                }
                catch
                {
                    // 单个文件删除失败不影响其余清理。
                }
            }
            // 再按总字节数兜底：即便日志都在 30 天内，也保证日志目录不超过 50 MB。
            PruneOldestFiles(dir, MaxTotalLogBytes);
        }
        catch
        {
            // 清理失败不影响日志写入主流程。
        }
    }
    /// <summary>
    /// 把目录内匹配 <paramref name="searchPattern"/> 的文件总量压到 <paramref name="maxTotalBytes"/> 以内，
    /// 优先删除最旧的文件；<paramref name="keepPath"/> 指向的当前日志永不被删除。
    /// 纯文件操作、永不抛出，返回实际删除的文件数，便于单元测试。
    /// </summary>
    internal static int PruneOldestFiles(string directory, long maxTotalBytes, string? keepPath = null, string searchPattern = "app-*.log")
    {
        var deleted = 0;
        try
        {
            if (!Directory.Exists(directory) || maxTotalBytes <= 0) return 0;
            var files = new List<FileInfo>();
            long total = 0;
            foreach (var path in Directory.EnumerateFiles(directory, searchPattern))
            {
                try
                {
                    var info = new FileInfo(path);
                    total += info.Length;
                    files.Add(info);
                }
                catch { }
            }
            if (total <= maxTotalBytes) return 0;
            foreach (var info in files.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= maxTotalBytes) break;
                if (keepPath is not null && string.Equals(info.FullName, Path.GetFullPath(keepPath), StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var length = info.Length;
                    info.Delete();
                    total -= length;
                    deleted++;
                }
                catch { }
            }
        }
        catch { }
        return deleted;
    }

}
