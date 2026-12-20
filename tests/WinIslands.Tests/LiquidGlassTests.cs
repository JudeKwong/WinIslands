using System;
using WinIslands.Glass;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// 液态玻璃（移植自 Atrium Desktop）的回归测试：参数映射、连续圆角，以及一次真实合成后的
/// 形状与折射特征。跑在 CPU 上，不需要 GPU 或屏幕抓取。
/// </summary>
public class LiquidGlassTests
{
    // ── 参数映射（对应 Atrium GlassSpec.For / bar.cpp ParamsFor）──

    [Fact]
    public void LiquidPreset_MatchesAtriumDefaults()
    {
        var liquid = GlassMaterial.Liquid();
        Assert.Equal(0.97, liquid.Transparency, 6);
        Assert.Equal(0.10, liquid.Blur, 6);
        Assert.Equal(30, liquid.Refraction, 6);
        Assert.Equal(24, liquid.Edge, 6);
        Assert.Equal(0.30, liquid.Dispersion, 6);
        Assert.Equal(0.80, liquid.Highlight, 6);
        Assert.Equal(0xFFFFFFu, liquid.Tint);
    }

    [Theory]
    [InlineData("Liquid")]
    [InlineData("liquid")]
    [InlineData("")]
    [InlineData("unknown")]
    public void ForPreset_FallsBackToLiquid(string preset)
    {
        Assert.Equal("Liquid", GlassMaterial.ForPreset(preset).Preset);
    }

    [Fact]
    public void ForPreset_FrostedIsOptIn()
    {
        var frosted = GlassMaterial.ForPreset("Frosted");
        Assert.Equal("Frosted", frosted.Preset);
        Assert.True(frosted.Blur > GlassMaterial.Liquid().Blur);
        Assert.True(frosted.Refraction < GlassMaterial.Liquid().Refraction);
    }

