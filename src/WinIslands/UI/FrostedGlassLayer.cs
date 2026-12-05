using System;
using System.Windows;
using System.Windows.Media;

namespace WinIslands.UI;

/// <summary>
/// 工具窗口的毛玻璃着色层。
///
/// 真正的模糊由 DWM 负责（Windows 11 亚克力 / Windows 10 模糊-behind），
/// 这一层只负责叠一层半透明主题色、顶部柔光和 1px 内描边，让亚克力表面
/// 有可读的底色和干净的边缘。它不做屏幕抓取、不持有壁纸纹理、不使用
/// 像素着色器，因此首帧不会闪出系统壁纸，也没有额外的合成开销。
///
/// 灵动岛不使用这一层，保持纯黑外观。
/// </summary>
public sealed class FrostedGlassLayer : FrameworkElement
{
    public static readonly DependencyProperty TintBrushProperty = DependencyProperty.Register(
        nameof(TintBrush), typeof(Brush), typeof(FrostedGlassLayer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(
        nameof(IsDark), typeof(bool?), typeof(FrostedGlassLayer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(FrostedGlassLayer),
        new FrameworkPropertyMetadata(new CornerRadius(24), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IntensityProperty = DependencyProperty.Register(
        nameof(Intensity), typeof(double), typeof(FrostedGlassLayer),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender),
        static value => value is double d && d >= 0 && d <= 2);

    // 55% 的主题色覆盖量：再高会盖住亚克力的模糊层次，再低文字对比度不足。
    private const double WashAlpha = 0x8C;

    public FrostedGlassLayer()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    public Brush? TintBrush
    {
        get => (Brush?)GetValue(TintBrushProperty);
        set => SetValue(TintBrushProperty, value);
    }

    /// <summary>Null 时按系统浅色主题推断。</summary>
    public bool? IsDark
    {
        get => (bool?)GetValue(IsDarkProperty);
        set => SetValue(IsDarkProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    /// <summary>0..2。1.0 为标准毛玻璃浓度。</summary>
    public double Intensity
    {
        get => (double)GetValue(IntensityProperty);
        set => SetValue(IntensityProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        var dark = IsDark ?? ThemeHelper.IsSystemDark();
        var radius = Math.Max(0, Math.Min(
            Math.Min(CornerRadius.TopLeft, CornerRadius.TopRight),
            Math.Min(CornerRadius.BottomLeft, CornerRadius.BottomRight)));
        radius = Math.Min(radius, Math.Min(width, height) / 2);

        var scale = Math.Clamp(Intensity, 0, 2);
        var alpha = (byte)Math.Clamp(WashAlpha * scale, 0, 0xE6);
        var baseColor = ResolveTintColor(dark);
        var wash = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
        wash.Freeze();

        var bounds = new Rect(0, 0, width, height);
        dc.DrawRoundedRectangle(wash, null, bounds, radius, radius);

        // 顶部柔光：一条很淡的白色渐变，模拟磨砂表面受光后向上变亮。
        var sheenHeight = Math.Min(height * 0.42, 180);
        var sheen = new LinearGradientBrush(
            Color.FromArgb(dark ? (byte)0x12 : (byte)0x1A, 0xFF, 0xFF, 0xFF),
            Colors.Transparent,
            new Point(0.5, 0),
            new Point(0.5, 1));
        sheen.Freeze();

        var clip = new RectangleGeometry(bounds, radius, radius);
        clip.Freeze();
        dc.PushClip(clip);
        dc.DrawRectangle(sheen, null, new Rect(0, 0, width, sheenHeight));

        // 1px 内描边：给亚克力边缘一个干净收口，不再有旧版折射的光晕。
        var rim = new Pen(
            new SolidColorBrush(dark
                ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x14, 0x00, 0x00, 0x00)),
            1.0);
        rim.Freeze();
        dc.DrawRoundedRectangle(null, rim, new Rect(0.5, 0.5, width - 1, height - 1), radius, radius);
        dc.Pop();
    }

    private Color ResolveTintColor(bool dark)
    {
        if (TintBrush is SolidColorBrush solid)
            return solid.Color;
        if (TintBrush is GradientBrush gradient && gradient.GradientStops.Count > 0)
            return gradient.GradientStops[0].Color;
        return dark
            ? Color.FromRgb(0x14, 0x14, 0x1B)
            : Color.FromRgb(0xF2, 0xF4, 0xFA);
    }
}
