using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinIslands.Glass;

namespace WinIslands.UI;

/// <summary>
/// 设置窗口的液态玻璃。做法与灵动岛卡片同源：窗口是分层窗口（AllowsTransparency），
/// 先把自己排除出屏幕捕获，最底层的 <see cref="LiquidGlassLayer"/> 才抓得到它背后的桌面。
///
/// 设置窗口是整窗大小的文字表面，代价与取舍和卡片不同：
///   · 材质走 <see cref="GlassSurfaceKind.Settings"/>（透明度 ≤ 0.30、模糊 ≥ 0.85），
///     下面再叠一层 25% 的主题色，保证长段文字在任意壁纸上都够对比度；
///   · 整窗 790×720 的抓屏比卡片大一个量级，静止帧率降到 10fps（<see cref="LiquidGlassLayer.IdleFrameIntervalMs"/>）；
///   · 窗口每次打开都会新建一个图层，关闭时必须 Dispose，否则每开一次就漏一份 DIB 与 DC；
///   · 模式为「关闭」、拿不到排除权限、或抓屏失败时，整窗回到 WindowBgBrush 实色底板。
/// </summary>
public partial class SettingsWindow
{
    /// <summary>与 Root 边框的圆角一致。</summary>
    private const double GlassCornerRadius = 24;

    /// <summary>主题色覆盖层的不透明度：0x40 ≈ 25%。</summary>
    private const byte GlassVeilAlpha = 0x40;

    private const int GlassIdleFrameIntervalMs = 200;

    private bool _glassEnabled;
    private DispatcherTimer? _glassFailureTimer;

    /// <summary>在构造函数末尾（InitializeComponent 之后）调用一次。</summary>
    internal void InitializeLiquidGlass()
    {
        GlassSurface.IsActive = false;
        // 失焦时停掉抓屏（画面停在最后一帧），回到窗口再继续——设置窗口大部分时间是静止的。
        Deactivated += (_, _) => PauseGlass();
        Activated += (_, _) => ResumeGlass();

        Loaded += (_, _) =>
        {
            UpdateContentClip();
            RefreshLiquidGlass();
        };

        // 分层窗口不再有 DWM 的圆角：内容自己按 24 圆角裁一次，四角才不会漏出方形底色。
        if (Root?.Child is FrameworkElement content)
        {
            content.SizeChanged += (_, _) => UpdateContentClip();
        }

        Closed += (_, _) => ShutdownLiquidGlass();
    }

    private void UpdateContentClip()
    {
        if (Root?.Child is not FrameworkElement content) return;
        var w = content.ActualWidth;
        var h = content.ActualHeight;
        if (w <= 0 || h <= 0) return;
        // 比外框小 1：留出 Root 的 1 px 描边，避免把边框自己裁掉一半。
        content.Clip = new RectangleGeometry(
            new Rect(0, 0, w, h), GlassCornerRadius - 1, GlassCornerRadius - 1);
    }

    private void PauseGlass()
    {
        if (GlassSurface is not null) GlassSurface.IsPaused = true;
    }

    private void ResumeGlass()
    {
        if (GlassSurface is null || !_glassEnabled) return;
        GlassSurface.IsPaused = false;
        GlassSurface.ResetFailure();
        GlassSurface.IsActive = true;
    }

    /// <summary>按当前外观模式与主题应用（或关掉）整窗玻璃。</summary>
    internal void RefreshLiquidGlass()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return; // 句柄还没建好：等 Loaded

        var settings = _service.Current;
        var want = GlassMode.IsEnabled(settings.LiquidGlassMode);

        if (!want)
        {
            SetGlassEnabled(false);
            DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);
            return;
        }

        if (!DesktopBackdropCapture.ExcludeFromCapture(hwnd, true))
        {
            Services.AppLogger.Warn("LiquidGlass: 设置窗口无法排除出屏幕捕获，已回退到不透明外观");
            SetGlassEnabled(false);
            return;
        }

        GlassSurface.ResetFailure();
        GlassSurface.CornerRadius = GlassCornerRadius;
        GlassSurface.IdleFrameIntervalMs = GlassIdleFrameIntervalMs;
        GlassSurface.Material = GlassMaterials.Build(settings, GlassSurfaceKind.Settings, ThemeTint());
        GlassSurface.IsActive = true;
        SetGlassEnabled(true);
        ScheduleFailureCheck();
    }

    /// <summary>主题色：根边框的底色就是当前主题的窗口底色。</summary>
    private uint ThemeTint()
    {
        var brush = Resources["WindowBgBrush"] as SolidColorBrush;
        var color = brush?.Color ?? Color.FromRgb(0x1C, 0x1C, 0x1E);
        return (uint)((color.R << 16) | (color.G << 8) | color.B);
    }

    /// <summary>
    /// 玻璃启用时根边框换成 25% 的主题色覆盖层（玻璃负责折射与高光，覆盖层负责文字对比度）；
    /// 关闭时回到原来的实色底板。
    /// </summary>
    private void ApplyWindowSurface()
    {
        if (Resources["WindowBgBrush"] is not SolidColorBrush opaque) return;

        if (_glassEnabled)
        {
            var c = opaque.Color;
            var veil = new SolidColorBrush(Color.FromArgb(GlassVeilAlpha, c.R, c.G, c.B));
            veil.Freeze();
            Root.Background = veil;
        }
        else
        {
            Root.Background = opaque;
        }
    }

    private void SetGlassEnabled(bool enabled)
    {
        _glassEnabled = enabled;
        if (!enabled) GlassSurface.IsActive = false;
        ApplyWindowSurface();
    }

    /// <summary>抓屏失败是异步的：打开后等一会儿再确认一次，失败就整窗回退。</summary>
    private void ScheduleFailureCheck()
    {
        _glassFailureTimer ??= new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(700),
        };
        _glassFailureTimer.Tick -= OnGlassFailureCheck;
        _glassFailureTimer.Tick += OnGlassFailureCheck;
        _glassFailureTimer.Stop();
        _glassFailureTimer.Start();
    }

    private void OnGlassFailureCheck(object? sender, EventArgs e)
    {
        _glassFailureTimer?.Stop();
        if (!_glassEnabled || !IsVisible || GlassSurface is null) return;
        if (!GlassSurface.HasFailed) return;

        Services.AppLogger.Warn("LiquidGlass: 设置窗口抓屏失败，回退到不透明外观");
        SetGlassEnabled(false);
    }

    private void ShutdownLiquidGlass()
    {
        _glassFailureTimer?.Stop();
        _glassFailureTimer = null;
        SetGlassEnabled(false);
        GlassSurface?.Dispose();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);
    }
}
