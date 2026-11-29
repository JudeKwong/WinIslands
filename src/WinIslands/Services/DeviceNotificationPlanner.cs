using System;
using System.Collections.Generic;
using System.Linq;

namespace WinIslands.Services;

/// <summary>
/// 设备连接提示的纯逻辑：集合差量 + 名称过滤。
/// 抽成纯函数便于单元测试，避免“通知时有时无”只能靠手动插拔验证。
/// </summary>
public static class DeviceNotificationPlanner
{
    /// <summary>
    /// 系统内部的集线器 / 主控 / 大容量存储接口不单独提示：
    /// 集线器会产生噪音，U 盘等存储设备由“逻辑驱动器”通道统一提示，避免同一设备弹两次。
    /// </summary>
    private static readonly string[] NoiseFragments =
    {
        "root hub", "usb hub", "generic usb hub", "usb 根集线器", "通用 usb 集线器",
        "host controller", "主机控制器", "xhci", "ehci", "ohci", "uhci",
        "usb mass storage", "usb 大容量存储", "usb attached scsi", "usb 附加 scsi",
        "disk drive", "磁盘驱动器", "usb volume", "usb 卷"
    };

    /// <summary>该名称是否值得推送一条连接提示。</summary>
    public static bool ShouldNotify(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var value = name.Trim();
        if (value.Length == 0) return false;
        foreach (var fragment in NoiseFragments)
        {
            if (value.Contains(fragment, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>计算前后两次快照的差量（忽略大小写）。</summary>
    public static (IReadOnlyList<string> Added, IReadOnlyList<string> Removed) Diff(
        IReadOnlyCollection<string> previous,
        IReadOnlyCollection<string> current)
    {
        var before = previous ?? Array.Empty<string>();
        var after = current ?? Array.Empty<string>();
        var added = after.Except(before, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = before.Except(after, StringComparer.OrdinalIgnoreCase).ToList();
        return (added, removed);
    }

    /// <summary>把一组设备名合并成一条副标题，最多保留 3 个，避免卡片被撑爆。</summary>
    public static string JoinNames(IEnumerable<string> names, int max = 3)
    {
        var list = (names ?? Enumerable.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, max))
            .ToList();
        return string.Join("、", list);
    }
}