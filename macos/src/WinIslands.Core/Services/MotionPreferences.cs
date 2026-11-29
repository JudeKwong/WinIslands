using System;

namespace WinIslands.Services;

/// <summary>
/// 动效偏好（无障碍）：把“系统减少动态效果”和“应用设置”合并成最终动效时长。
/// 纯逻辑，不依赖 Avalonia / AppKit，便于单元测试。
/// </summary>
public static class MotionPreferences
{
    /// <summary>减少动态效果时，布局动画近似立即完成（毫秒）。</summary>
    public const double ReducedLayoutMilliseconds = 1;

    /// <summary>减少动态效果时，交叉淡入淡出保留的极短时长（毫秒）。</summary>
    public const double ReducedFadeMilliseconds = 60;

    /// <summary>动画时长的绝对上限，防止异常设置把窗口卡住（毫秒）。</summary>
    public const double MaxMilliseconds = 8000;

    /// <summary>
    /// 解析 `defaults read com.apple.universalaccess reduceMotion` 的输出。
    /// 键不存在、命令失败或输出无法识别时一律视为“未开启”，保证不影响启动。
    /// </summary>
    public static bool ParseSystemReduceMotion(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        var text = output.Trim().Trim('"').Trim().ToLowerInvariant();
        if (text.Length == 0) return false;
        if (text is "1" or "true" or "yes" or "y" or "on" or "enabled") return true;
        if (text is "0" or "false" or "no" or "n" or "off" or "disabled") return false;
        // 兼容 “1;”/“1.0” 之类的变体，但绝不把错误文本当成开启。
        if (double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            return number > 0.5;
        }
        return false;
    }

    /// <summary>应用设置或系统设置任一要求减少动态效果，就生效。</summary>
    public static bool ShouldReduceMotion(bool userSetting, bool systemReduceMotion)
        => userSetting || systemReduceMotion;

    /// <summary>计算布局（尺寸/位移）动画时长。</summary>
    public static TimeSpan LayoutDuration(bool reduceMotion, double requestedMilliseconds)
    {
        if (reduceMotion) return TimeSpan.FromMilliseconds(ReducedLayoutMilliseconds);
        return TimeSpan.FromMilliseconds(Clamp(requestedMilliseconds));
    }

    /// <summary>计算交叉淡入淡出时长；减少动态效果时缩短但不完全消失，避免画面突兀。</summary>
    public static TimeSpan FadeDuration(bool reduceMotion, double requestedMilliseconds)
    {
        var requested = Clamp(requestedMilliseconds);
        if (!reduceMotion) return TimeSpan.FromMilliseconds(requested);
        return TimeSpan.FromMilliseconds(Math.Min(ReducedFadeMilliseconds, requested));
    }

    private static double Clamp(double milliseconds)
    {
        if (double.IsNaN(milliseconds) || milliseconds < 0) return 0;
        return Math.Min(milliseconds, MaxMilliseconds);
    }
}
