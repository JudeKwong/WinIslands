using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>设备连接提示（USB / U 盘 / 移动硬盘）的纯逻辑回归测试。</summary>
public sealed class DeviceNotificationTests
{
    [Fact]
    public void Diff_ReportsNewAndRemovedDevices()
    {
        var (added, removed) = DeviceNotificationPlanner.Diff(
            new[] { "鼠标", "键盘" },
            new[] { "键盘", "U盘 (E:)" });

        Assert.Equal(new[] { "U盘 (E:)" }, added);
        Assert.Equal(new[] { "鼠标" }, removed);
    }

    [Fact]
    public void Diff_IsCaseInsensitive()
    {
        var (added, removed) = DeviceNotificationPlanner.Diff(
            new[] { "Logitech Mouse" },
            new[] { "logitech mouse" });

        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Fact]
    public void Diff_EmptySnapshotsProduceNothing()
    {
        var (added, removed) = DeviceNotificationPlanner.Diff(Array.Empty<string>(), Array.Empty<string>());
        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("USB Root Hub")]
    [InlineData("USB 根集线器")]
    [InlineData("Generic USB Hub")]
    [InlineData("Intel(R) USB 3.1 eXtensible Host Controller")]
    [InlineData("USB 大容量存储设备")]
    [InlineData("USB Mass Storage Device")]
    [InlineData("磁盘驱动器")]
    public void ShouldNotify_FiltersInternalInterfaces(string? name)
    {
        Assert.False(DeviceNotificationPlanner.ShouldNotify(name));
    }

    // 回归：普通 USB 外设（鼠标/键盘/摄像头）在系统里大多就叫 "USB Composite Device"，
    // 3.2.1 之前把它当内部接口过滤掉，导致“插了设备没通知”。这里锁定它必须提示。
    [Theory]
    [InlineData("罗技 G502")]
    [InlineData("USB Composite Device")]
    [InlineData("USB 复合设备")]
    [InlineData("USB 输入设备")]
    [InlineData("HD Webcam")]
    [InlineData("KINGSTON (E:)")]
    public void ShouldNotify_KeepsUserFacingDevices(string name)
    {
        Assert.True(DeviceNotificationPlanner.ShouldNotify(name));
    }

    [Fact]
    public void JoinNames_DeduplicatesAndCapsAtThree()
    {
        var joined = DeviceNotificationPlanner.JoinNames(new[] { "A", "a", "B", "C", "D" });
        Assert.Equal("A、B、C", joined);
    }

    [Fact]
    public void JoinNames_SkipsBlankEntries()
    {
        Assert.Equal("键盘", DeviceNotificationPlanner.JoinNames(new[] { " ", "键盘", "" }));
    }

    [Fact]
    public void DeviceNotifyDefaultsToOn()
    {
        Assert.True(new AppSettings().DeviceNotifyEnabled);
    }
}