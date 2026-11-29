using System.IO;
﻿using System.Diagnostics;
using System.Text.Json;

namespace WinIslands.Services;

/// <summary>
/// 持久化的崩溃/挂起历史。仅保存 UTC 时间戳，用于判断是否应进入安全模式；
/// 正常退出时清空，避免把偶发崩溃永远当成故障。
/// </summary>
public sealed class RecoveryHistory
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);
    public const int DefaultCrashThreshold = 3;

    private readonly string _path;
    private readonly object _gate = new();

    public RecoveryHistory(string path) => _path = path;

    public static RecoveryHistory Default => new(Path.Combine(AppPaths.AppDataDir, "recovery-history.json"));

    public IReadOnlyList<DateTime> Load(DateTime utcNow)
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return Array.Empty<DateTime>();
                var items = JsonSerializer.Deserialize<List<DateTime>>(File.ReadAllText(_path)) ?? new();
                return items.Where(t => utcNow - t <= TimeSpan.FromHours(24)).OrderBy(t => t).ToList();
            }
            catch
            {
                return Array.Empty<DateTime>();
            }
        }
    }

    public void RecordCrash(DateTime utcNow)
    {
        lock (_gate)
        {
            try
            {
                List<DateTime> items;
                try
                {
                    items = File.Exists(_path)
                        ? JsonSerializer.Deserialize<List<DateTime>>(File.ReadAllText(_path)) ?? new()
                        : new List<DateTime>();
                }
                catch
                {
                    items = new List<DateTime>(); // 文件损坏时丢弃旧历史，但必须保住本次记录
                }
                items.RemoveAll(t => utcNow - t > TimeSpan.FromHours(24));
                items.Add(utcNow);
                if (items.Count > 20) items.RemoveRange(0, items.Count - 20);
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(_path, JsonSerializer.Serialize(items));
            }
            catch { /* 恢复历史写入失败不能影响崩溃处理 */ }
        }
    }

    public bool ShouldEnterSafeMode(DateTime utcNow,
        int threshold = DefaultCrashThreshold,
        TimeSpan? window = null)
    {
        threshold = Math.Max(1, threshold);
        var span = window ?? DefaultWindow;
        if (span <= TimeSpan.Zero) span = DefaultWindow;
        var count = Load(utcNow).Count(t => utcNow - t <= span);
        return count >= threshold;
    }

    public void Clear()
    {
        lock (_gate)
        {
            try { if (File.Exists(_path)) File.Delete(_path); } catch { }
        }
    }
}

/// <summary>
/// 延迟重启助手：旧进程退出后再启动新实例，避免单实例互斥导致"重启即退出"。
/// 以 <c>--restart-helper=&lt;pid&gt;</c> 启动自身，助手等待目标进程退出后拉起正式实例。
/// </summary>
public static class RestartHelper
{
    public const string ArgPrefix = "--restart-helper=";
    public const string RecoveredArg = "--recovered-after-restart";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    public static bool IsHelperInvocation(string[] args) =>
        args.Any(a => a.StartsWith(ArgPrefix, StringComparison.OrdinalIgnoreCase));

    public static int? ParseTargetPid(string[] args)
    {
        var arg = args.FirstOrDefault(a => a.StartsWith(ArgPrefix, StringComparison.OrdinalIgnoreCase));
        if (arg is null) return null;
        return int.TryParse(arg[ArgPrefix.Length..], out var pid) && pid > 0 ? pid : null;
    }

    /// <summary>启动等待旧进程退出的助手。调用方随后应尽快结束当前进程。</summary>
    public static bool TrySchedule(out string? error)
    {
        error = null;
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
            {
                error = "无法确定当前可执行文件路径";
                return false;
            }
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = ArgPrefix + Environment.ProcessId,
            };
            if (Process.Start(psi) is null)
            {
                error = "重启助手启动失败";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>在助手进程中等待旧进程退出，然后拉起正式实例。返回后调用方应关闭助手。</summary>
    public static void RunHelper(int targetPid, Action shutdown)
    {
        var thread = new Thread(() =>
        {
            try
            {
                try
                {
                    using var target = Process.GetProcessById(targetPid);
                    target.WaitForExit((int)WaitTimeout.TotalMilliseconds);
                }
                catch (ArgumentException) { /* 旧进程已退出 */ }
                catch { }

                Thread.Sleep(900); // 等单实例互斥量释放
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Normal,
                        Arguments = RecoveredArg,
                    });
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Restart helper failed", ex);
            }
            finally
            {
                shutdown();
            }
        })
        {
            IsBackground = true,
            Name = "WinIslandsRestartHelper",
        };
        thread.Start();
    }
}
