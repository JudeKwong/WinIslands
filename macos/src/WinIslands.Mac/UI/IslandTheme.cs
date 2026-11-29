using System;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using WinIslands.Services;

namespace WinIslands.Mac.UI;

/// <summary>
/// 灵动岛主题解析：把 AppSettings 的皮肤预设 / 自定义色调 / 强调色换算成
/// Avalonia 画刷与圆角。与 Windows <c>ThemeService</c> 使用同一套皮肤色板，
/// 但 macOS 岛体保持深色玻璃质感（浅色系统主题下也不反色，避免白字不可读）。
/// </summary>
public static class IslandTheme
{
    private static readonly (string Key, string Accent, string TintDark)[] Skins =
    {
        ("Ocean",    "#5B8DEF", "#0A1B33"),
        ("Forest",   "#00B894", "#0A2118"),
        ("Sunset",   "#E17055", "#2A120E"),
        ("Neon",     "#E84393", "#2A0A1E"),
        ("Mono",     "#8A8A93", "#15151A"),
        ("Grape",    "#A29BFE", "#16102E"),
        ("Sky",      "#38BDF8", "#0A1E2E"),
        ("Rose",     "#FB7185", "#2E0F16"),
        ("Amber",    "#F59E0B", "#2A1D08"),
        ("Lime",     "#84CC16", "#1C260A"),
        ("Teal",     "#14B8A6", "#0A2422"),
        ("Lavender", "#C4B5FD", "#1E1830"),
        ("Crimson",  "#DC2626", "#281010"),
        ("Midnight", "#6366F1", "#101028"),
        ("Coffee",   "#B08968", "#221812"),
        ("Sakura",   "#F9A8D4", "#2A1422"),
        ("Aurora",   "#34D399", "#0A2518"),
    };

    private static readonly Color DefaultTint = Color.Parse("#141417");
    private static readonly Color DefaultAccent = Color.Parse("#6C5CE7");

    /// <summary>解析当前皮肤：返回岛体底色与强调色。</summary>
    public static (Color Tint, Color Accent) Resolve(AppSettings settings)
    {
        var tint = DefaultTint;
        var accent = ParseColor(settings.AccentColor, DefaultAccent);
        var preset = settings.ThemePreset?.Trim() ?? "";

        var skin = Skins.FirstOrDefault(s => string.Equals(s.Key, preset, StringComparison.OrdinalIgnoreCase));
        if (skin != default)
        {
            tint = ParseColor(skin.TintDark, tint);
            accent = ParseColor(skin.Accent, accent);
        }
        else if (string.Equals(preset, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            tint = ParseColor(settings.ThemeTint, tint);
        }
        else if (string.Equals(preset, "Daozai", StringComparison.OrdinalIgnoreCase))
        {
            tint = Color.Parse("#161618");
            accent = Color.Parse("#7955B8");
        }

        return (tint, accent);
    }

    /// <summary>岛体底色画刷（保留玻璃感透明度）。</summary>
    public static IBrush BackgroundBrush(AppSettings settings)
    {
        var (tint, _) = Resolve(settings);
        var alpha = (byte)Math.Clamp(settings.Opacity * 255, 120, 255);
        return new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
    }

    public static IBrush AccentBrush(AppSettings settings)
    {
        var (_, accent) = Resolve(settings);
        return new SolidColorBrush(accent);
    }

    /// <summary>圆角：设置范围 16~40，岛体实际限制在 12~32 之间保证胶囊比例。</summary>
    public static CornerRadius Radius(AppSettings settings)
        => new(Math.Clamp(settings.CornerRadius, 12, 32));

    private static Color ParseColor(string? hex, Color fallback)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            var h = hex.Trim();
            if (!h.StartsWith("#")) h = "#" + h;
            return Color.Parse(h);
        }
        catch
        {
            return fallback;
        }
    }
}
