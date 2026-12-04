using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Color = System.Windows.Media.Color;

namespace WinIslands.UI;

/// <summary>
/// Renders the wallpaper behind a screen region as a liquid-glass texture:
/// a 10px backdrop blur plus a low-frequency noise displacement map (refraction),
/// then a rounded crop. Cached until wallpaper or geometry changes.
/// </summary>
internal static class GlassBackdrop
{
    // Liquid-glass tuning copied from the reference demo's original defaults:
    // blur 10 / distortion 150 / frequency 0.01 / octaves 1 / softness 3 / tint 50.
    internal const double BlurRadius = 10.0;
    internal const double DisplacementScale = 150.0;
    internal const double NoiseFrequency = 0.01;
    internal const int NoiseOctaves = 1;
    internal const double NoiseSoftness = 3.0;
    internal const double TintStrength = 0.50;

    // Width of the edge band where refraction ramps up to full strength (CSS px),
    // and the residual bend applied to the flat middle of the pane.
    private const double LensBandCss = 44.0;
    private const double InteriorBend = 0.18;

    private const int MaxTextureWidth = 1400;
    private const int MaxTextureHeight = 1000;
    private const int CacheLimit = 6;

    private static readonly object Sync = new();
    private static readonly Dictionary<string, BitmapSource> Cache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, WallpaperAsset> Wallpapers = new(StringComparer.OrdinalIgnoreCase);
    private static long _revision = 1;
    private static long _lastBuildTicks;
    private static BitmapSource? _lastBuilt;
    private static bool _eventsHooked;

    internal static long Revision => System.Threading.Volatile.Read(ref _revision);

    static GlassBackdrop()
    {
        HookEvents();
    }

    private static void HookEvents()
    {
        if (_eventsHooked) return;
        _eventsHooked = true;
        try
        {
            SystemEvents.UserPreferenceChanged += (_, _) => BumpRevision();
            SystemEvents.DisplaySettingsChanged += (_, _) => BumpRevision();
        }
        catch
        {
            // Event hookup can fail in restricted sessions; wallpapers are still sampled
            // on demand, only automatic refreshes are lost.
        }
    }

    internal static void BumpRevision()
    {
        System.Threading.Interlocked.Increment(ref _revision);
        lock (Sync) Cache.Clear();
    }

