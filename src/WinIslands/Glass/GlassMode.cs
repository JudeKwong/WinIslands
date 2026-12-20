using System;
using System.Linq;

namespace WinIslands.Glass;

/// <summary>
/// 液态玻璃的外观模式：设置窗口的单选组与灵动岛右键菜单共用同一套取值，
/// 存进 <c>AppSettings.LiquidGlassMode</c>。逐项数值不再是模式，而是
/// <c>AppSettings.LiquidGlassUseCustomParameters</c> 打开后覆盖预设的一层参数。
/// </summary>
public static class GlassMode
{
    /// <summary>关闭：使用改动前的不透明胶囊外观。</summary>
    public const string Off = "Off";
    /// <summary>通透（Atrium 的 liquid 预设）。</summary>
    public const string LiquidPreset = "Liquid";
    /// <summary>磨砂。</summary>
    public const string Frosted = "Frosted";

    /// <summary>所有合法取值，顺序即界面上的显示顺序。</summary>
    public static readonly string[] All = { Off, LiquidPreset, Frosted };

    /// <summary>未知或空值一律回落到通透（旧版本的 "Custom" 也回落到通透）。</summary>
    public static string Normalize(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return LiquidPreset;
        var trimmed = mode.Trim();
        return All.FirstOrDefault(m => string.Equals(m, trimmed, StringComparison.OrdinalIgnoreCase)) ?? LiquidPreset;
    }

    /// <summary>该模式是否需要绘制玻璃。</summary>
    public static bool IsEnabled(string? mode) => !string.Equals(Normalize(mode), Off, StringComparison.OrdinalIgnoreCase);
}