    [Fact]
    public void Spec_MapsBlurToMipAndMix()
    {
        var material = new GlassMaterial { Blur = 0.5, Transparency = 0.95 };
        var spec = GlassSpec.For(material, pixelsPerDip: 1.0, cornerRadiusDip: 28, insetDip: 0);

        Assert.Equal(1.0 + 4.5 * 0.5, spec.BlurLod, 4);   // + log2(1) = 0
        Assert.Equal(1.0, spec.BlurMix, 4);               // min(1, 4 * blur)
        Assert.Equal(0.05, spec.TintMix, 4);              // 1 - transparency
        Assert.Equal(28.0, spec.Radius, 4);
        Assert.Equal(0.0, spec.Inset, 4);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Spec_ScalesWithDpiAndShiftsBlurLod(double scale)
    {
        var material = GlassMaterial.Liquid();
        var spec = GlassSpec.For(material, scale, cornerRadiusDip: 28, insetDip: 0);

        Assert.Equal(28 * scale, spec.Radius, 3);
        Assert.Equal(24 * scale, spec.Edge, 3);
        Assert.Equal(30 * scale, spec.Refract, 3);
        Assert.Equal(1.0 + 4.5 * 0.1 + Math.Log2(scale), spec.BlurLod, 3);
    }

    [Fact]
    public void Material_NormalizeClampsEveryField()
    {
        var bad = new GlassMaterial
        {
            Transparency = 5, Blur = -3, Refraction = 999, Edge = 0,
            Dispersion = 9, Highlight = -1, Shadow = 7, Tint = 0xFF123456,
        };
        bad.Normalize();

        Assert.Equal(1.0, bad.Transparency, 6);
        Assert.Equal(0.0, bad.Blur, 6);
        Assert.Equal(80.0, bad.Refraction, 6);
        Assert.Equal(1.0, bad.Edge, 6);
        Assert.Equal(1.0, bad.Dispersion, 6);
        Assert.Equal(0.0, bad.Highlight, 6);
        Assert.Equal(1.0, bad.Shadow, 6);
        Assert.Equal(0x123456u, bad.Tint); // 只保留 RGB
    }

    // ── 连续圆角 ──

    [Fact]
    public void CornerProfile_CircleHasConstantCurvature()
    {
        var circle = CornerProfile.For(80, 80, 40);
        Assert.Equal(0f, circle.A, 5);
        Assert.Equal(40f, circle.Reach, 5); // 半径 * 1.6 被半边长限制
    }

    [Fact]
    public void CornerProfile_CoverageIsInsideTheShape()
    {
        var profile = CornerProfile.For(360, 72, 28);
        Assert.True(profile.Coverage(180, 36, 360, 72) > 0.99f);  // 正中
        Assert.True(profile.Coverage(0.5f, 0.5f, 360, 72) < 0.01f); // 最容易漏的角
    }

    // ── 一次完整合成 ──

    private const int Width = 200;
    private const int Height = 72;

    private static GlassBackdrop MakeBackdrop()
    {
        var bg = new GlassBackdrop();
        bg.EnsureSize(Width, Height);
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int o = (y * Width + x) * 4;
                // 左右镜像的明暗条纹：折射对称，且位移能在数值上看出来
                int mx = Math.Min(x, Width - 1 - x);
                byte v = (byte)((mx / 6 % 2 == 0) ? 30 : 220);
                bg.Base[o] = v; bg.Base[o + 1] = v; bg.Base[o + 2] = v; bg.Base[o + 3] = 255;
            }
        }
        bg.BuildMips();
        return bg;
    }

    private static byte[] Render(GlassMaterial material, GlassBackdrop bg, out GlassSpec spec)
    {
        spec = GlassSpec.For(material, 1.0, Height / 2.0, insetDip: 0);
        var pixels = new byte[Width * Height * 4];
        GlassCompositor.DrawOverlay(bg, pixels, 0, 0, Width, Height, spec);
        return pixels;
    }

    private static int AlphaAt(byte[] pixels, int x, int y) => pixels[((y * Width) + x) * 4 + 3];

    [Fact]
    public void Render_IsTransparentAtCornersAndOpaqueInTheMiddle()
    {
        var bg = MakeBackdrop();
        var pixels = Render(GlassMaterial.Liquid(), bg, out _);

        Assert.Equal(0, AlphaAt(pixels, 1, 1));
        Assert.Equal(0, AlphaAt(pixels, Width - 2, 1));
        Assert.Equal(0, AlphaAt(pixels, 1, Height - 2));
        Assert.Equal(255, AlphaAt(pixels, Width / 2, Height / 2));
    }

    [Fact]
    public void Render_ShapeIsLeftRightSymmetric()
    {
        var bg = MakeBackdrop();
        var pixels = Render(GlassMaterial.Liquid(), bg, out _);

        // 形状（覆盖率）必须严格对称；颜色不在此列：mip 链在奇数尺寸上做 2x2 盒式滤波，
        // 最后一级会把最右侧的一列折回去，这是从 Atrium 原样带来的性质，不是形状问题。
        int maxDiff = 0;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width / 2; x++)
                maxDiff = Math.Max(maxDiff, Math.Abs(AlphaAt(pixels, x, y) - AlphaAt(pixels, Width - 1 - x, y)));

        Assert.True(maxDiff <= 2, $"左右不对称：{maxDiff}");
    }

    [Fact]
    public void Render_RefractsNearTheRimButNotAtTheCentre()
    {
        var bg = MakeBackdrop();
        var pixels = Render(GlassMaterial.Liquid(), bg, out var spec);

        double Delta(int x, int y)
        {
            int o = (y * Width + x) * 4;
            double sum = 0;
            for (int c = 0; c < 3; c++) sum += Math.Abs(pixels[o + c] - bg.Base[o + c]);
            return sum / 3;
        }

        double rim = Delta(3, Height / 2);
        double centre = Delta(Width / 2, Height / 2);

        // 边沿把背后的明暗条纹折射进来，中心只受提亮/染色影响，差一个数量级。
        Assert.True(rim > 40, $"边沿几乎没有折射：{rim:F1}");
        Assert.True(rim > centre * 2, $"边沿 {rim:F1} 与中心 {centre:F1} 区别不明显");
        Assert.Equal(0f, spec.Inset, 4);
    }

    [Fact]
    public void Render_KeepsWholeShapeOpaqueForEveryPreset()
    {
        foreach (var material in new[] { GlassMaterial.Liquid(), GlassMaterial.Frosted() })
        {
            var bg = MakeBackdrop();
            var pixels = Render(material, bg, out _);

            int transparentInside = 0;
            for (int y = Height / 2 - 4; y <= Height / 2 + 4; y++)
                for (int x = 6; x < Width - 6; x++)
                    if (AlphaAt(pixels, x, y) < 250) transparentInside++;

            Assert.True(transparentInside == 0, $"{material.Preset} 内部出现透明像素：{transparentInside}");
        }
    }

    // ── 外观模式（设置窗口单选组与右键菜单共用） ──

    [Fact]
    public void GlassMode_OffDisablesEverythingElseEnables()
    {
        Assert.False(GlassMode.IsEnabled(GlassMode.Off));
        Assert.False(GlassMode.IsEnabled("off"));       // 大小写不敏感
        Assert.True(GlassMode.IsEnabled(GlassMode.LiquidPreset));
        Assert.True(GlassMode.IsEnabled(GlassMode.Frosted));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bogus")]
    public void GlassMode_NormalizeFallsBackToLiquid(string? raw)
        => Assert.Equal(GlassMode.LiquidPreset, GlassMode.Normalize(raw));

    [Theory]
    [InlineData("Off", "Off")]
    [InlineData("off", "Off")]
    [InlineData(" FROSTED ", "Frosted")]
    [InlineData("custom", "Liquid")]
    public void GlassMode_NormalizeKeepsKnownValues(string raw, string expected)
        => Assert.Equal(expected, GlassMode.Normalize(raw));

    [Fact]
    public void GlassMode_AllCoversEveryUiChoiceExactlyOnce()
    {
        Assert.Equal(3, GlassMode.All.Length);
        Assert.Equal(new[] { "Off", "Liquid", "Frosted" }, GlassMode.All);
    }

    [Fact]
    public void AppSettings_DefaultModeIsLiquidGlass()
    {
        var settings = new WinIslands.Services.AppSettings();
        Assert.Equal(GlassMode.LiquidPreset, GlassMode.Normalize(settings.LiquidGlassMode));
        Assert.True(GlassMode.IsEnabled(settings.LiquidGlassMode));
    }
}