    /// <summary>
    /// Renders the wallpaper behind <paramref name="screenRect"/> (physical pixels) as a
    /// frosted glass texture. Returns null when no wallpaper/background can be read.
    /// </summary>
    internal static BitmapSource? Render(
        Rect screenRect,
        double dpiScale,
        double cornerRadius,
        double intensity,
        out string key)
    {
        key = string.Empty;
        try
        {
            if (screenRect.Width < 2 || screenRect.Height < 2)
                return null;

            cornerRadius = Math.Clamp(
                cornerRadius, 0, Math.Min(screenRect.Width, screenRect.Height) * 0.5);
            intensity = Math.Clamp(intensity, 0, 2);

            var tex = Math.Clamp(0.5 * Math.Max(0.75, dpiScale), 0.25, 1.0);
            if (screenRect.Width * tex > MaxTextureWidth)
                tex = MaxTextureWidth / screenRect.Width;
            if (screenRect.Height * tex > MaxTextureHeight)
                tex = Math.Min(tex, MaxTextureHeight / screenRect.Height);
            tex = Math.Max(tex, 0.18);

            var roundedX = (int)Math.Round(screenRect.X / 6.0) * 6;
            var roundedY = (int)Math.Round(screenRect.Y / 6.0) * 6;
            var roundedW = Math.Max(2, (int)Math.Round(screenRect.Width / 3.0) * 3);
            var roundedH = Math.Max(2, (int)Math.Round(screenRect.Height / 3.0) * 3);

            var monitor = MonitorAt((int)Math.Round(screenRect.X + (screenRect.Width / 2)),
                                    (int)Math.Round(screenRect.Y + (screenRect.Height / 2)));
            var wallpaper = ResolveWallpaper(monitor);
            var revision = Revision;

            key = string.Join("|",
                roundedX, roundedY, roundedW, roundedH,
                tex.ToString("F3"), revision,
                cornerRadius.ToString("F1"), intensity.ToString("F2"),
                wallpaper.Path ?? "<none>", wallpaper.Stamp,
                (int)wallpaper.Position,
                monitor.Left, monitor.Top, monitor.Width, monitor.Height,
                wallpaper.Background.R, wallpaper.Background.G, wallpaper.Background.B);

            lock (Sync)
            {
                if (Cache.TryGetValue(key, out var cached))
                    return cached;

                // During the expand/collapse animation the geometry changes every frame.
                // Reuse the previous texture for ~120ms instead of rebuilding on each frame;
                // the layer schedules one final refresh once the layout settles.
                if (_lastBuilt is not null)
                {
                    var elapsed = (Stopwatch.GetTimestamp() - _lastBuildTicks) / (double)Stopwatch.Frequency;
                    if (elapsed < 0.120)
                        return _lastBuilt;
                }
            }

            var bitmap = RenderCore(
                screenRect, tex, cornerRadius, monitor, wallpaper);
            if (bitmap is null) return null;

            lock (Sync)
            {
                if (Cache.Count >= CacheLimit) Cache.Clear();
                Cache[key] = bitmap;
                _lastBuilt = bitmap;
                _lastBuildTicks = Stopwatch.GetTimestamp();
            }
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? RenderCore(
        Rect screenRect,
        double tex,
        double cornerRadius,
        Rect monitor,
        WallpaperInfo wallpaper)
    {
        var tw = Math.Max(2, (int)Math.Round(screenRect.Width * tex));
        var th = Math.Max(2, (int)Math.Round(screenRect.Height * tex));
        var padCss = (BlurRadius * 3.0) + (DisplacementScale * 0.5) + 12.0;
        var pad = (int)Math.Ceiling(padCss * tex) + 6;
        var fullW = tw + (pad * 2);
        var fullH = th + (pad * 2);

        var regionLeft = screenRect.X - (pad / tex);
        var regionTop = screenRect.Y - (pad / tex);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new SolidColorBrush(wallpaper.Background);
            bg.Freeze();
            dc.DrawRectangle(bg, null, new Rect(0, 0, fullW, fullH));

            var image = wallpaper.Image;
            if (image is not null)
            {
                var sw = image.PixelWidth;
                var sh = image.PixelHeight;
                if (sw > 0 && sh > 0)
                {
                    if (wallpaper.Position == WallpaperPosition.Tile)
                    {
                        var brush = new ImageBrush(image)
                        {
                            TileMode = TileMode.Tile,
                            Stretch = Stretch.Fill,
                            ViewportUnits = BrushMappingMode.Absolute,
                            Viewport = new Rect(
                                (monitor.Left - regionLeft) * tex,
                                (monitor.Top - regionTop) * tex,
                                Math.Max(1, sw * tex),
                                Math.Max(1, sh * tex)),
                        };
                        brush.Freeze();
                        dc.DrawRectangle(brush, null, new Rect(0, 0, fullW, fullH));
                    }
                    else
                    {
                        var frame = wallpaper.Position == WallpaperPosition.Span
                            ? VirtualScreen()
                            : monitor;

                        double scaleX = 1, scaleY = 1;
                        switch (wallpaper.Position)
                        {
                            case WallpaperPosition.Fill:
                            case WallpaperPosition.Span:
                            {
                                var s = Math.Max(frame.Width / sw, frame.Height / sh);
                                scaleX = scaleY = s;
                                break;
                            }
                            case WallpaperPosition.Fit:
                            {
                                var s = Math.Min(frame.Width / sw, frame.Height / sh);
                                scaleX = scaleY = s;
                                break;
                            }
                            case WallpaperPosition.Stretch:
                                scaleX = frame.Width / sw;
                                scaleY = frame.Height / sh;
                                break;
                            case WallpaperPosition.Center:
                            default:
                                break;
                        }

                        var dw = sw * scaleX;
                        var dh = sh * scaleY;
                        var dx = frame.Left + ((frame.Width - dw) * 0.5);
                        var dy = frame.Top + ((frame.Height - dh) * 0.5);
                        dc.DrawImage(image, new Rect(
                            (dx - regionLeft) * tex,
                            (dy - regionTop) * tex,
                            Math.Max(1, dw * tex),
                            Math.Max(1, dh * tex)));
                    }
                }
            }
        }

        var rtb = new RenderTargetBitmap(fullW, fullH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var stride = fullW * 4;
        var pixels = new byte[stride * fullH];
        rtb.CopyPixels(pixels, stride, 0);

        // 1) 10px backdrop blur.
        var blurRadius = Math.Max(1, (int)Math.Round(BlurRadius * tex));
        pixels = Blur(pixels, fullW, fullH, blurRadius);

        // 2) Low-frequency noise displacement (refraction), matching the reference
        //    filter chain: feTurbulence(baseFrequency .01, octaves 1)
        //    -> feGaussianBlur(stdDeviation 3)
        //    -> feDisplacementMap(scale 150, R->x, G->y).
        // 3) Vibrancy: Apple-style glass saturates what it blurs, so the wallpaper's
        //    colour still reads through the tint instead of flattening to grey.
        pixels = Saturate(pixels, 1.55);
        pixels = Refract(pixels, fullW, fullH, tex, pad, tw, th);

        var output = new byte[tw * th * 4];
        CropRounded(
            pixels, fullW, fullH, output, tw, th, pad,
            Math.Clamp(cornerRadius * tex, 0, Math.Min(tw, th) * 0.5));

        var result = BitmapSource.Create(tw, th, 96, 96, PixelFormats.Bgra32, null, output, tw * 4);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// Applies the reference liquid-glass refraction: a very low frequency value-noise
    /// field displaces the already-blurred backdrop. R drives X and G drives Y, with a
    /// total travel of <see cref="DisplacementScale"/> CSS pixels (+/- half either way),
    /// exactly matching feDisplacementMap scale=150.
    /// </summary>
    private static byte[] Refract(byte[] source, int w, int h, double tex, int pad, int cropW, int cropH)
    {
        var travel = DisplacementScale * tex;
        if (travel < 0.5 || w < 4 || h < 4)
            return source;

        // baseFrequency 0.01 means noise features about 100 CSS px apart.
        var cell = Math.Max(2.0, (1.0 / NoiseFrequency) * tex);
        const int step = 3;
        var nw = (w / step) + 2;
        var nh = (h / step) + 2;

        var nx = new float[nw * nh];
        var ny = new float[nw * nh];
        for (var gy = 0; gy < nh; gy++)
        {
            var wy = (gy * step) / cell;
            for (var gx = 0; gx < nw; gx++)
            {
                var wx = (gx * step) / cell;
                var i = (gy * nw) + gx;
                nx[i] = (float)FractalNoise(wx, wy, 0x5EED, NoiseOctaves);
                ny[i] = (float)FractalNoise(wx, wy, 0xC0FFEE, NoiseOctaves);
            }
        }

        // feGaussianBlur stdDeviation 3 softens the map so the glass has broad,
        // continuous bends instead of per-pixel ripples.
        var soft = Math.Max(0, (int)Math.Round((NoiseSoftness * tex) / step));
        if (soft > 0)
        {
            nx = BlurNoise(nx, nw, nh, soft);
            ny = BlurNoise(ny, nw, nh, soft);
        }

        var dst = new byte[source.Length];
        for (var y = 0; y < h; y++)
        {
            var gy = y / (double)step;
            var y0 = Math.Min((int)gy, nh - 2);
            var fy = gy - y0;
            var row = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                var gx = x / (double)step;
                var x0 = Math.Min((int)gx, nw - 2);
                var fx = gx - x0;

                var i00 = (y0 * nw) + x0;
                var i10 = i00 + 1;
                var i01 = i00 + nw;
                var i11 = i01 + 1;

                var r = Lerp(Lerp(nx[i00], nx[i10], fx), Lerp(nx[i01], nx[i11], fx), fy);
                var g = Lerp(Lerp(ny[i00], ny[i10], fx), Lerp(ny[i01], ny[i11], fx), fy);

                // Lens profile: the pane stays almost flat in the middle and bends
                // progressively harder towards the rim, the way a real glass edge
                // refracts. A uniform reference-scale displacement turned wallpaper
                // photos into funhouse mirrors instead of a readable surface.
                var edgeX = Math.Min(x - pad, (pad + cropW - 1) - x);
                var edgeY = Math.Min(y - pad, (pad + cropH - 1) - y);
                var edgePx = Math.Max(0, Math.Min(edgeX, edgeY));
                var lens = 1.0 - SmoothStep(0.0, LensBandCss * tex, edgePx);
                var bend = InteriorBend + ((1.0 - InteriorBend) * lens);

                var sx = x + ((r - 0.5) * travel * bend);
                var sy = y + ((g - 0.5) * travel * bend);
                SampleBilinear(source, w, h, sx, sy, dst, row + (x * 4));
            }
        }

        return dst;
    }

    /// <summary>Luminance-preserving saturation boost (the "vibrancy" part of glass).</summary>
    private static byte[] Saturate(byte[] source, double amount)
    {
        if (amount <= 1.0) return source;
        for (var i = 0; i < source.Length; i += 4)
        {
            var b = source[i];
            var g = source[i + 1];
            var r = source[i + 2];
            var lum = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
            source[i] = (byte)Math.Clamp(Math.Round(lum + ((b - lum) * amount)), 0, 255);
            source[i + 1] = (byte)Math.Clamp(Math.Round(lum + ((g - lum) * amount)), 0, 255);
            source[i + 2] = (byte)Math.Clamp(Math.Round(lum + ((r - lum) * amount)), 0, 255);
        }
        return source;
    }

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        if (edge1 <= edge0) return x < edge0 ? 0 : 1;
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3.0 - (2.0 * t));
    }

