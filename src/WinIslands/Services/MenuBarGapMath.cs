using System.Windows;
using System.Windows.Media;

namespace WinIslands.Services;

/// <summary>灵动岛卡片当前在屏幕上的形状：外接矩形（DIP）与圆角半径（随展开 / 收起实时变化）。</summary>
public readonly record struct IslandCardShape(Rect Bounds, double CornerRadius);

/// <summary>
/// 菜单栏中央「灵动岛缺口」的几何计算（纯函数，便于测试）。
/// 缺口不是固定宽度：它取自主屏灵动岛卡片当前的屏幕矩形（随展开 / 收起实时变化），
/// 左右各多留 sidePadding 的间隙；岛隐藏、移出菜单栏顶部或不在同一屏时返回 null（菜单栏保持整条）。
/// </summary>
public static class MenuBarGapMath
{
    public const double DefaultSidePadding = 10.0;

    /// <summary>返回缺口在菜单栏窗口内的 (Left, Width)；没有缺口时返回 null。</summary>
    public static (double Left, double Width)? Compute(Rect? islandCard, Rect bar, double sidePadding = DefaultSidePadding)
    {
        if (islandCard is not Rect r || r.IsEmpty || !(r.Width > 1.0)) return null;
        if (!(bar.Width > 0.0) || !(bar.Height > 0.0)) return null;
        // 只与菜单栏在垂直方向上真正重叠的岛才开缺口（岛被拖到下面时闭合）。
        if (r.Right <= bar.Left || r.Left >= bar.Right) return null;
        if (r.Top >= bar.Bottom || r.Bottom <= bar.Top) return null;

        var padding = double.IsFinite(sidePadding) && sidePadding >= 0 ? sidePadding : DefaultSidePadding;
        var left = r.Left - bar.Left - padding;
        var width = r.Width + padding * 2.0;
        if (left < 0) { width += left; left = 0; }
        var maxWidth = bar.Width - left;
        if (width > maxWidth) width = maxWidth;
        if (!(width > 0.0)) return null;
        return (left, width);
    }

    /// <summary>
    /// 构造菜单栏窗口坐标里的缺口几何（用于 Clip 与命中测试）：与岛同形的圆角矩形，外扩 sidePadding；
    /// 顶部平直段延伸到菜单栏顶边，让菜单栏从顶边完整断开、两侧顺着岛体圆肩收窄。
    /// 岛不在菜单栏范围内时返回 null。
    /// </summary>
    public static Geometry? BuildNotchHole(IslandCardShape? shape, Rect bar, double sidePadding = DefaultSidePadding)
    {
        if (shape is not IslandCardShape s || s.Bounds.IsEmpty || !(s.Bounds.Width > 1.0)) return null;
        if (!(bar.Width > 0.0) || !(bar.Height > 0.0)) return null;
        if (s.Bounds.Right <= bar.Left || s.Bounds.Left >= bar.Right) return null;
        if (s.Bounds.Top >= bar.Bottom || s.Bounds.Bottom <= bar.Top) return null;

        var padding = double.IsFinite(sidePadding) && sidePadding >= 0 ? sidePadding : DefaultSidePadding;
        var holeRect = new Rect(
            s.Bounds.Left - bar.Left - padding,
            s.Bounds.Top - bar.Top - padding,
            s.Bounds.Width + padding * 2.0,
            s.Bounds.Height + padding * 2.0);
        var radius = Math.Max(0.0, (double.IsFinite(s.CornerRadius) ? s.CornerRadius : 0.0) + padding);
        radius = Math.Min(radius, Math.Min(holeRect.Width, holeRect.Height) / 2.0);
        Geometry rounded = new RectangleGeometry(holeRect, radius, radius);
        var flatWidth = holeRect.Width - radius * 2.0;
        if (flatWidth > 0.5 && holeRect.Top > -0.5)
        {
            // 岛顶部圆角之间的平直段：向上延伸切到菜单栏顶边（不留下一条横杠）。
            var strip = new RectangleGeometry(new Rect(holeRect.Left + radius, -8.0, flatWidth, holeRect.Top + 9.0));
            rounded = new CombinedGeometry(GeometryCombineMode.Union, rounded, strip);
        }
        return rounded;
    }
}
