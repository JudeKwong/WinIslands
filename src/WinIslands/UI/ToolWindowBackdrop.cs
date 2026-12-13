using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 工具窗口（插件、市场、引导、迷你播放器等）的统一毛玻璃底板。
///
/// 模糊由系统合成器完成：Windows 11 使用 DWM 亚克力（DWMSBT_TRANSIENTWINDOW），
/// Windows 10 回退到 SetWindowCompositionAttribute 的模糊-behind。窗口本身保持
/// 普通、硬件合成的 HWND，不使用分层窗口、不抓屏、不做折射，所以：
///  * 第一帧之前先铺不透明中性底色，确认模糊生效后才清空，不会闪出系统壁纸；
///  * 模糊跟随真实桌面和下层窗口实时更新，没有壁纸快照与真实背景不一致的问题；
///  * 合成成本交给 DWM，窗口拖动和滚动时不会重复跑像素着色器。
///
/// 设置窗口不使用毛玻璃，改为 <see cref="ApplySolid"/> 提供的不透明纯色底板。
/// 灵动岛不使用这条路径，保持纯黑外观。
/// </summary>
internal static class ToolWindowBackdrop
{
    private const int CornerRadiusDip = 24;

    /// <summary>
    /// 在 InitializeComponent() 之后、窗口显示之前调用。
    /// </summary>
    internal static bool Apply(
        Window window,
        FrostedGlassLayer? glass,
        Border? root,
        bool dark)
        => Configure(window, glass, root, dark, useSystemBackdrop: true);

    /// <summary>
    /// 不透明纯色底板：不启用 DWM 亚克力/模糊，也不让 WPF 合成背景透明。
    /// 用于要求完全纯色、无玻璃质感的窗口（设置窗口），只保留 24 DIP 圆角、
    /// 可拖动/缩放的边框和随主题切换的不透明底色。
    /// </summary>
    internal static bool ApplySolid(Window window, Border? root, bool dark)
        => Configure(window, null, root, dark, useSystemBackdrop: false);

    private static bool Configure(
        Window window,
        FrostedGlassLayer? glass,
        Border? root,
        bool dark,
        bool useSystemBackdrop)
    {
        if (window is null)
            return false;

        try
        {
            // 普通、硬件合成的窗口：DWM 亚克力会画在客户区后面。
            window.AllowsTransparency = false;
            // 先铺不透明保护色。窗口显示前如果是完全透明的 HWND，
            // DWM 可能短暂暴露默认桌面背景，也就是之前看到的壁纸闪烁。
            window.Background = CreateFallbackBrush(dark);

            WindowChrome.SetWindowChrome(window, new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(6),
                // 纯色窗口不需要玻璃框，避免 DWM 在客户区底层再叠一层玻璃。
                GlassFrameThickness = useSystemBackdrop ? new Thickness(-1) : new Thickness(0),
                CornerRadius = new CornerRadius(CornerRadiusDip),
                UseAeroCaptionButtons = false,
            });

            if (glass is not null)
            {
                glass.Visibility = Visibility.Visible;
                glass.CornerRadius = new CornerRadius(CornerRadiusDip);
                glass.IsDark = dark;
            }

            if (root is not null)
            {
                root.Margin = new Thickness(0);
                root.CornerRadius = new CornerRadius(CornerRadiusDip);
                root.Effect = null;
                ApplyRoundedClip(root);
            }

            window.SourceInitialized += (_, _) =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(window).Handle;
                    WindowEffects.ApplyDarkMode(hwnd, dark);

                    var acrylic = false;
                    if (useSystemBackdrop)
                    {
                        acrylic = WindowEffects.TryEnableSystemBackdrop(window);
                        if (!acrylic)
                        {
                            acrylic = WindowEffects.ApplyAcrylic(
                                hwnd,
                                dark ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF2, 0xF2, 0xF7),
                                0.72);
                        }

                        if (acrylic)
                        {
                            // 让 WPF 的合成背景透明，DWM 的模糊才不会被黑底盖住。
                            var source = HwndSource.FromHwnd(hwnd);
                            if (source?.CompositionTarget is not null)
                                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                            window.Background = Brushes.Transparent;
                        }
                        else
                        {
                            // 系统不支持亚克力时保持不透明主题色，绝不回退到壁纸纹理。
                            window.Background = CreateFallbackBrush(dark);
                        }
                    }
                    else
                    {
                        // 纯色窗口全程保持不透明，避免任何模糊/壁纸透出。
                        window.Background = CreateFallbackBrush(dark);
                    }

                    // 与自绘圆角区域对齐：关闭 DWM 默认的描边和 8px 圆角弧线，
                    // 窗口区域保持 24 DIP，避免两套轮廓叠在一起出现光晕。
                    WindowEffects.SuppressDwmBorder(hwnd);
                    WindowEffects.SuppressDwmRounding(hwnd);
                    ApplyRegion(window);
                    window.SizeChanged += (_, _) => ApplyRegion(window);
                    window.StateChanged += (_, _) => ApplyRegion(window);

                    AppLogger.Info(useSystemBackdrop
                        ? $"Tool backdrop: {window.GetType().Name} acrylic={acrylic} radius={CornerRadiusDip}"
                        : $"Solid backdrop: {window.GetType().Name} radius={CornerRadiusDip}");
                }
                catch (Exception ex)
                {
                    window.Background = CreateFallbackBrush(dark);
                    AppLogger.Warn($"Backdrop initialization failed for {window.GetType().Name}: {ex.Message}");
                }
            };

            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Backdrop setup failed for {window.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void ApplyRoundedClip(FrameworkElement root)
    {
        void Update()
        {
            var w = root.ActualWidth;
            var h = root.ActualHeight;
            if (w <= 0 || h <= 0)
            {
                root.Clip = null;
                return;
            }

            var clip = new RectangleGeometry(new Rect(0, 0, w, h), CornerRadiusDip, CornerRadiusDip);
            clip.Freeze();
            root.Clip = clip;
        }

        root.SizeChanged += (_, _) => Update();
        Update();
    }

    private static void ApplyRegion(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            if (window.WindowState == WindowState.Maximized ||
                window.ActualWidth < 8 || window.ActualHeight < 8)
            {
                WindowEffects.ClearWindowRegion(hwnd);
                return;
            }

            var dpi = VisualTreeHelper.GetDpi(window);
            var width = (int)Math.Round(window.ActualWidth * dpi.DpiScaleX);
            var height = (int)Math.Round(window.ActualHeight * dpi.DpiScaleY);
            var radius = (int)Math.Round(CornerRadiusDip * Math.Max(dpi.DpiScaleX, dpi.DpiScaleY));
            WindowEffects.SetRoundedRegion(hwnd, 0, 0, width, height, radius);
        }
        catch
        {
            // 下一次尺寸变化会重试；区域缺失只是外观问题。
        }
    }

    private static SolidColorBrush CreateFallbackBrush(bool dark)
    {
        var brush = new SolidColorBrush(dark
            ? Color.FromRgb(0x1C, 0x1C, 0x1E)
            : Color.FromRgb(0xF2, 0xF2, 0xF7));
        brush.Freeze();
        return brush;
    }
}
