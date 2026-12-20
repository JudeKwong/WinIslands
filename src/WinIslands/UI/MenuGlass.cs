using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WinIslands.Glass;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 右键菜单的液态玻璃。菜单住在独立的 Popup 窗口里，做法与灵动岛卡片同一套：
/// 先把这个 Popup 排除出屏幕捕获，图层才抓得到它背后的桌面去做折射。
///
/// 菜单是文字表面，所以比卡片实：材质走 <see cref="GlassSurfaceKind.Menu"/>（透明度 ≤ 0.62、
/// 模糊 ≥ 0.70），再叠一层 30% 的主题底色，保证任意壁纸上文字都够对比度。
///
/// 拿不到「排除出捕获」的权限（Win10 2004 以下、远程会话等）或图层抓屏失败时，
/// 菜单整体退回原来的不透明外观——宁可没有玻璃，也不能让文字飘在桌面细节上。
/// </summary>
internal sealed class MenuGlass : IDisposable
{
    /// <summary>与 MenuStyle.xaml 里 Border 的圆角一致。</summary>
    private const double CornerRadius = 13;

    /// <summary>主题色覆盖层的不透明度：0x4D ≈ 30%。</summary>
    private const byte VeilAlpha = 0x4D;

    /// <summary>抓屏失败是异步发生的，打开后等一小会儿再检查一次。</summary>
    private static readonly TimeSpan FailureCheckDelay = TimeSpan.FromMilliseconds(500);

    private readonly ContextMenu _menu;
    private readonly Func<uint, GlassMaterial?> _materialFactory;
    private readonly DispatcherTimer _failureTimer;

    private LiquidGlassLayer? _layer;
    private Border? _frame;
    private Effect? _frameEffect;
    private Brush? _opaqueBackground;
    private IntPtr _popupHandle;
    private bool _excluded;
    private bool _glassApplied;
    private bool _disposed;

    /// <param name="menu">要接管外观的菜单。</param>
    /// <param name="materialFactory">
    /// 按主题色（0xRRGGBB）生成材质；返回 <c>null</c> 表示当前模式关闭玻璃，菜单保持原样。
    /// 每次打开菜单都会调用一次，所以设置里改了模式或参数，下一次打开就生效。
    /// </param>
    internal MenuGlass(ContextMenu menu, Func<uint, GlassMaterial?> materialFactory)
    {
        _menu = menu ?? throw new ArgumentNullException(nameof(menu));
        _materialFactory = materialFactory ?? throw new ArgumentNullException(nameof(materialFactory));

        _failureTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = FailureCheckDelay };
        _failureTimer.Tick += (_, _) => VerifyLayers();

