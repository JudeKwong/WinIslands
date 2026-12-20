using System;
using WinIslands.Glass;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>液态玻璃要铺在哪种表面上。同一份设置，两种表面取值不同。</summary>
internal enum GlassSurfaceKind
{
    /// <summary>灵动岛卡片：几乎全透，靠边沿折射与色散出效果。</summary>
    Island,

    /// <summary>右键菜单：小面积文字表面，背景必须压住，文字才读得清。</summary>
    Menu,

    /// <summary>设置窗口：大面积、成段文字与控件，比菜单更实、更糊，只露出边沿的玻璃质感。</summary>
    Settings,
}

/// <summary>
/// 把设置里的外观模式翻译成一份材质。灵动岛与右键菜单共用这里，
/// 保证「设置窗口选的模式」在两个地方是同一套语义。
///
/// 菜单比卡片实：卡片上没有成段的文字，透明到 0.97 也没关系；
/// 菜单是一列菜单项，背后是任意壁纸，必须先糊掉、再压上足够比例的染色。
/// </summary>
internal static class GlassMaterials
{
    /// <summary>菜单玻璃的透明度上限（越小越实）。再透下去，浅色壁纸上的文字对比度就不够了。</summary>
    internal const double MenuMaxTransparency = 0.62;

    /// <summary>菜单玻璃的模糊下限。小于它时壁纸细节会透到字后面，读起来发花。</summary>
    internal const double MenuMinBlur = 0.70;

    /// <summary>菜单折射与边沿的上限：菜单很小，大数值会翻折出重复纹理。</summary>
    internal const double MenuMaxRefraction = 22;
    internal const double MenuMaxEdge = 18;
    internal const double MenuMaxDispersion = 0.20;

    /// <summary>
    /// 设置窗口的透明度上限。整窗都是文字与控件，透明到 0.62 时浅色壁纸会把正文冲淡，
    /// 这里再压一档，只保留边沿的折射与高光。
    /// </summary>
    internal const double SettingsMaxTransparency = 0.30;

    /// <summary>设置窗口的模糊下限：背景必须是糊的，否则滚动时字后面全是壁纸细节。</summary>
    internal const double SettingsMinBlur = 0.85;

    internal const double SettingsMaxRefraction = 26;
    internal const double SettingsMaxEdge = 22;
    internal const double SettingsMaxDispersion = 0.15;

    internal static GlassMaterial Build(AppSettings settings, GlassSurfaceKind surface, uint? menuTint = null)
    {
        var mode = GlassMode.Normalize(settings.LiquidGlassMode);
        var material = GlassMaterial.ForPreset(mode);

        if (settings.LiquidGlassUseCustomParameters)
        {
            material.Transparency = settings.LiquidGlassTransparency;
            material.Blur = settings.LiquidGlassBlur;
            material.Refraction = settings.LiquidGlassRefraction;
            material.Edge = settings.LiquidGlassEdge;
            material.Dispersion = settings.LiquidGlassDispersion;
            material.Highlight = settings.LiquidGlassHighlight;
            material.Shadow = settings.LiquidGlassShadow;
            material.Tint = ParseTint(settings.LiquidGlassTint, material.Tint);
        }

        if (surface == GlassSurfaceKind.Menu)
        {
            // 染色跟随菜单主题色：深色主题用深底、浅色主题用浅底，
            // 否则 62% 的白色染色会把深色菜单冲成一张白纸。
            if (menuTint is uint tint) material.Tint = tint;

            material.Transparency = Math.Min(material.Transparency, MenuMaxTransparency);
            material.Blur = Math.Max(material.Blur, MenuMinBlur);
            material.Refraction = Math.Min(material.Refraction, MenuMaxRefraction);
            material.Edge = Math.Min(material.Edge, MenuMaxEdge);
            material.Dispersion = Math.Min(material.Dispersion, MenuMaxDispersion);
            material.Highlight = Math.Min(material.Highlight, 1.0);
        }
        else if (surface == GlassSurfaceKind.Settings)
        {
            if (menuTint is uint tint) material.Tint = tint;

            material.Transparency = Math.Min(material.Transparency, SettingsMaxTransparency);
            material.Blur = Math.Max(material.Blur, SettingsMinBlur);
            material.Refraction = Math.Min(material.Refraction, SettingsMaxRefraction);
            material.Edge = Math.Min(material.Edge, SettingsMaxEdge);
            material.Dispersion = Math.Min(material.Dispersion, SettingsMaxDispersion);
            material.Highlight = Math.Min(material.Highlight, 1.0);
        }

        // 卡片与菜单都没有留投影空间：Shape 离图层边缘的距离是 0，
        // 这时 Shadow > 0 只会在四周压出一圈黑边。
        material.Shadow = 0;
        material.Normalize();
        return material;
    }

    /// <summary>把 <c>#RRGGBB</c> 解析成玻璃的染色值；非法输入回落到 <paramref name="fallback"/>。</summary>
    internal static uint ParseTint(string? hex, uint fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var h = hex.Trim().TrimStart('#');
        if (h.Length != 6) return fallback;
        try
        {
            return (uint)(Convert.ToInt32(h, 16) & 0xFFFFFF);
        }
        catch
        {
            return fallback;
        }
    }
}
