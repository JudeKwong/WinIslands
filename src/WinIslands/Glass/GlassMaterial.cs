using System;
using System.Numerics;

namespace WinIslands.Glass;

/// <summary>
/// 一份液态玻璃材质：数值与 Atrium Desktop 的 Material（native/core/settings.h）一一对应。
///
/// 移植来源：wynter-yaxley/atrium-desktop（MIT），
/// native/core/settings.h 的 Material 结构与 native/core/bar.cpp 的 ParamsFor()。
/// 参数含义：
///   Transparency  0 = 全染色、1 = 全透明（越大越通透）
///   Blur          0 = 清晰背景、1 = 完全磨砂
///   Refraction    玻璃边缘最大采样位移（DIP）
///   Edge          发生折射的边沿宽度（DIP）
///   Dispersion    三条彩色通道位移的相对差（色散）
///   Highlight     边缘高光强度
///   Shadow        投影强度
///   Tint          染色（0xRRGGBB）
/// </summary>
public sealed class GlassMaterial
{
    public string Preset { get; set; } = "Liquid";
    public double Transparency { get; set; } = 0.95;
    public double Blur { get; set; } = 0.50;
    public double Refraction { get; set; } = 30;
    public double Edge { get; set; } = 24;
    public double Dispersion { get; set; } = 0.30;
    public double Highlight { get; set; } = 0.80;
    public double Shadow { get; set; } = 0.30;
    public uint Tint { get; set; } = 0xFFFFFF;

    /// <summary>Atrium 的 liquid 预设（几乎全透的中心、宽边沿强透镜、可见色散）。</summary>
    public static GlassMaterial Liquid() => new()
    {
        Preset = "Liquid",
        Transparency = 0.97,
        Blur = 0.10,
        Refraction = 30,
        Edge = 24,
        Dispersion = 0.30,
        Highlight = 0.80,
        Shadow = 0.30,
        Tint = 0xFFFFFF,
    };

    /// <summary>
    /// 磨砂预设。Atrium 的 frosted 数值只写在它的设置界面里，这里按同一套参数的量纲给出
    /// 一组保守取值（更实的底色、几乎不折边、弱色散），并非逐字复制。
    /// </summary>
    public static GlassMaterial Frosted() => new()
    {
        Preset = "Frosted",
        Transparency = 0.72,
        Blur = 1.00,
        Refraction = 8,
        Edge = 10,
        Dispersion = 0.10,
        Highlight = 0.55,
        Shadow = 0.28,
        Tint = 0xF2F4FA,
    };

    public static GlassMaterial ForPreset(string? preset) => preset?.Trim().ToLowerInvariant() switch
    {
        "frosted" or "磨砂" => Frosted(),
        _ => Liquid(),
    };

    public GlassMaterial Clone() => new()
    {
        Preset = Preset,
        Transparency = Transparency,
        Blur = Blur,
        Refraction = Refraction,
        Edge = Edge,
        Dispersion = Dispersion,
        Highlight = Highlight,
        Shadow = Shadow,
        Tint = Tint,
    };

    /// <summary>把所有数值夹到有效范围（与 Atrium Settings::Clamp 的材质部分一致）。</summary>
    public void Normalize()
    {
        Transparency = Math.Clamp(Transparency, 0, 1);
        Blur = Math.Clamp(Blur, 0, 1);
        Refraction = Math.Clamp(Refraction, 0, 80);
        Edge = Math.Clamp(Edge, 1, 80);
        Dispersion = Math.Clamp(Dispersion, 0, 1);
        Highlight = Math.Clamp(Highlight, 0, 1.5);
        Shadow = Math.Clamp(Shadow, 0, 1);
        Tint &= 0xFFFFFF;
    }
}

/// <summary>
/// glass.hlsl 的 GlassParams 在 CPU 侧的投影，长度单位是目标位图的像素。
/// 移植来源：Atrium settings/Atrium.Settings/GlassPreview.cs 的 GlassSpec，以及其 For() 里的参数映射。
/// </summary>
public readonly record struct GlassSpec(
    float Radius,
    float Edge,
    float Refract,
    float Dispersion,
    float BlurLod,
    float BlurMix,
    float TintMix,
    Vector3 Tint,
    float Highlight,
    float Shadow,
    float Inset)
{
    /// <summary>投影留白（DIP）：玻璃形状离窗口边缘的距离，也就是投影的空间。</summary>
    public const double InsetDip = 14;

    /// <param name="material">材质参数。</param>
    /// <param name="pixelsPerDip">一个 DIP 对应多少物理像素（即屏幕缩放）。</param>
    /// <param name="cornerRadiusDip">形状圆角，DIP。</param>
    /// <param name="insetDip">
    /// 形状离图层边缘的留白（投影空间），DIP。Atrium 的面板用 14；
    /// 灵动岛把玻璃直接铺满卡片，所以传 0。
    /// </param>
    public static GlassSpec For(GlassMaterial material, double pixelsPerDip, double cornerRadiusDip, double insetDip = InsetDip)
    {
        float scale = (float)Math.Max(0.1, pixelsPerDip);
        float tr = ((material.Tint >> 16) & 0xFF) / 255f;
        float tg = ((material.Tint >> 8) & 0xFF) / 255f;
        float tb = (material.Tint & 0xFF) / 255f;

        return new GlassSpec(
            Radius: (float)cornerRadiusDip * scale,
            Edge: (float)material.Edge * scale,
            Refract: (float)material.Refraction * scale,
            Dispersion: (float)material.Dispersion,
            // 模糊档位落在 mip 链上；屏幕缩放越大，同一 DIP 的模糊就要多上 log2(scale) 级。
            BlurLod: Math.Max(0f, (float)(1.0 + 4.5 * material.Blur + Math.Log2(scale))),
            BlurMix: (float)Math.Min(1.0, material.Blur * 4.0),
            TintMix: (float)(1.0 - material.Transparency),
            Tint: new Vector3(tr, tg, tb),
            Highlight: (float)material.Highlight,
            Shadow: (float)material.Shadow,
            Inset: (float)Math.Round(insetDip * scale));
    }
}
