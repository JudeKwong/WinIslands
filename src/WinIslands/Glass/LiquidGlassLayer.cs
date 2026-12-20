using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WinIslands.Glass;

/// <summary>
/// 灵动岛背后的液态玻璃图层。
///
/// 工作方式（对应 Atrium 的 GlassRenderer 一帧）：
///   1. 抓取本图层所在屏幕矩形（窗口已设置 WDA_EXCLUDEFROMCAPTURE，抓到的只是它背后的桌面）；
///   2. 建 mip 链，给模糊档位用；
///   3. 用 <see cref="GlassCompositor"/> 逐像素合成一张预乘 BGRA；
///   4. 写进 WriteableBitmap，按 1:1 像素铺满自己。
///
/// 性能取舍：只抓灵动岛那么大一块（约 400×72），静止时 20 fps、卡片尺寸变化后 700ms 内 30 fps，
/// 桌面完全没有变化时直接跳过重绘。CPU 占用是一个核的百分之几，不需要 D3D 交换链。
/// </summary>
public sealed class LiquidGlassLayer : FrameworkElement
{
    private readonly DesktopBackdropCapture _capture = new();
    private readonly GlassBackdrop _backdrop = new();
    private readonly DispatcherTimer _timer;

    private byte[] _pixels = Array.Empty<byte>();
    private WriteableBitmap? _bitmap;
    private int _pixelWidth;
    private int _pixelHeight;
    private GlassMaterial? _material;
    private double _cornerRadius = 28;
    private bool _active;
    private bool _failed;
    private long _fastUntilTicks;
    private long _lastBackdropHash;
    private int _lastRenderWidth;
    private int _lastRenderHeight;
    private double _lastDpi = 1;
    private GlassSpec _lastSpec;
    private int _idleFrameIntervalMs = 50;
    private bool _disposed;
    private bool _paused;

