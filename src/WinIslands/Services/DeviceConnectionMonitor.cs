using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace WinIslands.Services;

/// <summary>
/// 通用外接设备（USB 外设、U 盘、移动硬盘等）的连接 / 移除提示。
/// 双通道设计：
///   1) SetupAPI 枚举在线 USB 设备接口：负责鼠标、键盘、摄像头、扩展坞等外设；
///   2) 逻辑驱动器轮询：负责 U 盘 / 移动硬盘，能拿到卷标与盘符。
/// 启动时先建立基线，不补发已在线设备；定时差量保证不会依赖容易失效的 WinRT 条件查询。
/// </summary>
public sealed class DeviceConnectionMonitor : IDisposable
{
    private const int RepeatWindowSeconds = 15;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly DeviceSnapshotTracker _usbTracker = new();
    private readonly DeviceSnapshotTracker _driveTracker = new();
    private readonly Dictionary<string, DateTime> _recent = new(StringComparer.OrdinalIgnoreCase);

    private Timer? _pollTimer;
    private bool _started;

    private int _refreshRunning;

    /// <summary>设备已连接（参数：设备名 / 卷标 + 盘符）。</summary>
    public event EventHandler<string>? DeviceConnected;
    /// <summary>设备已移除（参数：设备名 / 卷标 + 盘符）。</summary>
    public event EventHandler<string>? DeviceDisconnected;

    public void Start()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
            _usbTracker.Reset();
            _driveTracker.Reset();
            _recent.Clear();
        }

        _pollTimer?.Dispose();
        _pollTimer = new Timer(_ => RefreshAll(), null, TimeSpan.FromMilliseconds(250), PollInterval);
        AppLogger.Info("Device connection monitor started (native USB + drive poll).");
    }

    private void RefreshAll()
    {
        if (!_started) return;
        if (BackgroundActivityGate.Current.BackgroundSuspended) return;
        if (Interlocked.Exchange(ref _refreshRunning, 1) == 1) return;
        try
        {
            RefreshUsb();
            RefreshDrives();
        }
        finally
        {
            Interlocked.Exchange(ref _refreshRunning, 0);
        }
    }

    private void RefreshUsb()
    {
        Dictionary<string, string> snapshot;
        try
        {
            snapshot = NativeDeviceEnumerator.GetPresentUsbDevices();
        }
        catch (Exception ex)
        {
            AppLogger.Debug($"USB refresh skipped: {ex.Message}");
            return;
        }

        var current = snapshot
            .Where(kv => DeviceNotificationPlanner.ShouldNotify(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        List<KeyValuePair<string, string>> added;
        List<KeyValuePair<string, string>> removed;
        bool hadBaseline;
        lock (_gate)
        {
            hadBaseline = _usbTracker.BaselineReady;
            _usbTracker.TryApply(current, out added, out removed);
        }
        if (!hadBaseline) return; // 首次快照只建基线，不补发已在线设备

        Emit(added.Select(kv => kv.Value).ToList(), removed.Select(kv => kv.Value).ToList());
    }

    private void RefreshDrives()
    {
        Dictionary<string, string> current;
        try { current = SnapshotDrives(); }
        catch (Exception ex)
        {
            AppLogger.Debug($"Drive snapshot skipped: {ex.Message}");
            return;
        }

        List<KeyValuePair<string, string>> added;
        List<KeyValuePair<string, string>> removed;
        bool hadBaseline;
        lock (_gate)
        {
            hadBaseline = _driveTracker.BaselineReady;
            _driveTracker.TryApply(current, out added, out removed);
        }
        if (!hadBaseline) return; // 首次快照只建基线，不补发已挂载的盘

        Emit(added.Select(kv => kv.Value).ToList(), removed.Select(kv => kv.Value).ToList());
    }

    private void Emit(IReadOnlyCollection<string> added, IReadOnlyCollection<string> removed)
    {
        if (added.Count == 0 && removed.Count == 0) return;

        List<string> connected;
        List<string> disconnected;
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            connected = added
                .Where(n => MarkRecent("c:" + n, now))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            disconnected = removed
                .Where(n => MarkRecent("d:" + n, now))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (_recent.Count > 256)
            {
                var cutoff = now.AddMinutes(-5);
                foreach (var key in _recent.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList())
                    _recent.Remove(key);
            }
        }

        if (connected.Count > 0)
            Raise(DeviceConnected, DeviceNotificationPlanner.JoinNames(connected), "connected");
        if (disconnected.Count > 0)
            Raise(DeviceDisconnected, DeviceNotificationPlanner.JoinNames(disconnected), "disconnected");
    }

    private bool MarkRecent(string key, DateTime now)
    {
        if (_recent.TryGetValue(key, out var last) && (now - last).TotalSeconds < RepeatWindowSeconds)
            return false;
        _recent[key] = now;
        return true;
    }

    /// <summary>当前逻辑驱动器快照：key = 根路径（E:\），value = 展示名（卷标 (E:)）。</summary>
    private static Dictionary<string, string> SnapshotDrives()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is DriveType.Network or DriveType.NoRootDirectory
                    or DriveType.CDRom or DriveType.Unknown)
                    continue;

                var letter = drive.Name.TrimEnd('\\');
                var label = string.Empty;
                try { if (drive.IsReady) label = drive.VolumeLabel?.Trim() ?? string.Empty; } catch { }

                map[drive.RootDirectory.FullName] =
                    string.IsNullOrWhiteSpace(label) ? letter : $"{label} ({letter})";
            }
            catch { /* 单个驱动器异常不影响其它盘 */ }
        }
        return map;
    }

    private void Raise(EventHandler<string>? handler, string name, string kind)
    {
        if (handler is null || string.IsNullOrWhiteSpace(name)) return;
        AppLogger.Info($"Device event: {kind} '{name}'");
        try { handler(this, name); }
        catch (Exception ex) { AppLogger.Warn($"Device event handler failed: {ex.Message}"); }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _started = false;
            _usbTracker.Reset();
            _driveTracker.Reset();
            _recent.Clear();
        }

        try { _pollTimer?.Dispose(); } catch { }
        _pollTimer = null;
        AppLogger.Info("Device connection monitor stopped.");
    }

    public void Dispose() => Stop();
}
