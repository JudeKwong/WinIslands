using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinIslands.Glass;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 给新建的弹出菜单套上应用统一的「圆角 + 液态玻璃」样式。
/// 复用灵动岛 / 托盘菜单的 <c>UI/MenuStyle.xaml</c> 模板与 <see cref="MenuGlass"/>：
///   • 圆角 13、菜单项圆角 8、分隔线 / 悬停底色；
///   • 菜单打开时按当前外观模式启用 Menu 级玻璃图层（透明度 ≤ 0.62、模糊 ≥ 0.70），
///     玻璃关闭或窗口无法排除出屏幕捕获时自动回退到主题不透明底色。
/// 菜单文字 / 底色跟随当前明暗主题。
/// </summary>
internal static class GlassMenuStyler
{
    private static readonly Uri MenuStyleUri = new("pack://application:,,,/UI/MenuStyle.xaml");

    /// <summary>添加全局 ContextMenu / MenuItem / Separator 样式（只加一次）。</summary>
    public static void EnsureStyle(ContextMenu menu)
    {
        if (menu.Resources.MergedDictionaries.Count == 0)
            menu.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = MenuStyleUri });
    }

    /// <summary>按当前明暗主题设置菜单底色、前景与圆角描边 / 悬停色资源。</summary>
    public static void ApplyColors(ContextMenu menu, bool dark)
    {
        var bg = dark ? Color.FromRgb(0x1C, 0x1C, 0x22) : Color.FromRgb(0xF4, 0xF4, 0xF7);
        menu.Background = new SolidColorBrush(bg);
        menu.Foreground = dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F));
        menu.Resources["MenuBorderBrush"] = new SolidColorBrush(dark
            ? Color.FromArgb(0x2C, 255, 255, 255)
            : Color.FromArgb(0x22, 0, 0, 0));
        menu.Resources["MenuHoverBrush"] = new SolidColorBrush(dark
            ? Color.FromArgb(0x30, 255, 255, 255)
            : Color.FromArgb(0x18, 0, 0, 0));
    }

    /// <summary>创建圆角 + 玻璃菜单：样式、颜色与 MenuGlass 一次配好。</summary>
    public static ContextMenu CreateMenu(SettingsService settings, bool dark, out MenuGlass glass)
    {
        var menu = new ContextMenu();
        EnsureStyle(menu);
        ApplyColors(menu, dark);
        glass = AttachGlass(menu, settings);
        return menu;
    }

    /// <summary>接管菜单的玻璃：打开时按当前设置构建 Menu 级材质；关闭玻璃模式返回 null 回退实色。</summary>
    public static MenuGlass AttachGlass(ContextMenu menu, SettingsService settings)
    {
        return new MenuGlass(menu, tint =>
            GlassMode.IsEnabled(GlassMode.Normalize(settings.Current.LiquidGlassMode))
                && !PerformanceProfile.PreferReducedEffects
                ? GlassMaterials.Build(settings.Current, GlassSurfaceKind.Menu, tint)
                : null);
    }
}
