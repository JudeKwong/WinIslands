using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using WinIslands.Services;

namespace WinIslands.Mac.Services;

/// <summary>
/// 每 30 秒后台读取一次电源来源（/usr/bin/pmset -g batt，macOS 11 起可用、无需额外权限），
/// 供「使用电池时自动降频」使用；子进程不在 UI 线程执行。
/// </summary>
public sealed class MacPowerMonitor : IDisposable
{
    private readonly System.Timers.Timer _timer;
    private int _busy;
    private bool? _last;
    private bool _disposed;

    /// <summary>电源来源变化：true = 正在使用电池。</summary>
    public event EventHandler<bool>? Changed;

    public MacPowerMonitor()
    {
        _timer = new System.Timers.Timer(30_000) { AutoReset = true };
        _timer.Elapsed += (_, _) => _ = RefreshAsync();
    }

    public void Start()
    {
        if (_disposed) return;
        if (OperatingSystem.IsMacOS()) _ = RefreshAsync();
        _timer.Start();
    }

    public async Task RefreshAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var onBattery = await Task.Run(ReadOnBattery).ConfigureAwait(false);
            if (_last == onBattery) return;
            _last = onBattery;
            Changed?.Invoke(this, onBattery);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("power source read failed: " + ex.Message);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private static bool ReadOnBattery()
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/pmset", "-g batt")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null) return false;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(2000);
            return output.Contains("'Battery Power'", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            // 台式机 / 权限异常：视为外接电源，不降频。
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
    }
}
