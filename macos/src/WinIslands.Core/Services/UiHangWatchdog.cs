using System;
using System.Threading;

namespace WinIslands.Services;

/// <summary>
/// 主线程心跳看门狗。UI 线程只负责调用 <see cref="Beat"/>，后台计时器检查心跳年龄。
/// 达到硬阈值时每个卡死周期只触发一次 <see cref="HardHangDetected"/>，恢复心跳后自动复位。
/// </summary>
public sealed class UiHangWatchdog : IDisposable
{
    private static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly TimeSpan _hardHangAfter;
    private readonly TimeSpan _checkInterval;
    private readonly Func<DateTime> _utcNow;
    private readonly Timer _timer;

    private DateTime _lastBeatUtc;
    private bool _hardHangRaised;
    private bool _disposed;

    public UiHangWatchdog(TimeSpan hardHangAfter, TimeSpan? checkInterval = null, Func<DateTime>? utcNow = null)
    {
        if (hardHangAfter <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(hardHangAfter), "硬卡死阈值必须大于零。");

        _hardHangAfter = hardHangAfter;
        _checkInterval = checkInterval is { } value && value > TimeSpan.Zero ? value : DefaultCheckInterval;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _lastBeatUtc = _utcNow();
        _timer = new Timer(_ => Check(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public TimeSpan HardHangAfter => _hardHangAfter;
    public TimeSpan CheckInterval => _checkInterval;

    /// <summary>硬卡死事件在后台计时器线程触发；订阅方不得直接操作 UI。</summary>
    public event Action<TimeSpan>? HardHangDetected;

    public DateTime LastHeartbeatUtc
    {
        get { lock (_gate) return _lastBeatUtc; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UiHangWatchdog));
            _lastBeatUtc = _utcNow();
            _hardHangRaised = false;
            _timer.Change(_checkInterval, _checkInterval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>由 UI 线程周期调用；恢复心跳时允许下一次卡死再次触发事件。</summary>
    public void Beat()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _lastBeatUtc = _utcNow();
            _hardHangRaised = false;
        }
    }

    /// <summary>执行一次检查。公开给单元测试，生产环境由内部计时器调用。</summary>
    public UiHangCheckResult Check()
    {
        DateTime now;
        TimeSpan age;
        var shouldRaise = false;

        lock (_gate)
        {
            if (_disposed) return default;
            now = _utcNow();
            age = now - _lastBeatUtc;
            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
            if (age >= _hardHangAfter && !_hardHangRaised)
            {
                _hardHangRaised = true;
                shouldRaise = true;
            }
        }

        if (shouldRaise)
        {
            try { HardHangDetected?.Invoke(age); }
            catch { /* 看门狗不能在回调异常时停止工作 */ }
        }

        return new UiHangCheckResult(age, age >= _hardHangAfter, shouldRaise, now);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        _timer.Dispose();
    }
}

public readonly record struct UiHangCheckResult(
    TimeSpan HeartbeatAge,
    bool IsUnresponsive,
    bool TriggeredHardHang,
    DateTime CheckedAtUtc);