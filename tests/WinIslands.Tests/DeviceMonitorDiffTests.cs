using System;
using System.Collections.Generic;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// 设备连接监控的核心语义回归测试。
/// 这两个监控最怕两种事故：
///   1. 启动时把“已经在线”的设备全部当成新连接刷一串通知；
///   2. 枚举偶发失败被当成“设备全拔了”，刷一串断开通知。
/// 下面把这两条和正常差量都锁死。
/// </summary>
public sealed class DeviceMonitorDiffTests
{
    private static Dictionary<string, string> Snapshot(params (string Key, string Name)[] items)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, name) in items) map[key] = name;
        return map;
    }

    [Fact]
    public void Tracker_FirstSnapshot_OnlyBuildsBaseline()
    {
        var tracker = new DeviceSnapshotTracker();

        var changed = tracker.TryApply(
            Snapshot(("bt:01", "耳机"), ("bt:02", "鼠标")),
            out var added, out var removed);

        Assert.False(changed);
        Assert.True(tracker.BaselineReady);
        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Fact]
    public void Tracker_ReportsAddedAndRemoved()
    {
        var tracker = new DeviceSnapshotTracker();
        tracker.TryApply(Snapshot(("bt:01", "耳机"), ("bt:02", "鼠标")), out _, out _);

        var changed = tracker.TryApply(
            Snapshot(("bt:02", "鼠标"), ("bt:03", "键盘")),
            out var added, out var removed);

        Assert.True(changed);
        Assert.Single(added);
        Assert.Equal("键盘", added[0].Value);
        Assert.Single(removed);
        Assert.Equal("耳机", removed[0].Value);
    }

    [Fact]
    public void Tracker_EmptyToEmpty_IsNotChanged()
    {
        var tracker = new DeviceSnapshotTracker();
        tracker.TryApply(Snapshot(), out _, out _);

        Assert.False(tracker.TryApply(Snapshot(), out var added, out var removed));
        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Fact]
    public void Tracker_IsCaseInsensitiveOnKeys()
    {
        var tracker = new DeviceSnapshotTracker();
        tracker.TryApply(Snapshot(("BT:01", "耳机")), out _, out _);

        Assert.False(tracker.TryApply(Snapshot(("bt:01", "耳机")), out var added, out var removed));
        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Fact]
    public void Bluetooth_NewDevice_RaisesConnectedExactlyOnce()
    {
        var state = Snapshot(("bt:01", "耳机"));
        using var monitor = new BluetoothMonitor(() => new Dictionary<string, string>(state, StringComparer.OrdinalIgnoreCase));

        var connected = new List<string>();
        var disconnected = new List<string>();
        monitor.DeviceConnected += (_, name) => connected.Add(name);
        monitor.DeviceDisconnected += (_, name) => disconnected.Add(name);

        monitor.PollOnceForTest();               // 1) 基线：不通知
        Assert.Empty(connected);
        Assert.Empty(disconnected);

        state = Snapshot(("bt:01", "耳机"), ("bt:02", "键盘"));
        monitor.PollOnceForTest();               // 2) 新设备：只报一次连接
        Assert.Equal(new[] { "键盘" }, connected);
        Assert.Empty(disconnected);

        monitor.PollOnceForTest();               // 3) 无变化：不重复通知
        Assert.Single(connected);
        Assert.Empty(disconnected);

        state = Snapshot(("bt:02", "键盘"));
        monitor.PollOnceForTest();               // 4) 移除：只报一次断开
        Assert.Single(connected);
        Assert.Equal(new[] { "耳机" }, disconnected);
    }

    [Fact]
    public void Bluetooth_EnumerationFailure_DoesNotReportDisconnects()
    {
        var fail = false;
        var state = Snapshot(("bt:01", "耳机"));
        using var monitor = new BluetoothMonitor(() =>
        {
            if (fail) throw new InvalidOperationException("native enumeration failed");
            return new Dictionary<string, string>(state, StringComparer.OrdinalIgnoreCase);
        });

        var connected = new List<string>();
        var disconnected = new List<string>();
        monitor.DeviceConnected += (_, name) => connected.Add(name);
        monitor.DeviceDisconnected += (_, name) => disconnected.Add(name);

        monitor.PollOnceForTest();               // 基线
        fail = true;
        monitor.PollOnceForTest();               // 枚举失败：必须跳过，不能当成“全部断开”
        Assert.Empty(disconnected);

        fail = false;
        monitor.PollOnceForTest();               // 恢复正常且设备仍在：仍然不通知
        Assert.Empty(connected);
        Assert.Empty(disconnected);
    }
}