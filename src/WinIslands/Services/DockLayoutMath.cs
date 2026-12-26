using System;
using System.Collections.Generic;

namespace WinIslands.Services;

/// <summary>
/// Dock 的纯几何 / 放大曲线（与 WPF 解耦，便于单元测试）。
/// 交互参考 MacDock（Yuniuy/MacDock，MIT）的鼠标扫过程序坞时图标依次抬起的波峰：
/// 指针下方的图标放大到 <see cref="NormalizeMagnification"/> 倍，向两侧按余弦钟形衰减。
/// </summary>
public static class DockLayoutMath
{
    public const double DefaultIconSize = 38.0;
    public const double MinIconSize = 32.0;
    public const double MaxIconSize = 80.0;
    public const double DefaultMagnification = 1.55;
    public const double MinMagnification = 1.0;
    public const double MaxMagnification = 2.2;
    public const double DefaultRange = 141.0; // 3 × (38 + 9)，与 MacDock 的 R = 3 × (b + gap) 一致
    public const double MinRange = 50.0;
    public const double MaxRange = 240.0;
    public const double DefaultSpacing = 9.0;
    public const double MinSpacing = 0.0;
    public const double MaxSpacing = 24.0;
    public const double DefaultBottomMargin = 8.0;
    public const double MinBottomMargin = 0.0;
    public const double MaxBottomMargin = 40.0;

    /// <summary>程序坞背景条左右内边距（DIP）。</summary>
    public const double BarPaddingX = 12.0;

    /// <summary>程序坞背景条上下内边距（DIP）。</summary>
    public const double BarPaddingY = 11.5;

    public static double NormalizeIconSize(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinIconSize, MaxIconSize) : DefaultIconSize;

    public static double NormalizeMagnification(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinMagnification, MaxMagnification) : DefaultMagnification;

    public static double NormalizeRange(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinRange, MaxRange) : DefaultRange;

    public static double NormalizeSpacing(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinSpacing, MaxSpacing) : DefaultSpacing;

    public static double NormalizeBottomMargin(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinBottomMargin, MaxBottomMargin) : DefaultBottomMargin;

    /// <summary>
    /// 放大曲线（取自 MacDock 的悬停波峰）：
    /// 距离 0 → <paramref name="maxScale"/>，距离 ≥ <paramref name="range"/> → 1，
    /// 中间为 cos⁴(π·d/(2R)) —— 指针下最高，向两侧快速但平滑地衰减，
    /// 形成一道连续而不过分扩散的波峰，而不是硬边。
    /// </summary>
    public static double ScaleForDistance(double distance, double range, double maxScale)
    {
        var max = NormalizeMagnification(maxScale);
        if (max <= 1.0 || !double.IsFinite(distance)) return 1.0;
        if (!(range > 0.0) || double.IsNaN(range)) return 1.0;
        var t = Math.Clamp(distance / range, 0.0, 1.0);
        var c = Math.Cos(Math.PI * t * 0.5);
        var bell = c * c;
        bell *= bell;
        return 1.0 + (max - 1.0) * bell;
    }

    /// <summary>对每个基准中心计算当前指针下的目标缩放（指针在窗口坐标系 X）。</summary>
    public static double[] ComputeScaleTargets(IReadOnlyList<double> baseCenters, double pointerX,
        double range, double maxScale)
    {
        var n = baseCenters?.Count ?? 0;
        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var distance = double.IsFinite(pointerX) ? Math.Abs(pointerX - baseCenters![i]) : double.PositiveInfinity;
            result[i] = ScaleForDistance(distance, range, maxScale);
        }
        return result;
    }

    /// <summary>程序坞在基准（未放大）状态下的总宽度。</summary>
    public static double ComputeBaseBarWidth(int count, double iconSize, double spacing, double paddingX = BarPaddingX)
    {
        if (count <= 0) return 2.0 * Math.Max(0.0, paddingX);
        return 2.0 * Math.Max(0.0, paddingX) + count * iconSize + (count - 1) * Math.Max(0.0, spacing);
    }

    /// <summary>按每个图标的缩放计算当前程序坞总宽度（放大的图标会撑开胶囊）。</summary>
    public static double ComputeBarWidth(IReadOnlyList<double> scales, double iconSize, double spacing,
        double paddingX = BarPaddingX)
    {
        var n = scales?.Count ?? 0;
        if (n <= 0) return 2.0 * Math.Max(0.0, paddingX);
        var total = 2.0 * Math.Max(0.0, paddingX) + (n - 1) * Math.Max(0.0, spacing);
        for (var i = 0; i < n; i++)
        {
            var s = scales![i];
            if (!double.IsFinite(s) || s < 0.0) s = 1.0;
            total += iconSize * s;
        }
        return total;
    }

    /// <summary>基准（全部 scale=1）时每个图标的中心 X：程序坞默认在窗口水平居中。</summary>
    public static double[] ComputeBaseCenters(int count, double windowWidth, double iconSize, double spacing,
        double paddingX = BarPaddingX)
    {
        if (count <= 0) return Array.Empty<double>();
        var baseWidth = ComputeBaseBarWidth(count, iconSize, spacing, paddingX);
        var left = (windowWidth - baseWidth) / 2.0 + paddingX;
        var centers = new double[count];
        for (var i = 0; i < count; i++)
        {
            centers[i] = left + iconSize / 2.0 + i * (iconSize + spacing);
        }
        return centers;
    }

    /// <summary>
    /// 给定每个图标的当前缩放与程序坞左边缘，计算每个图标的中心 X（放大的图标占更宽的槽位，
    /// 相邻图标被顺序推开）。返回数组长度 = scales.Count。
    /// </summary>
    public static double[] ComputeCenters(IReadOnlyList<double> scales, double barLeft, double iconSize,
        double spacing, double paddingX = BarPaddingX)
    {
        var n = scales?.Count ?? 0;
        var centers = new double[n];
        var x = barLeft + paddingX;
        for (var i = 0; i < n; i++)
        {
            var s = scales![i];
            if (!double.IsFinite(s) || s < 0.0) s = 1.0;
            var width = iconSize * s;
            centers[i] = x + width / 2.0;
            x += width + spacing;
        }
        return centers;
    }

    /// <summary>窗口高度：最大放大图标的高度 + 上下留白 + 底边距 + 一点阴影余量。</summary>
    public static double ComputeWindowHeight(double iconSize, double maxScale, double barPaddingY,
        double bottomMargin)
    {
        var maxIcon = iconSize * NormalizeMagnification(maxScale);
        return Math.Ceiling(maxIcon + barPaddingY * 2 + Math.Max(0, bottomMargin) + 16.0);
    }
}
