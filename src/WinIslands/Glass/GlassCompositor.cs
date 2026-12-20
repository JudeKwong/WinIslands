using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace WinIslands.Glass;

/// <summary>
/// 液态玻璃的 CPU 合成器：把 Atrium 的片元着色器（native/core/render/shaders/glass.hlsl）
/// 逐像素移植到托管代码，直接产出一张预乘 BGRA 的玻璃图层，WPF 里按位图画出来即可。
///
/// 移植来源：wynter-yaxley/atrium-desktop（MIT），
///   settings/Atrium.Settings/GlassPreview.cs 的 GlassRenderer.DrawOverlay/Row（逐像素数学）
///   native/core/render/shaders/glass.hlsl（PSImpl：折射、色散、染色、高光、投影）
///
/// 与原实现的差异（都属于“去掉灵动岛用不到的分支”）：
///   - 不绘制 Dock 的上浮波峰（Wave）、标签尾巴（Tail）与多块玻璃熔化（Parts）；
///   - 只有一块形状，圆角统一，因此 sdRoundRect4/smin 的分支被省略，数学部分未改。
/// </summary>
public static class GlassCompositor
{
    // 光源方向，与 Atrium 相同：左上。
    private static readonly Vector2 Light = new(-0.6f, -0.8f);

    /// <summary>
    /// 把玻璃画进 dst（winW × winH，BGRA8，预乘 alpha，调用前需清零）。
    /// (winX, winY) 是窗口左上角在背景纹理里的位置；通常等于 Inset。
    /// </summary>
    public static void DrawOverlay(GlassBackdrop bg, byte[] dst, int winX, int winY, int winW, int winH, GlassSpec p)
    {
        if (winW <= 0 || winH <= 0 || bg.Width <= 0 || bg.Height <= 0) return;

        int y0 = Math.Max(0, -winY), y1 = Math.Min(winH, bg.Height - winY);
        if (y1 <= y0) return;

        void Row(int ly) => RowCore(bg, dst, winW, winX, winY, winW, winH, p, ly);

        if (winW * (y1 - y0) > 8192) System.Threading.Tasks.Parallel.For(y0, y1, Row);
        else for (int ly = y0; ly < y1; ly++) Row(ly);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void RowCore(GlassBackdrop bg, byte[] dst, int stride, int winX, int winY, int winW, int winH, GlassSpec p, int ly)
    {
        float w = winW, h = winH, inset = p.Inset;
        float bx = w * 0.5f - inset, by = h * 0.5f - inset;
        float r = MathF.Min(p.Radius, MathF.Min(bx, by));
        var corner = CornerProfile.For(bx * 2, by * 2, r);
        float py = ly + 0.5f, cy = py - h * 0.5f;
        float shadowK = 1f / MathF.Max(inset * 0.35f, 1f);
        float edge = MathF.Max(p.Edge, 1f);
        float blurStep = MathF.Pow(2f, p.BlurLod) * 0.75f;
        float sheenT = Sat(1 - (py - inset) / MathF.Max(2 * by, 1f));
        float sheen = p.Highlight * 0.045f * sheenT * sheenT;

        int xs = Math.Max(0, -winX), xe = Math.Min(winW, bg.Width - winX);
        // dst 就是窗口本身，所以行偏移只按窗口行号算；lx 也已经是窗口列。
        int rowBase = ly * stride;
        bool needSharp = p.BlurMix < 1f, needSoft = p.BlurMix > 0f;

        for (int lx = xs; lx < xe; lx++)
        {
            float px = lx + 0.5f, cx = px - w * 0.5f;
            float d = Sd(cx, cy, bx, by, corner);
            float ds = Sd(cx, cy - inset * 0.25f, bx, by, corner);
            float shadowA = d >= 0 ? p.Shadow * MathF.Exp(-MathF.Max(ds, 0) * shadowK) : 0;
            int di = (rowBase + lx) * 4;

            // 形状外：只有投影，预乘成黑色 + alpha。
            if (d > 1.5f)
            {
                if (shadowA > 0.002f) dst[di + 3] = To8(shadowA);
                continue;
            }

            const float Eps = 1f;
            float gx = Sd(cx + Eps, cy, bx, by, corner) - Sd(cx - Eps, cy, bx, by, corner);
            float gy = Sd(cx, cy + Eps, bx, by, corner) - Sd(cx, cy - Eps, bx, by, corner);
            float gl = MathF.Sqrt(gx * gx + gy * gy);
            float nx = 0, ny = 0;
            if (gl > 1e-5f) { nx = gx / gl; ny = gy / gl; }

            float aa = MathF.Max(MathF.Abs(nx) + MathF.Abs(ny), 1e-3f); // 解析梯度代替 fwidth(d)
            float edgeDistance = corner.Edge(MathF.Abs(cx) - bx + corner.Reach, MathF.Abs(cy) - by + corner.Reach);
            float cov = Sat(0.5f - edgeDistance / aa);
            if (cov <= 0)
            {
                if (shadowA > 0.002f) dst[di + 3] = To8(shadowA);
                continue;
            }

            // 圆形透镜截面：越靠近边沿位移越大，中心完全清晰。
            float depth = MathF.Max(-d, 0);
            float t = Sat(1 - depth / edge);
            float profile = 1 - MathF.Sqrt(Sat(1 - t * t));
            float ox = -nx * p.Refract * profile, oy = -ny * p.Refract * profile;

            float ix = px + winX, iy = py + winY; // 在背景纹理里的位置
            Vector3 sharp = default, soft = default;
            if (needSharp)
            {
                if (ox == 0 && oy == 0)
                {
                    sharp = Tex(bg, ix, iy, 0);
                }
                else
                {
                    // 三条彩色通道的位移略有差异，形成色散。
                    sharp.X = Tex(bg, ix + ox * (1 + p.Dispersion), iy + oy * (1 + p.Dispersion), 0).X;
                    sharp.Y = Tex(bg, ix + ox, iy + oy, 0).Y;
                    sharp.Z = Tex(bg, ix + ox * (1 - p.Dispersion), iy + oy * (1 - p.Dispersion), 0).Z;
                }
            }
            if (needSoft)
            {
                // 粗糙 mip 的盒式滤波会留下方形纹理，五次采样把它抹平。
                float qx = ix + ox, qy = iy + oy;
                soft = Tex(bg, qx, qy, p.BlurLod) * 0.4f
                     + (Tex(bg, qx + blurStep, qy, p.BlurLod) + Tex(bg, qx - blurStep, qy, p.BlurLod)
                      + Tex(bg, qx, qy + blurStep, p.BlurLod) + Tex(bg, qx, qy - blurStep, p.BlurLod)) * 0.15f;
            }
            var col = sharp + (soft - sharp) * p.BlurMix;

            // 提亮背景色（vibrancy），再混入染色。
            float luma = Vector3.Dot(col, new Vector3(0.2126f, 0.7152f, 0.0722f));
            col = (new Vector3(luma) + (col - new Vector3(luma)) * (1f + 0.22f * p.Highlight)) * (1f + 0.04f * p.Highlight);
            col += (p.Tint - col) * p.TintMix;

            // 光照：边沿高光线、内侧柔光、顶部微弱反光。
            float lit = Sat(nx * Light.X + ny * Light.Y);
            float back = Sat(-(nx * Light.X + ny * Light.Y));
            float rimLine = 1 - Smoothstep(0f, 1.6f, depth);
            float glow = Sat(1 - depth / (edge * 1.6f));
            float add = p.Highlight * rimLine * (0.22f + 0.78f * lit + 0.35f * back)
                      + p.Highlight * glow * glow * lit * 0.16f + sheen;
            col += new Vector3(add);

            // 深度：透镜弯曲最厉害的一圈压暗一点，避免边缘发腻。
            float band = Smoothstep(0f, edge * 0.5f, depth) * (1 - Smoothstep(edge * 0.5f, edge * 1.3f, depth));
            col *= 1 - 0.05f * band * (1 - lit);

            col = Vector3.Clamp(col, Vector3.Zero, Vector3.One);
            float a = cov + (1 - cov) * shadowA;
            dst[di] = To8(col.Z * cov);
            dst[di + 1] = To8(col.Y * cov);
            dst[di + 2] = To8(col.X * cov);
            dst[di + 3] = To8(a);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    /// <summary>
    /// 到形状边界的有符号距离。圆角剖面对一行像素是常量，提到循环外算（原实现每个采样点都重算一次）。
    /// </summary>
    private static float Sd(float x, float y, float bx, float by, in CornerProfile corner)
    {
        float reach = corner.Reach;
        float qx = MathF.Abs(x) - bx + reach, qy = MathF.Abs(y) - by + reach;
        if (MathF.Min(qx, qy) <= 0) return MathF.Max(qx, qy) - reach;
        if (reach <= 0) return MathF.Sqrt(qx * qx + qy * qy);
        float n = MathF.Sqrt(qx * qx + qy * qy), vx = 0, vy = 0, fx = 0, fy = 0;
        for (int i = 0; i < 2; i++)
        {
            vx = qx / n; vy = qy / n;
            float a = corner.A;
            float xx = vx * vx, yy = vy * vy, dx = a + (1 - a) * xx, dy = a + (1 - a) * yy;
            fx = 2 * vx * xx * (2 * a + (1 - a) * xx) / (dx * dx);
            fy = 2 * vy * yy * (2 * a + (1 - a) * yy) / (dy * dy);
            n *= 1 + (xx * xx / dx + yy * yy / dy - 1) / (vx * fx + vy * fy);
        }
        return (n - reach) * (vx * fx + vy * fy) / MathF.Sqrt(fx * fx + fy * fy);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sat(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Smoothstep(float a, float b, float x)
    {
        float t = Sat((x - a) / (b - a));
        return t * t * (3 - 2 * t);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte To8(float v) => (byte)(Sat(v) * 255f + 0.5f);

    /// <summary>Bg.SampleLevel(Linear, ...)：三线性 + 边缘钳制。</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static Vector3 Tex(GlassBackdrop bg, float x, float y, float lod)
    {
        int maxL = bg.Mips.Length - 1;
        if (lod < 0) lod = 0;
        if (lod >= maxL) return Bilerp(bg, maxL, x, y);
        int l0 = (int)lod;
        float f = lod - l0;
        var a = Bilerp(bg, l0, x, y);
        if (f < 1e-3f) return a;
        return a + (Bilerp(bg, l0 + 1, x, y) - a) * f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector3 Bilerp(GlassBackdrop bg, int level, float x, float y)
    {
        byte[] m = bg.Mips[level];
        int w = bg.MipW[level], h = bg.MipH[level];
        float s = 1f / (1 << level);
        x = x * s - 0.5f; y = y * s - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        float tx = x - fx, ty = y - fy;
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Clamp(x0 + 1, 0, w - 1), y1 = Math.Clamp(y0 + 1, 0, h - 1);
        x0 = Math.Clamp(x0, 0, w - 1); y0 = Math.Clamp(y0, 0, h - 1);
        int i00 = (y0 * w + x0) * 4, i10 = (y0 * w + x1) * 4, i01 = (y1 * w + x0) * 4, i11 = (y1 * w + x1) * 4;
        var a = Pixel(m, i00);
        var b = Pixel(m, i10);
        var c = Pixel(m, i01);
        var d = Pixel(m, i11);
        a += (b - a) * tx;
        c += (d - c) * tx;
        var color = (a + (c - a) * ty) * (1f / 255f);
        return new Vector3(color.Z, color.Y, color.X);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Pixel(byte[] pixels, int offset) => new(
        pixels[offset + 2], // R
        pixels[offset + 1], // G
        pixels[offset],     // B
        pixels[offset + 3]);
}
