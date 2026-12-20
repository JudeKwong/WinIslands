using System;
using System.Windows;
using System.Windows.Interop;
using WinIslands.Glass;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 灵动岛卡片的液态玻璃（材质移植自 Atrium Desktop，MIT）。
///
/// 玻璃图层放在卡片最底层，尺寸跟随 Card，圆角跟随 Card 的运行时裁剪半径，
/// 所以展开/收起、拖动、多显示器缩放都不需要额外的几何代码。
/// 抓屏要求窗口排除在捕获之外（WDA_EXCLUDEFROMCAPTURE），否则会把灵动岛自己折进玻璃里。
/// 抓屏或合成长时间失败时，图层停摆，卡片原来的底色自动接管，等于无损回退。
///
/// 外观模式（<see cref="GlassMode"/>）是设置窗口与右键菜单共用的唯一状态：
/// 关闭 = 改动前的不透明外观，通透 / 磨砂 = 两个预设，自定义 = settings.json 里的逐项数值。
/// </summary>
public partial class IslandWindow
{
    private bool _glassInitialized;
    private MenuGlass? _menuGlass;

    /// <summary>在构造函数里（InitializeComponent 之后）调用一次。</summary>
    internal void InitializeLiquidGlass()
    {
        if (_glassInitialized) return;
        _glassInitialized = true;

        GlassSurface.IsActive = false;
        SyncGlassGeometry();

        // 右键菜单也用同一套外观模式：菜单是文字表面，材质由 GlassMaterials 单独压得更实。
        _menuGlass = new MenuGlass(IslandMenu, tint =>
            GlassMode.IsEnabled(_settings.Current.LiquidGlassMode)
                ? GlassMaterials.Build(_settings.Current, GlassSurfaceKind.Menu, tint)
                : null);

        // 用 LayoutUpdated 而不是 SizeChanged：卡片的圆角裁剪是在 OnCardSizeChanged 里更新的，
        // LayoutUpdated 一定跑在它之后，圆角不会落后一帧。
        Card.LayoutUpdated += (_, _) => SyncGlassGeometry();
        Loaded += (_, _) => RefreshLiquidGlass();
        Closed += (_, _) =>
        {
            GlassSurface.IsActive = false;
            _menuGlass?.Dispose();
            _menuGlass = null;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);
        };
    }

    /// <summary>圆角与卡片保持一致（卡片用 RectangleGeometry 做运行时圆角裁剪）。</summary>
    private void SyncGlassGeometry()
    {
        var radius = _cardClip?.RadiusX ?? 28;
        GlassSurface.CornerRadius = Math.Max(4, radius);
    }

    /// <summary>按当前设置应用外观模式，并同步窗口抓屏豁免与菜单勾选。</summary>
    internal void RefreshLiquidGlass()
    {
        var settings = _settings.Current;
        var mode = GlassMode.Normalize(settings.LiquidGlassMode);
        GlassSurface.Material = GlassMaterials.Build(settings, GlassSurfaceKind.Island);
        GlassSurface.ResetFailure();

        // 玻璃必须能看到窗口背后的内容：窗口拿不到"排除出捕获"的权限时宁可不启用，
        // 否则抓到的画面里是灵动岛自己，玻璃会把自己折进去。
        bool enable = GlassMode.IsEnabled(mode);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (enable && hwnd != IntPtr.Zero)
            enable = DesktopBackdropCapture.ExcludeFromCapture(hwnd, true);
        else if (hwnd != IntPtr.Zero)
            DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);

        if (!enable && GlassMode.IsEnabled(mode))
            Services.AppLogger.Warn("LiquidGlass: 当前窗口无法排除出屏幕捕获，已回退到不透明外观");

        GlassSurface.IsActive = enable;
        SyncGlassMenu(mode);
    }

    /// <summary>右键菜单的勾选状态跟随当前模式。</summary>
    internal void SyncGlassMenu(string? mode = null)
    {
        var current = GlassMode.Normalize(mode ?? _settings.Current.LiquidGlassMode);
        if (MenuGlassOff is not null) MenuGlassOff.IsChecked = current == GlassMode.Off;
        if (MenuGlassLiquid is not null) MenuGlassLiquid.IsChecked = current == GlassMode.LiquidPreset;
        if (MenuGlassFrosted is not null) MenuGlassFrosted.IsChecked = current == GlassMode.Frosted;
    }

    /// <summary>右键菜单里选择外观模式（MenuItem.Tag 为 GlassMode 的取值）。</summary>
    private void MenuGlassMode_Click(object sender, RoutedEventArgs e)
    {
        var mode = GlassMode.Normalize((sender as FrameworkElement)?.Tag as string);
        _settings.Update(s => s.LiquidGlassMode = mode);
        RefreshLiquidGlass();
        Card_ContextMenuOpening(sender, null!);
        e.Handled = true;
    }

    // 材质由 GlassMaterials 统一生成：灵动岛与右键菜单共用同一份设置，表面取值不同。
}
