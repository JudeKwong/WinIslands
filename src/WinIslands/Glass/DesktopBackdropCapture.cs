using System;
using System.Runtime.InteropServices;

namespace WinIslands.Glass;

/// <summary>
/// 抓取灵动岛背后那块屏幕（物理像素）作为玻璃的背景纹理。
///
/// 与 Atrium 用 DXGI Desktop Duplication 抓整屏再裁 ROI 不同，这里只为一个小矩形做
/// GDI BitBlt：一块 DIB 缓冲复用到底，每次抓图只有一次位块传输，足够 20~30 fps。
/// 关键在于窗口必须设置 WDA_EXCLUDEFROMCAPTURE，否则抓到的是自己，
/// 玻璃会把灵动岛自己折进去（Atrium 的 GlassRenderer 也是靠同样的排除做到的）。
/// </summary>
public sealed class DesktopBackdropCapture : IDisposable
{
    private IntPtr _screenDc;
    private IntPtr _memoryDc;
    private IntPtr _dib;
    private IntPtr _bits;
    private IntPtr _oldObject = IntPtr.Zero;
    private int _width;
    private int _height;
    private bool _disposed;

    /// <summary>抓取 (x, y) 处 width × height 的屏幕内容，写进 target 的第 0 级（BGRA8）。</summary>
    public bool Capture(int x, int y, int width, int height, GlassBackdrop target)
    {
        if (_disposed) return false;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (!EnsureBuffer(width, height)) return false;
        target.EnsureSize(width, height);

        _screenDc = GetDC(IntPtr.Zero);
        if (_screenDc == IntPtr.Zero) return false;
        try
        {
            if (!BitBlt(_memoryDc, 0, 0, width, height, _screenDc, x, y, SRCCOPY))
                return false;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, _screenDc);
            _screenDc = IntPtr.Zero;
        }

        // DIB 的像素指针是 CreateDIBSection 给出的 ppvBits，不是 HBITMAP 句柄本身。
        Marshal.Copy(_bits, target.Base, 0, width * height * 4);
        return true;
    }

    private bool EnsureBuffer(int width, int height)
    {
        if (_dib != IntPtr.Zero && width == _width && height == _height) return true;

        ReleaseBuffer();

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            _memoryDc = CreateCompatibleDC(screenDc);
            if (_memoryDc == IntPtr.Zero) return false;

            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // 负值 = 自上而下，和 BGRA 位图的行序一致
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB,
                },
            };
            _dib = CreateDIBSection(_memoryDc, ref info, DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || _bits == IntPtr.Zero) return false;

            _oldObject = SelectObject(_memoryDc, _dib);
            _width = width;
            _height = height;
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void ReleaseBuffer()
    {
        if (_memoryDc != IntPtr.Zero && _oldObject != IntPtr.Zero)
            SelectObject(_memoryDc, _oldObject);
        _oldObject = IntPtr.Zero;
        if (_dib != IntPtr.Zero) { DeleteObject(_dib); _dib = IntPtr.Zero; }
        _bits = IntPtr.Zero;
        if (_memoryDc != IntPtr.Zero) { DeleteDC(_memoryDc); _memoryDc = IntPtr.Zero; }
        _width = _height = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseBuffer();
    }

    // ── 让窗口从屏幕捕获里消失（Win10 2004+）──
    private const uint WDA_NONE = 0x0;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    /// <summary>把窗口排除在截图/录屏/抓幕之外，玻璃才能看到它背后的内容。</summary>
    public static bool ExcludeFromCapture(IntPtr hwnd, bool exclude)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return false;
        try
        {
            return SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }
        catch
        {
            return false;
        }
    }

    // ── GDI ──
    private const int SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;
    private const int BI_RGB = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr dst, int x, int y, int width, int height, IntPtr src, int srcX, int srcY, int rop);
}
