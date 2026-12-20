using System;

namespace WinIslands.Glass;

/// <summary>
/// 玻璃背后的背景纹理：第 0 级是桌面截图的原始像素，后面是逐级减半的盒式滤波 mip 链，
/// 提供给着色器当作“模糊档位”采样（对应 D3D11 的 GenerateMips）。
///
/// 移植来源：wynter-yaxley/atrium-desktop（MIT），settings/Atrium.Settings/GlassPreview.cs 的 Backdrop。
/// 像素格式统一为 BGRA8（与桌面 DIB 一致），尺寸含玻璃四周的 Inset 留白。
/// </summary>
public sealed class GlassBackdrop
{
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>BGRA8，长度 Width * Height * 4。</summary>
    public byte[] Base { get; private set; } = Array.Empty<byte>();

    public byte[][] Mips { get; private set; } = Array.Empty<byte[]>();
    public int[] MipW { get; private set; } = Array.Empty<int>();
    public int[] MipH { get; private set; } = Array.Empty<int>();

    /// <summary>尺寸变化时重建缓冲区与 mip 链；尺寸不变则原样复用（像素内容由调用方写入）。</summary>
    public void EnsureSize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Width && height == Height) return;

        Width = width;
        Height = height;
        Base = new byte[width * height * 4];

        int levels = 1;
        for (int w = width, h = height; w > 1 || h > 1;)
        {
            w = Math.Max(1, (w + 1) / 2);
            h = Math.Max(1, (h + 1) / 2);
            levels++;
            if (levels > 32) break;
        }

        Mips = new byte[levels][];
        MipW = new int[levels];
        MipH = new int[levels];
        Mips[0] = Base;
        MipW[0] = width;
        MipH[0] = height;
        for (int i = 1; i < levels; i++)
        {
            MipW[i] = Math.Max(1, (MipW[i - 1] + 1) / 2);
            MipH[i] = Math.Max(1, (MipH[i - 1] + 1) / 2);
            Mips[i] = new byte[MipW[i] * MipH[i] * 4];
        }
    }

    /// <summary>由第 0 级重建整条 mip 链。</summary>
    public void BuildMips()
    {
        for (int level = 1; level < Mips.Length; level++)
        {
            byte[] src = Mips[level - 1], dst = Mips[level];
            int sw = MipW[level - 1], sh = MipH[level - 1];
            int w = MipW[level], h = MipH[level];

            void Row(int y)
            {
                int y0 = Math.Min(2 * y, sh - 1), y1 = Math.Min(2 * y + 1, sh - 1);
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Min(2 * x, sw - 1), x1 = Math.Min(2 * x + 1, sw - 1);
                    int a = (y0 * sw + x0) * 4, b = (y0 * sw + x1) * 4, c = (y1 * sw + x0) * 4, d = (y1 * sw + x1) * 4;
                    int o = (y * w + x) * 4;
                    dst[o] = (byte)((src[a] + src[b] + src[c] + src[d] + 2) / 4);
                    dst[o + 1] = (byte)((src[a + 1] + src[b + 1] + src[c + 1] + src[d + 1] + 2) / 4);
                    dst[o + 2] = (byte)((src[a + 2] + src[b + 2] + src[c + 2] + src[d + 2] + 2) / 4);
                    dst[o + 3] = 255;
                }
            }

            if (w * h > 4096) System.Threading.Tasks.Parallel.For(0, h, Row);
            else for (int y = 0; y < h; y++) Row(y);
        }
    }
}