    private static double FractalNoise(double x, double y, int seed, int octaves)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var frequency = 1.0;
        var norm = 0.0;
        for (var o = 0; o < Math.Max(1, octaves); o++)
        {
            sum += ValueNoise(x * frequency, y * frequency, seed + (o * 1013)) * amplitude;
            norm += amplitude;
            amplitude *= 0.5;
            frequency *= 2.0;
        }
        return sum / norm;
    }

    private static double ValueNoise(double x, double y, int seed)
    {
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        fx = fx * fx * (3.0 - (2.0 * fx));
        fy = fy * fy * (3.0 - (2.0 * fy));

        var v00 = Hash01(x0, y0, seed);
        var v10 = Hash01(x0 + 1, y0, seed);
        var v01 = Hash01(x0, y0 + 1, seed);
        var v11 = Hash01(x0 + 1, y0 + 1, seed);

        return Lerp(Lerp(v00, v10, fx), Lerp(v01, v11, fx), fy);
    }

    private static double Hash01(int x, int y, int seed)
    {
        unchecked
        {
            var h = (uint)((x * 374761393) + (y * 668265263) + (seed * 1442695041));
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFF) / 16777215.0;
        }
    }

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    private static void SampleBilinear(byte[] src, int w, int h, double x, double y, byte[] dst, int o)
    {
        x = Math.Clamp(x, 0, w - 1.001);
        y = Math.Clamp(y, 0, h - 1.001);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, w - 1);
        var y1 = Math.Min(y0 + 1, h - 1);
        var fx = x - x0;
        var fy = y - y0;

        var i00 = ((y0 * w) + x0) * 4;
        var i10 = ((y0 * w) + x1) * 4;
        var i01 = ((y1 * w) + x0) * 4;
        var i11 = ((y1 * w) + x1) * 4;

        for (var c = 0; c < 3; c++)
        {
            var top = src[i00 + c] + ((src[i10 + c] - src[i00 + c]) * fx);
            var bottom = src[i01 + c] + ((src[i11 + c] - src[i01 + c]) * fx);
            dst[o + c] = (byte)Math.Clamp(Math.Round(top + ((bottom - top) * fy)), 0, 255);
        }
        dst[o + 3] = 255;
    }

    private static float[] BlurNoise(float[] source, int w, int h, int radius)
    {
        var a = (float[])source.Clone();
        var b = new float[source.Length];
        for (var pass = 0; pass < 2; pass++)
        {
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var sum = 0.0;
                    for (var k = -radius; k <= radius; k++)
                        sum += a[(y * w) + Math.Clamp(x + k, 0, w - 1)];
                    b[(y * w) + x] = (float)(sum / ((radius * 2) + 1));
                }
            }

            for (var x = 0; x < w; x++)
            {
                for (var y = 0; y < h; y++)
                {
                    var sum = 0.0;
                    for (var k = -radius; k <= radius; k++)
                        sum += b[(Math.Clamp(y + k, 0, h - 1) * w) + x];
                    a[(y * w) + x] = (float)(sum / ((radius * 2) + 1));
                }
            }
        }
        return a;
    }
    private static void CropRounded(
        byte[] src,
        int sw,
        int sh,
        byte[] dst,
        int dw,
        int dh,
        int pad,
        double radiusPx)
    {
        var radius = Math.Clamp(radiusPx, 0, Math.Min(dw, dh) * 0.5);
        for (var y = 0; y < dh; y++)
        {
            var row = y * dw * 4;
            var py = y + 0.5;
            for (var x = 0; x < dw; x++)
            {
                var o = row + (x * 4);
                if (RoundedRectSdf(x + 0.5, py, dw, dh, radius) >= 0)
                {
                    // Transparent corners keep the bitmap edge from leaking through
                    // while the WPF rounded clip animates.
                    dst[o] = 0;
                    dst[o + 1] = 0;
                    dst[o + 2] = 0;
                    dst[o + 3] = 0;
                    continue;
                }

                var i = (((y + pad) * sw) + x + pad) * 4;
                dst[o] = src[i];
                dst[o + 1] = src[i + 1];
                dst[o + 2] = src[i + 2];
                dst[o + 3] = 255;
            }
        }
    }

    private static double RoundedRectSdf(double x, double y, double width, double height, double radius)
    {
        radius = Math.Clamp(radius, 0, Math.Min(width, height) * 0.5);
        var qx = Math.Abs(x - (width * 0.5)) - ((width * 0.5) - radius);
        var qy = Math.Abs(y - (height * 0.5)) - ((height * 0.5) - radius);
        var outsideX = Math.Max(qx, 0);
        var outsideY = Math.Max(qy, 0);
        return Math.Sqrt((outsideX * outsideX) + (outsideY * outsideY))
             + Math.Min(Math.Max(qx, qy), 0)
             - radius;
    }

    private static byte[] Blur(byte[] source, int w, int h, int radius)
    {
        if (radius <= 0) return source;
        var a = (byte[])source.Clone();
        var b = new byte[source.Length];
        // Three box passes closely approximate a Gaussian blur while remaining fast
        // enough to rebuild after a window move or resize.
        for (var pass = 0; pass < 3; pass++)
        {
            BoxHorizontal(a, b, w, h, radius);
            BoxVertical(b, a, w, h, radius);
        }
        return a;
    }

    private static void BoxHorizontal(byte[] src, byte[] dst, int w, int h, int radius)
    {
        var div = (radius * 2) + 1;

        for (var y = 0; y < h; y++)
        {
            var row = y * w * 4;
            for (var c = 0; c < 3; c++)
            {
                var sum = 0;
                for (var i = -radius; i <= radius; i++)
                    sum += src[row + (Math.Clamp(i, 0, w - 1) * 4) + c];

                for (var x = 0; x < w; x++)
                {
                    dst[row + (x * 4) + c] = (byte)(sum / div);
                    // Slide the window: the pixel leaving is x-radius and the pixel
                    // entering is x+radius+1. Removing x instead (the old bug) kept the
                    // row's first pixel weighted into every sample, dragging the whole
                    // blur towards the padded region's dark top-left corner.
                    sum -= src[row + (Math.Clamp(x - radius, 0, w - 1) * 4) + c];
                    sum += src[row + (Math.Clamp(x + radius + 1, 0, w - 1) * 4) + c];
                }
            }
            for (var x = 0; x < w; x++)
                dst[row + (x * 4) + 3] = 255;
        }
    }

    private static void BoxVertical(byte[] src, byte[] dst, int w, int h, int radius)
    {
        var div = (radius * 2) + 1;

        for (var x = 0; x < w; x++)
        {
            var col = x * 4;
            for (var c = 0; c < 3; c++)
            {
                var sum = 0;
                for (var i = -radius; i <= radius; i++)
                    sum += src[((Math.Clamp(i, 0, h - 1) * w * 4) + col) + c];

                for (var y = 0; y < h; y++)
                {
                    dst[((y * w * 4) + col) + c] = (byte)(sum / div);
                    sum -= src[((Math.Clamp(y - radius, 0, h - 1) * w * 4) + col) + c];
                    sum += src[((Math.Clamp(y + radius + 1, 0, h - 1) * w * 4) + col) + c];
                }
            }
        }

        for (var y = 0; y < h; y++)
        {
            var row = y * w * 4;
            for (var x = 0; x < w; x++)
                dst[row + (x * 4) + 3] = 255;
        }
    }

    private static Rect MonitorAt(int x, int y)
    {
        var point = new NativePoint { X = x, Y = y };
        var handle = MonitorFromPoint(point, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(handle, ref info))
            return RectFrom(info.Monitor);
        return VirtualScreen();
    }

    private static Rect VirtualScreen()
    {
        var x = GetSystemMetrics(76);
        var y = GetSystemMetrics(77);
        var w = Math.Max(1, GetSystemMetrics(78));
        var h = Math.Max(1, GetSystemMetrics(79));
        return new Rect(x, y, w, h);
    }

    private static Rect RectFrom(NativeRect rect) =>
        new(rect.Left, rect.Top, Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));

    private readonly struct WallpaperInfo
    {
        public WallpaperInfo(Rect monitor, string? path, BitmapSource? image, WallpaperPosition position, Color background, long stamp)
        {
            Monitor = monitor;
            Path = path;
            Image = image;
            Position = position;
            Background = background;
            Stamp = stamp;
        }

        public Rect Monitor { get; }
        public string? Path { get; }
        public BitmapSource? Image { get; }
        public WallpaperPosition Position { get; }
        public Color Background { get; }
        public long Stamp { get; }
    }

    private sealed class WallpaperAsset
    {
        public BitmapSource? Image;
        public long Stamp;
    }

    private enum WallpaperPosition
    {
        Center,
        Tile,
        Stretch,
        Fit,
        Fill,
        Span,
    }

    private static WallpaperInfo ResolveWallpaper(Rect monitor)
    {
        var background = ReadBackgroundColor();
        string? path = null;
        var position = WallpaperPosition.Fill;

        try
        {
            var desktop = DesktopWallpaper.Value;
            if (desktop is not null)
            {
                position = ToPosition(desktop.GetPosition());
                var count = desktop.GetMonitorDevicePathCount();
                string? bestId = null;
                for (uint i = 0; i < count; i++)
                {
                    var id = desktop.GetMonitorDevicePathAt(i);
                    if (string.IsNullOrEmpty(id)) continue;
                    desktop.GetMonitorRECT(id, out var rect);
                    var bounds = RectFrom(rect);
                    if (Math.Abs(bounds.Left - monitor.Left) < 2 &&
                        Math.Abs(bounds.Top - monitor.Top) < 2 &&
                        Math.Abs(bounds.Width - monitor.Width) < 2 &&
                        Math.Abs(bounds.Height - monitor.Height) < 2)
                    {
                        bestId = id;
                        break;
                    }
                    bestId ??= id;
                }

                if (bestId is not null)
                {
                    var candidate = desktop.GetWallpaper(bestId);
                    if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                        path = candidate;
                }
            }
        }
        catch
        {
            // COM wallpaper service unavailable (older builds / restricted session).
        }

        if (path is null)
        {
            path = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                path = FindTranscodedWallpaper();

            var style = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallpaperStyle", "10") as string;
            var tile = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "TileWallpaper", "0") as string;
            position = tile == "1"
                ? WallpaperPosition.Tile
                : style switch
                {
                    "0" => WallpaperPosition.Center,
                    "2" => WallpaperPosition.Stretch,
                    "6" => WallpaperPosition.Fit,
                    "22" => WallpaperPosition.Span,
                    _ => WallpaperPosition.Fill,
                };
        }

        // Decode large wallpaper files at a bounded size: the glass is blurred and sampled at a
        // fraction of screen resolution, so keeping the full 4K/8K bitmap wastes tens of MB.
        // Center and Tile modes depend on the bitmap's natural pixel size, so they keep full decode.
        var decodeWidth = position is WallpaperPosition.Center or WallpaperPosition.Tile ? 0 : 2048;
        var asset = LoadWallpaper(path, decodeWidth);
        return new WallpaperInfo(monitor, path, asset?.Image, position, background, asset?.Stamp ?? 0);
    }

    /// <summary>
    /// Windows 11 themes and slideshows often leave the legacy WallPaper value empty while
    /// the composed current wallpaper lives under %APPDATA%\Microsoft\Windows\Themes.
    /// Reading that file keeps the frosted surface showing real desktop colors even when
    /// the IDesktopWallpaper COM service is unavailable (restricted sessions, some themes).
    /// </summary>
    private static string? FindTranscodedWallpaper()
    {
        try
        {
            var themes = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Themes");

            var direct = Path.Combine(themes, "TranscodedWallpaper");
            if (File.Exists(direct))
                return direct;

            var cached = Path.Combine(themes, "CachedFiles");
            if (Directory.Exists(cached))
            {
                return Directory.EnumerateFiles(cached)
                    .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
        }
        catch
        {
            // Restricted sessions simply keep the flat tint fallback.
        }

        return null;
    }

    private static WallpaperAsset? LoadWallpaper(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            var stamp = File.GetLastWriteTimeUtc(path).Ticks;
            var cacheKey = decodeWidth > 0 ? path + "|" + decodeWidth : path;
            lock (Sync)
            {
                if (Wallpapers.TryGetValue(cacheKey, out var cached) && cached.Stamp == stamp)
                    return cached;
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) bitmap.DecodePixelWidth = decodeWidth;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            BitmapSource source = bitmap;
            if (bitmap.Format != PixelFormats.Bgra32)
            {
                var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
                converted.Freeze();
                source = converted;
            }

            var asset = new WallpaperAsset { Image = source, Stamp = stamp };
            lock (Sync)
            {
                if (Wallpapers.Count > 3) Wallpapers.Clear();
                Wallpapers[cacheKey] = asset;
            }
            return asset;
        }
        catch
        {
            return null;
        }
    }

    private static Color ReadBackgroundColor()
    {
        try
        {
            var raw = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Colors", "Background", "0 0 0") as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 &&
                    byte.TryParse(parts[0], out var r) &&
                    byte.TryParse(parts[1], out var g) &&
                    byte.TryParse(parts[2], out var b))
                {
                    return Color.FromRgb(r, g, b);
                }
            }
        }
        catch
        {
        }

        return Color.FromRgb(0x14, 0x14, 0x1A);
    }

    private static WallpaperPosition ToPosition(DesktopWallpaperPosition position) => position switch
    {
        DesktopWallpaperPosition.Center => WallpaperPosition.Center,
        DesktopWallpaperPosition.Tile => WallpaperPosition.Tile,
        DesktopWallpaperPosition.Stretch => WallpaperPosition.Stretch,
        DesktopWallpaperPosition.Fit => WallpaperPosition.Fit,
        DesktopWallpaperPosition.Span => WallpaperPosition.Span,
        _ => WallpaperPosition.Fill,
    };

    private static readonly Lazy<IDesktopWallpaper?> DesktopWallpaper = new(() =>
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"));
            if (type is null) return null;
            return Activator.CreateInstance(type) as IDesktopWallpaper;
        }
        catch
        {
            return null;
        }
    });

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);

        uint GetMonitorDevicePathCount();

        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out NativeRect displayRect);

        void SetBackgroundColor(uint color);

        uint GetBackgroundColor();

        void SetPosition(DesktopWallpaperPosition position);

        DesktopWallpaperPosition GetPosition();
    }

    private enum DesktopWallpaperPosition
    {
        Center = 0,
        Tile = 1,
        Stretch = 2,
        Fit = 3,
        Fill = 4,
        Span = 5,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