    public LiquidGlassLayer()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => RestartTimer();
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => RestartTimer();
    }

    /// <summary>抓屏/合成连续失败后置位，宿主据此回退到原来的不透明外观。</summary>
    public bool HasFailed => _failed;

    /// <summary>清掉失败标记，让图层有机会重试（切换显示器、主题或用户重新开启时）。</summary>
    public void ResetFailure() => _failed = false;

    public GlassMaterial? Material
    {
        get => _material;
        set { _material = value; RequestRedraw(); }
    }

    /// <summary>形状圆角（DIP），跟随灵动岛卡片的 CornerRadius。</summary>
    public double CornerRadius
    {
        get => _cornerRadius;
        set
        {
            if (Math.Abs(_cornerRadius - value) < 0.01) return;
            _cornerRadius = value;
            RequestRedraw();
        }
    }

    /// <summary>是否启用玻璃（关闭时停止抓屏，宿主恢复自己的底色）。</summary>
    public bool IsActive
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            _failed = false;
            if (!value) _timer.Stop();
            else RestartTimer();
            RequestRedraw();
        }
    }

    /// <summary>
    /// 静止时多久抓一帧（毫秒）。灵动岛这类小图层用 50（20fps）就够；
    /// 设置窗口那种整窗大小的大图层建议 100，抓屏本身也会占 UI 线程。
    /// </summary>
    /// <summary>
    /// 暂停抓屏但保留最后一帧：窗口失焦时停掉定时器，画面仍是上一次的玻璃，回来再续。
    /// </summary>
    public bool IsPaused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            RestartTimer();
        }
    }

    public int IdleFrameIntervalMs
    {
        get => _idleFrameIntervalMs;
        set => _idleFrameIntervalMs = Math.Clamp(value, 16, 1000);
    }

    /// <summary>强制下一帧重绘（材质、圆角、位置变化时调用）。</summary>
    public void RequestRedraw()
    {
        _lastBackdropHash = 0;
        _fastUntilTicks = Environment.TickCount64 + 700;
        if (_active) RestartTimer();
        else InvalidateVisual();
    }

    private void RestartTimer()
    {
        if (_active && !_paused && IsVisible && IsLoaded && !_failed)
        {
            if (!_timer.IsEnabled) _timer.Start();
        }
        else if (_timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    private void Tick()
    {
        // 卡片尺寸变化后的 700ms 内用高帧率跟住动画，静止时退回 20fps 省电。
        var interval = Environment.TickCount64 < _fastUntilTicks ? 16 : _idleFrameIntervalMs;
        if (Math.Abs(_timer.Interval.TotalMilliseconds - interval) > 0.5)
            _timer.Interval = TimeSpan.FromMilliseconds(interval);
        if (_active) Update();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _fastUntilTicks = Environment.TickCount64 + 700;
    }

    private void Update()
    {
        if (_disposed) return;
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 2 || height < 2)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double scale = dpi.DpiScaleX;

        int pw = Math.Max(1, (int)Math.Round(width * scale));
        int ph = Math.Max(1, (int)Math.Round(height * scale));
        if (pw > 4096 || ph > 4096)
        {
            Fail("尺寸异常");
            return;
        }

        // 本图层左上角在屏幕上的物理位置。
        Point origin;
        try
        {
            origin = PointToScreen(new Point(0, 0));
        }
        catch
        {
            Fail("取屏幕坐标失败");
            return;
        }

        if (!_capture.Capture((int)Math.Round(origin.X), (int)Math.Round(origin.Y), pw, ph, _backdrop))
        {
            Fail("抓屏失败");
            return;
        }

        long hash = HashBackdrop(_backdrop.Base);
        var spec = GlassSpec.For(_material ?? GlassMaterial.Liquid(), scale, _cornerRadius, insetDip: 0);

        bool sameFrame = hash == _lastBackdropHash
                         && pw == _lastRenderWidth && ph == _lastRenderHeight
                         && _lastDpi == scale && spec == _lastSpec;
        if (sameFrame && _bitmap is not null)
            return;

        _lastBackdropHash = hash;
        _lastRenderWidth = pw;
        _lastRenderHeight = ph;
        _lastDpi = scale;
        _lastSpec = spec;

        _backdrop.BuildMips();

        int length = pw * ph * 4;
        if (_pixels.Length != length) _pixels = new byte[length];
        else Array.Clear(_pixels);

        GlassCompositor.DrawOverlay(_backdrop, _pixels, 0, 0, pw, ph, spec);

        if (_bitmap is null || _bitmap.PixelWidth != pw || _bitmap.PixelHeight != ph)
        {
            _bitmap = new WriteableBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);
            _pixelWidth = pw;
            _pixelHeight = ph;
        }

        _bitmap.Lock();
        System.Runtime.InteropServices.Marshal.Copy(_pixels, 0, _bitmap.BackBuffer, length);
        _bitmap.AddDirtyRect(new Int32Rect(0, 0, pw, ph));
        _bitmap.Unlock();

        InvalidateVisual();
    }

    /// <summary>稀疏采样做一次哈希：桌面没动时省掉 mip 与逐像素合成。</summary>
    private static long HashBackdrop(byte[] pixels)
    {
        long hash = unchecked((long)1469598103934665603UL);
        int step = Math.Max(1, pixels.Length / 512);
        for (int i = 0; i < pixels.Length; i += step)
        {
            hash ^= pixels[i];
            hash *= 1099511628211L;
        }
        return hash;
    }

    private void Fail(string reason)
    {
        if (_failed) return;
        _failed = true;
        _timer.Stop();
        Services.AppLogger.Warn($"LiquidGlass: {reason}，回退到不透明外观");
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_active || _failed || _bitmap is null || _pixelWidth == 0 || _pixelHeight == 0)
            return;
        dc.DrawImage(_bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    /// <summary>
    /// 停止抓屏并释放 GDI 缓冲。长期存在的图层（灵动岛）不必调用；
    /// 每次打开都会新建的窗口（设置窗口）关闭时必须调用，否则每开一次就漏一份 DIB 与 DC。
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _active = false;
        _timer.Stop();
        _capture.Dispose();
        _bitmap = null;
        _pixels = Array.Empty<byte>();
    }
}