        _menu.Opened += OnOpened;
        _menu.Closed += OnClosed;
    }

    /// <summary>当前这次打开是否真的画上了玻璃（供诊断与测试）。</summary>
    internal bool IsGlassApplied => _glassApplied;

    private void OnOpened(object? sender, RoutedEventArgs e)
    {
        if (_disposed) return;
        // Popup 的 HwndSource 在 Opened 之后才稳定，等模板与窗口都布局完再启用。
        _menu.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => TryEnable()));
    }

    /// <summary>尝试给当前这次打开画上玻璃。返回是否真的启用（供诊断与测试）。</summary>
    internal bool TryEnable()
    {
        if (_disposed || !_menu.IsOpen) return false;

        // 重复打开时先把上一次的状态收干净，避免半透明底色残留。
        RestoreVisuals();

        FindTemplateParts();
        if (_layer is null)
        {
            AppLogger.Warn("MenuGlass: 菜单模板里找不到玻璃图层，保持不透明外观");
            return false;
        }

        // 主题色：菜单的 Background 就是当前主题的不透明底色，染色跟着它走。
        if (_menu.Background is SolidColorBrush opaque) _opaqueBackground = opaque;
        var tint = ThemeTint();

        var material = _materialFactory(tint);
        if (material is null) return false; // 外观模式为「关闭」

        var hwnd = PopupHandle();
        if (hwnd == IntPtr.Zero)
        {
            AppLogger.Warn("MenuGlass: 找不到菜单的 Popup 窗口，保持不透明外观");
            return false;
        }
        if (IsOwnedBySameWindow(hwnd))
        {
            // 极少数情况下取到的是宿主窗口句柄：排除它会把灵动岛的玻璃一起废掉。
            AppLogger.Warn("MenuGlass: 菜单没有独立窗口句柄，保持不透明外观");
            return false;
        }
        if (!DesktopBackdropCapture.ExcludeFromCapture(hwnd, true))
        {
            AppLogger.Warn("MenuGlass: 菜单窗口无法排除出屏幕捕获，保持不透明外观");
            return false;
        }

        _popupHandle = hwnd;
        _excluded = true;

        _layer.ResetFailure();
        _layer.CornerRadius = CornerRadius;
        _layer.Material = material;
        _layer.IsActive = true;

        ApplyGlassSurface();
        _glassApplied = true;
        _failureTimer.Start();
        return true;
    }

    private void OnClosed(object? sender, RoutedEventArgs e) => RestoreVisuals();

    private void FindTemplateParts()
    {
        _menu.ApplyTemplate();
        var template = _menu.Template;
        if (template is null)
        {
            _layer = null;
            _frame = null;
            return;
        }

        // 每次都重新取：模板可能在主题切换后重建，缓存旧实例会画到已经脱离的图层上。
        _layer = template.FindName("MenuGlassSurface", _menu) as LiquidGlassLayer;
        _frame = template.FindName("MenuFrame", _menu) as Border;
    }

    private IntPtr PopupHandle()
    {
        // ContextMenu 的视觉树根就在 Popup 自己的 HwndSource 里。
        return PresentationSource.FromVisual(_menu) is HwndSource source ? source.Handle : IntPtr.Zero;
    }

    private bool IsOwnedBySameWindow(IntPtr hwnd)
    {
        var owner = Window.GetWindow(_menu);
        if (owner is null) return false;
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        return ownerHandle != IntPtr.Zero && ownerHandle == hwnd;
    }

    private uint ThemeTint()
    {
        var brush = _menu.Background as SolidColorBrush ?? _opaqueBackground as SolidColorBrush;
        var color = brush?.Color ?? Color.FromRgb(0x1C, 0x1C, 0x22);
        return (uint)((color.R << 16) | (color.G << 8) | color.B);
    }

    /// <summary>
    /// 玻璃已经是最底层的位图，主题底色改成 30% 的半透明覆盖层：既让玻璃透出来，
    /// 又给文字压住背景。同时摘掉模板里的投影效果——分层窗口上叠 Effect 很贵，而且这里会被裁掉。
    /// </summary>
    private void ApplyGlassSurface()
    {
        if (_opaqueBackground is SolidColorBrush opaque && opaque.Color.A == 0xFF)
        {
            var c = opaque.Color;
            var veil = new SolidColorBrush(Color.FromArgb(VeilAlpha, c.R, c.G, c.B));
            veil.Freeze();
            _menu.Background = veil;
        }

        if (_frame is not null)
        {
            _frameEffect = _frame.Effect;
            _frame.Effect = null;
        }
    }

    /// <summary>关掉玻璃、还原底色与投影、把窗口重新放回屏幕捕获。</summary>
    private void RestoreVisuals()
    {
        _failureTimer.Stop();

        if (_layer is not null) _layer.IsActive = false;

        if (_excluded)
        {
            DesktopBackdropCapture.ExcludeFromCapture(_popupHandle, false);
            _excluded = false;
            _popupHandle = IntPtr.Zero;
        }

        if (!_glassApplied) return;

        if (_opaqueBackground is not null) _menu.Background = _opaqueBackground;
        if (_frame is not null && _frameEffect is not null) _frame.Effect = _frameEffect;
        _frameEffect = null;
        _glassApplied = false;
    }

    private void VerifyLayers()
    {
        _failureTimer.Stop();
        if (_disposed || !_menu.IsOpen || _layer is null) return;
        if (!_layer.HasFailed) return;

        AppLogger.Warn("MenuGlass: 抓屏或合成失败，右键菜单回退到不透明外观");
        RestoreVisuals();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _menu.Opened -= OnOpened;
        _menu.Closed -= OnClosed;
        _failureTimer.Stop();
        RestoreVisuals();
    }
}
