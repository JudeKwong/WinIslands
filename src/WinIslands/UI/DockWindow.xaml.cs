using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinIslands.Glass;
using WinIslands.Services;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace WinIslands.UI;

/// <summary>
/// macOS 风格底部程序坞（Dock）窗口。
///
/// 交互参考 MacDock（Yuniuy/MacDock，MIT）：
///   • 固定应用按用户顺序排列，未固定的运行中应用追加在后；同一 exe 只出现一次；
///   • 鼠标扫过时图标以余弦四次方波峰依次抬起（图标底边锚定、向上长，背景胶囊随之撑开）；
///   • 点击：未运行 → 启动；运行中 → 恢复并激活；已是前台 → 最小化；启动时图标弹跳；
///   • 运行中图标下方有提示点；右键可打开 / 在资源管理器中显示 / 固定 / 移除；
///   • 自动隐藏：指针贴到屏幕底边滑出，移开后收回（可选常驻）；
///   • 背景复用与灵动岛相同的液态玻璃图层，失败时自动回退半透明底。
///
/// 窗口自身不抢焦点（WS_EX_NOACTIVATE + WM_MOUSEACTIVATE = MA_NOACTIVATE），
/// 透明区域通过 WM_NCHITTEST 返回 HTTRANSPARENT 点击穿透。
/// </summary>
public partial class DockWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int HTCLIENT = 1;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;
    private const int HOT_ZONE_PX = 2;
    private const int HIDE_DELAY_MS = 420;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private System.Windows.Forms.Screen _screen;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _runningTimer;
    private HwndSource? _hwndSource;

    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _frameHooked;
    private double _lastFrameSeconds;

    private List<DockAppItem> _items = new();
    private List<RunningAppInfo> _running = new();
    private readonly List<DockIconVisual> _visuals = new();
    private readonly List<MenuGlass> _menuGlasses = new();
    private string _itemsSignature = string.Empty;

    private double[] _baseCenters = Array.Empty<double>();
    private double[] _centers = Array.Empty<double>();
    private double[] _scales = Array.Empty<double>();
    private double[] _targetScales = Array.Empty<double>();
    private double[] _bounceStart = Array.Empty<double>();

    private double _iconSize = DockLayoutMath.DefaultIconSize;
    private double _spacing = DockLayoutMath.DefaultSpacing;
    private double _magnification = DockLayoutMath.DefaultMagnification;
    private double _magRange = DockLayoutMath.DefaultRange;
    private double _bottomMargin = DockLayoutMath.DefaultBottomMargin;
    private double _barHeight;
    private double _barRadius;
    private const double BarPaddingY = DockLayoutMath.BarPaddingY;

    private Rect _screenBounds;
    private double _dpiScale = 1.0;
    private Rect _dockHitRect;

    private bool _pointerInside;
    private double _pointerX = double.NaN;
    private double _pointerY = double.NaN;
    private int _hoverLabelIndex = -1;
    private bool _contextMenuOpen;
    private bool _shown;
    private double _showProgress;
    private double _showTarget;
    private DateTime _hideAt = DateTime.MaxValue;
    private bool _glassEnabled;
    private bool _glassAllowed;
    private bool _reduceMotion;

    private readonly AppBarReservation _appBar = new();
    private bool _appBarBottomReserved;
    private bool _taskbarHiddenByUs;
    private bool _fullscreenHidden;
    private DateTime _lastFullscreenProbe = DateTime.MinValue;
    private int _lastAppBarHeightPx;

    private int _dragIndex = -1;
    private int _dragTarget = -1;
    private Point _dragStart;
    private bool _dragCandidate;
    private bool _dragActive;
    private bool _dragOutside;
    private Border? _dragRoot;
    private readonly Action? _openDockSettings;
    private DockAppsWindow? _appsWindow;

    private sealed class DockIconVisual
    {
        public Border Root = null!;
        public ScaleTransform Scale = null!;
        public Ellipse Dot = null!;
    }

    public DockWindow(SettingsService settings, ThemeService theme, Action? openDockSettings = null)
    {
        _settings = settings;
        _theme = theme;
        _openDockSettings = openDockSettings;
        _screen = System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens.First();
        InitializeComponent();

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
        _pollTimer.Tick += (_, _) => OnPollTick();
        _runningTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _runningTimer.Tick += (_, _) =>
        {
            if (_shown) KeepAboveTaskbar();
            if (_taskbarHiddenByUs) KeepTaskbarHidden();
            RefreshRunningApps();
        };

        MouseMove += OnStageMouseMove;
        MouseLeave += OnStageMouseLeave;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    // ── 生命周期 ─────────────────────────────────────────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var ex = GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtrW(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _settings.Changed += OnSettingsServiceChanged;
        _theme.ThemeChanged += OnThemeChanged;
        ApplySettings(initial: true);
        _pollTimer.Start();
        _runningTimer.Start();
        KeepAboveTaskbar();
        AppLogger.Info($"Dock loaded: items={_items.Count}, shown={_shown}, progress={_showProgress:0.##}, " +
            $"opacity={Root.Opacity:0.##}, backdrop={DockBackdrop.Visibility} " +
            $"at {Canvas.GetLeft(DockBackdrop):0.#},{Canvas.GetTop(DockBackdrop):0.#} " +
            $"{DockBackdrop.Width:0.#}x{DockBackdrop.Height:0.#}, glass={_glassEnabled}/{_glassAllowed}, " +
            $"stage={Stage.ActualWidth:0.#}x{Stage.ActualHeight:0.#}, root={Root.ActualWidth:0.#}x{Root.ActualHeight:0.#}, " +
            $"window={Left:0.#},{Top:0.#} {Width:0.#}x{Height:0.#}");
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _pollTimer.Stop();
        _runningTimer.Stop();
        _settings.Changed -= OnSettingsServiceChanged;
        _theme.ThemeChanged -= OnThemeChanged;
        _appBar.Dispose();
        RestoreTaskbar();
        foreach (var glass in _menuGlasses) glass.Dispose();
        _menuGlasses.Clear();
        StopFrameLoop();
        try { DockGlass.IsActive = false; } catch { }
        try { DockGlass.Dispose(); } catch { /* 窗口已销毁时忽略 */ }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);
            _hwndSource?.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private void OnSettingsServiceChanged(object? sender, AppSettings settings)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => ApplySettings(initial: false))); return; }
        ApplySettings(initial: false);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded) return;
        ApplyTheme(_settings.Current);
        UpdateVisualFrame();
        EnsureFrameLoop();
    }

    // ── 系统级行为：任务栏 / 全屏 / 工作区 ─────────────────────────

    private void ApplyTaskbarSetting(AppSettings s)
    {
        if (s.DockHideTaskbar) HideTaskbar();
        else RestoreTaskbar();
    }

    private void HideTaskbar()
    {
        if (_taskbarHiddenByUs) return;
        var hid = TaskbarVisibility.SetHidden(true);
        _taskbarHiddenByUs = hid > 0;
        if (_taskbarHiddenByUs) AppLogger.Info("Dock: Windows taskbar hidden by option (restored on exit).");
    }

    private void RestoreTaskbar()
    {
        if (!_taskbarHiddenByUs) return;
        TaskbarVisibility.SetHidden(false);
        _taskbarHiddenByUs = false;
        AppLogger.Info("Dock: Windows taskbar restored.");
    }

    private void KeepTaskbarHidden()
    {
        if (_taskbarHiddenByUs) TaskbarVisibility.SetHidden(true);
    }

    /// <summary>全屏应用 / 独占全屏 / 演示模式时收起 Dock（对应 MacDock 的全屏隐藏）。</summary>
    private bool ShouldHideForFullscreen()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastFullscreenProbe).TotalMilliseconds < 900) return _fullscreenHidden;
        _lastFullscreenProbe = now;
        var hide = false;
        try
        {
            if (SHQueryUserNotificationState(out var state) == 0) hide = state is 2 or 3 or 4;
        }
        catch { hide = false; }
        _fullscreenHidden = hide;
        return hide;
    }

    /// <summary>当前主屏工作区（物理像素；PerMonitorV2 下与 GetCursorPos 同一坐标系）。</summary>
    private RECT GetWorkAreaPixels()
    {
        try
        {
            if (SystemParametersInfoW(SPI_GETWORKAREA, 0, out var rect, 0)) return rect;
        }
        catch { /* 回退 Screen.WorkingArea */ }
        var wa = _screen.WorkingArea;
        return new RECT { Left = wa.Left, Top = wa.Top, Right = wa.Right, Bottom = wa.Bottom };
    }

    /// <summary>隐藏 / 恢复 Windows 主任务栏与副屏任务栏（只操作本次会话的显示状态，不结束 Explorer）。</summary>
    private static class TaskbarVisibility
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, System.Text.StringBuilder sb, int max);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        public static int SetHidden(bool hide)
        {
            var count = 0;
            try
            {
                EnumWindows((h, _) =>
                {
                    try
                    {
                        var sb = new System.Text.StringBuilder(64);
                        GetClassNameW(h, sb, sb.Capacity);
                        var cls = sb.ToString();
                        if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                        {
                            if (hide)
                            {
                                if (IsWindowVisible(h) && ShowWindow(h, 0)) count++;
                                else if (ShowWindow(h, 0)) count++;
                            }
                            else
                            {
                                ShowWindow(h, 5);
                                count++;
                            }
                        }
                    }
                    catch { /* 单个任务栏窗口失败不影响其他窗口 */ }
                    return true;
                }, IntPtr.Zero);
            }
            catch { /* 忽略 */ }
            return count;
        }
    }

    // ── 设置应用 ─────────────────────────────────────────────

    private void ApplySettings(bool initial)
    {
        if (!IsLoaded) return;
        var s = _settings.Current;

        _reduceMotion = s.ReduceMotion;
        var newIconSize = DockLayoutMath.NormalizeIconSize(s.DockIconSize);
        var newSpacing = DockLayoutMath.NormalizeSpacing(s.DockIconSpacing);
        var newBottomMargin = DockLayoutMath.NormalizeBottomMargin(s.DockBottomMargin);
        var layoutChanged = Math.Abs(newIconSize - _iconSize) > 0.01
            || Math.Abs(newSpacing - _spacing) > 0.01
            || Math.Abs(newBottomMargin - _bottomMargin) > 0.01;
        _iconSize = newIconSize;
        _spacing = newSpacing;
        _magnification = _reduceMotion ? 1.0 : DockLayoutMath.NormalizeMagnification(s.DockMagnification);
        _magRange = DockLayoutMath.NormalizeRange(s.DockMagnificationRange);
        _bottomMargin = newBottomMargin;
        _barHeight = _iconSize + 2.0 * BarPaddingY;
        _barRadius = Math.Clamp(Math.Round(_barHeight * 0.38), 16.0, 30.0);

        ApplyTaskbarSetting(s);
        PositionWindow(registerAppBar: !s.DockAutoHide && s.DockReserveSpace);
        ApplyTheme(s);
        if (layoutChanged) _itemsSignature = string.Empty; // 图标盒子 / 间距变了：强制重建图标视觉
        RefreshRunningApps();

        if (initial)
        {
            _shown = !s.DockAutoHide;
            _showTarget = _shown ? 1.0 : 0.0;
            _showProgress = _showTarget;
        }
        else if (!s.DockAutoHide)
        {
            if (!_shown)
            {
                _shown = true;
                _showTarget = 1.0;
            }
            _hideAt = DateTime.MaxValue;
        }
        else if (_shown)
        {
            _hideAt = DateTime.UtcNow.AddMilliseconds(HIDE_DELAY_MS);
        }

        if (_shown) ResumeGlass();
        EnsureFrameLoop();
        UpdateLayoutMetrics();
        UpdateVisualFrame();
    }

    private void PositionWindow(bool registerAppBar)
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        _screen = System.Windows.Forms.Screen.PrimaryScreen ?? (screens.Length > 0 ? screens[0] : _screen);
        _screenBounds = ScreenHelper.DpiBounds(_screen);
        _dpiScale = Math.Max(0.25, ScreenHelper.GetDpiScale(_screen));

        var maxScale = _reduceMotion ? 1.0 : _magnification;
        var height = DockLayoutMath.ComputeWindowHeight(_iconSize, maxScale, BarPaddingY, _bottomMargin) + 4.0;

        // 先摘掉上一次的底部 AppBar 再测工作区，否则连续调设置会把工作区一层层往上推。
        if (_appBarBottomReserved || _appBar.IsRegistered)
        {
            _appBar.Release();
            _appBarBottomReserved = false;
        }

        var work = GetWorkAreaPixels();
        var screenPx = _screen.Bounds;
        var bandBottomPx = _taskbarHiddenByUs ? screenPx.Bottom : work.Bottom;
        var leftPx = work.Left;
        var widthPx = Math.Max(1, work.Right - work.Left);
        double top;
        if (registerAppBar)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                _appBar.Attach(hwnd, AppBarReservation.EdgeBottom);
                // 只预留 Dock 实际显示的那一条（barHeight），不再把上下留白与放大空间也算进去。
                var reservePx = (int)Math.Ceiling(_barHeight * _dpiScale);
                _appBar.ReserveBottom(work.Left, bandBottomPx, widthPx, reservePx);
                _appBarBottomReserved = _appBar.IsRegistered;
                _lastAppBarHeightPx = reservePx;
            }
        }

        // 预留时让胶囊条正好占满预留带（底边贴住原工作区底部），应用窗口的最大化下沿停在胶囊上沿；
        // 不预留（自动隐藏 / 关闭“不被覆盖”选项）时保留底部留白，Dock 浮在应用上面。
        if (_appBarBottomReserved)
            top = bandBottomPx / _dpiScale - height + _bottomMargin;
        else
            top = bandBottomPx / _dpiScale - height;

        Left = leftPx / _dpiScale;
        Top = top;
        Width = Math.Max(120.0, widthPx / _dpiScale);
        Height = height;
    }

    private void ApplyTheme(AppSettings s)
    {
        var dark = IsDarkTheme();
        DockBackdrop.Background = new SolidColorBrush(dark
            ? Color.FromArgb(0xC4, 20, 20, 22)
            : Color.FromArgb(0xCA, 244, 244, 247));
        DockBackdrop.BorderBrush = new SolidColorBrush(dark
            ? Color.FromArgb(0x34, 255, 255, 255)
            : Color.FromArgb(0x28, 0, 0, 0));
        DockLabel.Background = new SolidColorBrush(dark
            ? Color.FromArgb(0xE6, 28, 28, 32)
            : Color.FromArgb(0xF2, 245, 245, 247));
        DockLabel.BorderBrush = new SolidColorBrush(dark
            ? Color.FromArgb(0x40, 255, 255, 255)
            : Color.FromArgb(0x30, 0, 0, 0));
        DockLabelText.Foreground = dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F));

        foreach (var visual in _visuals)
            visual.Dot.Fill = _theme.AccentBrush;
        foreach (var visual in _visuals)
            if (visual.Root.ContextMenu is ContextMenu menu)
                GlassMenuStyler.ApplyColors(menu, dark);

        try
        {
            _glassEnabled = GlassMode.IsEnabled(GlassMode.Normalize(s.LiquidGlassMode))
                && !PerformanceProfile.PreferReducedEffects;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (_glassEnabled && hwnd != IntPtr.Zero)
                _glassAllowed = DesktopBackdropCapture.ExcludeFromCapture(hwnd, true);
            else
            {
                _glassAllowed = false;
                if (hwnd != IntPtr.Zero) DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);
            }
            if (_glassEnabled)
            {
                // Dock 上主要读的是彩色图标：用菜单级的玻璃（更实、模糊更高），避免通透材质把图标压花。
                DockGlass.Material = GlassMaterials.Build(s, GlassSurfaceKind.Menu, dark ? 0x1C1C1Eu : 0xECECF0u);
                DockGlass.ResetFailure();
                DockGlass.CornerRadius = _barRadius;
            }
            DockGlass.IsActive = _glassEnabled && _glassAllowed && _shown;
        }
        catch
        {
            _glassEnabled = false;
            _glassAllowed = false;
            try { DockGlass.IsActive = false; } catch { }
        }
    }

    private bool IsDarkTheme()
    {
        try
        {
            if (_theme.TextPrimary is SolidColorBrush b)
            {
                var c = b.Color;
                return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 140.0;
            }
        }
        catch { }
        return true;
    }

    private void ResumeGlass()
    {
        if (_glassEnabled && _glassAllowed)
        {
            try { DockGlass.IsActive = true; } catch { }
        }
    }

    // ── 应用列表 / 图标 ─────────────────────────────────────

    private void RefreshRunningApps()
    {
        if (!IsLoaded) return;
        if (_dragCandidate || _dragActive) return; // 拖拽中不重建（图标视觉与捕获状态会失效），松手后下一轮再刷新
        try { _running = DockRunningApps.Enumerate(); }
        catch { _running = new List<RunningAppInfo>(); }

        var s = _settings.Current;
        var items = DockEntryBuilder.Build(s.DockPinnedApps, _running, s.DockShowRunningApps,
            s.DockRecentApps, s.DockShowRecents, 3);
        if (s.DockShowAppsEntry)
            items.Add(new DockAppItem("special:apps", null, "应用", false, false, IntPtr.Zero) { Kind = DockSlotKind.Apps });
        if (s.DockShowDownloads)
            items.Add(new DockAppItem("special:downloads", null, "下载", false, false, IntPtr.Zero) { Kind = DockSlotKind.Downloads });
        if (s.DockShowTrash)
            items.Add(new DockAppItem("special:trash", null, "回收站", false, false, IntPtr.Zero) { Kind = DockSlotKind.Trash });
        var signature = BuildSignature(items);
        if (signature == _itemsSignature) return;
        _itemsSignature = signature;
        RebuildItems(items);
    }

    private static string BuildSignature(List<DockAppItem> items)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var item in items)
        {
            sb.Append(item.Key).Append('\u001f')
                .Append(item.Name).Append('\u001f')
                .Append(item.IsRunning ? '1' : '0').Append('\u001f')
                .Append(item.WindowHandle.ToInt64()).Append('\u001f')
                .Append((int)item.Kind).Append('\u001f')
                .Append(item.Badge).Append('\u001f')
                .Append(item.Windows.Count).Append('\u001f');
            foreach (var w in item.Windows)
                sb.Append(w.Handle.ToInt64()).Append(':').Append(w.Badge).Append(':').Append(w.Title).Append('\u001f');
            sb.Append('\u001e');
        }
        return sb.ToString();
    }

    private void RebuildItems(List<DockAppItem> items)
    {
        foreach (var visual in _visuals) Stage.Children.Remove(visual.Root);
        _visuals.Clear();
        foreach (var glass in _menuGlasses) glass.Dispose();
        _menuGlasses.Clear();
        _items = items;

        var n = items.Count;
        _scales = new double[n];
        _targetScales = new double[n];
        _baseCenters = new double[n];
        _centers = new double[n];
        _bounceStart = new double[n];
        for (var i = 0; i < n; i++)
        {
            _scales[i] = 1.0;
            _targetScales[i] = 1.0;
            _bounceStart[i] = -1.0;
        }

        for (var i = 0; i < n; i++)
        {
            var item = items[i];
            var root = new Border
            {
                Width = _iconSize,
                Height = _iconSize,
                Background = Brushes.Transparent,
                RenderTransformOrigin = new Point(0.5, 1.0),
                Cursor = Cursors.Hand,
                Tag = item,
            };
            var scale = new ScaleTransform(1.0, 1.0);
            root.RenderTransform = scale;

            var content = new Grid { Width = _iconSize, Height = _iconSize, Background = Brushes.Transparent };
            var icon = item.Kind == DockSlotKind.App ? DockAppInfo.GetIcon(item.ExePath) : null;
            if (icon is not null)
            {
                content.Children.Add(new Image
                {
                    Source = icon,
                    Stretch = Stretch.Uniform,
                    IsHitTestVisible = false,
                    SnapsToDevicePixels = false,
                });
            }
            else if (item.Kind != DockSlotKind.App)
            {
                content.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(Math.Max(6.0, _iconSize * 0.22)),
                    Background = _theme.AccentBrush,
                    Opacity = 0.85,
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = item.Kind switch
                        {
                            DockSlotKind.Apps => "\uE71D",
                            DockSlotKind.Downloads => "\uE896",
                            DockSlotKind.Trash => "\uE74D",
                            _ => "\uE71D",
                        },
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        Foreground = Brushes.White,
                        FontSize = Math.Max(14.0, _iconSize * 0.46),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                });
            }
            else
            {
                content.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(Math.Max(6.0, _iconSize * 0.22)),
                    Background = _theme.AccentBrush,
                    Opacity = 0.85,
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = InitialOf(item.Name),
                        Foreground = Brushes.White,
                        FontSize = Math.Max(12.0, _iconSize * 0.4),
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                });
            }

            var dot = new Ellipse
            {
                Width = 4.5,
                Height = 4.5,
                Fill = _theme.AccentBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, -5.0),
                Visibility = item.IsRunning ? Visibility.Visible : Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            content.Children.Add(dot);

            if (item.Badge > 0 && _settings.Current.DockBadges)
            {
                content.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(4, 0, 4, 1),
                    MinWidth = 16,
                    Height = 16,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -4, -4, 0),
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = item.Badge > 999 ? "999+" : item.Badge.ToString(),
                        Foreground = Brushes.White,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                });
            }

            root.Child = content;
            root.MouseLeftButtonDown += OnIconMouseLeftButtonDown;
            root.MouseMove += OnIconMouseMove;
            root.MouseDown += OnIconMouseDown;
            root.MouseLeftButtonUp += OnIconMouseLeftButtonUp;
            root.ContextMenu = BuildContextMenu(item);

            Stage.Children.Add(root);
            _visuals.Add(new DockIconVisual { Root = root, Scale = scale, Dot = dot });
        }

        DockBackdrop.ContextMenu = BuildPlateMenu();
        UpdateLayoutMetrics();
        UpdateVisualFrame();
        EnsureFrameLoop();
    }

    private static string InitialOf(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) return "?";
        var first = char.ToUpperInvariant(trimmed[0]);
        return first.ToString();
    }

    private ContextMenu BuildContextMenu(DockAppItem item)
    {
        var menu = GlassMenuStyler.CreateMenu(_settings, IsDarkTheme(), out var menuGlass);
        _menuGlasses.Add(menuGlass);

        void Add(string header, Action action, string? gesture = null)
        {
            var mi = new MenuItem { Header = header };
            if (gesture is not null) mi.InputGestureText = gesture;
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }

        if (item.Kind != DockSlotKind.App)
        {
            switch (item.Kind)
            {
                case DockSlotKind.Apps:
                    Add("打开应用库", OpenAppsLibrary);
                    menu.Items.Add(new Separator());
                    Add("Dock 设置…", () => _openDockSettings?.Invoke());
                    break;
                case DockSlotKind.Downloads:
                    Add("打开下载文件夹", OpenDownloads);
                    Add("从 Dock 移除", () => _settings.Update(s => s.DockShowDownloads = false));
                    break;
                case DockSlotKind.Trash:
                    Add("打开回收站", OpenRecycleBin);
                    Add("清空回收站…", EmptyRecycleBin);
                    Add("从 Dock 移除", () => _settings.Update(s => s.DockShowTrash = false));
                    break;
            }
            return FinishMenu(menu);
        }

        var windows = item.Windows ?? Array.Empty<DockWindowInfo>();
        var shown = 0;
        foreach (var window in windows)
        {
            if (shown >= 12) break;
            var title = window.Title.Length > 48 ? window.Title[..47] + "…" : window.Title;
            var handle = window.Handle;
            var windowItem = new MenuItem { Header = string.IsNullOrWhiteSpace(title) ? item.Name : title };
            windowItem.Click += (_, _) => DockAppLauncher.ActivateWindow(handle);
            menu.Items.Add(windowItem);
            shown++;
        }
        if (windows.Count > 0) menu.Items.Add(new Separator());

        if (item.IsRunning)
        {
            Add("新建窗口", () => DockAppLauncher.NewWindow(item), "Shift+Click");
            var target = windows.FirstOrDefault(w => DockAppLauncher.IsForeground(w.Handle)) ?? windows.FirstOrDefault();
            if (target is not null)
                Add("关闭当前窗口…", () => ConfirmCloseWindow(item, target.Handle));
        }
        else if (!string.IsNullOrWhiteSpace(item.ExePath))
        {
            Add("打开", () => ActivateItem(item));
        }

        if (windows.Count >= 2)
        {
            Add("显示所有窗口", () => DockAppLauncher.ShowAll(windows));
            Add("最小化全部窗口", () => DockAppLauncher.MinimizeAll(windows));
        }

        if (!item.IsPinned && !item.IsRunning && item.IsRecent && !string.IsNullOrWhiteSpace(item.ExePath))
        {
            Add("从最近使用中移除", () => _settings.Update(s =>
            {
                s.DockRecentApps ??= new List<string>();
                s.DockRecentApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), item.ExePath, StringComparison.OrdinalIgnoreCase));
            }));
        }

        if (item.IsPinned)
        {
            Add("从 Dock 移除", () => _settings.Update(s =>
            {
                s.DockPinnedApps ??= new List<string>();
                s.DockPinnedApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), item.ExePath, StringComparison.OrdinalIgnoreCase));
            }));
        }
        else if (!string.IsNullOrWhiteSpace(item.ExePath))
        {
            Add("固定到 Dock", () => _settings.Update(s =>
            {
                var path = item.ExePath!;
                s.DockPinnedApps ??= new List<string>();
                s.DockRecentApps ??= new List<string>();
                s.DockRecentApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase));
                if (!s.DockPinnedApps.Any(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase)))
                    s.DockPinnedApps.Add(path);
            }));
        }

        if (!string.IsNullOrWhiteSpace(item.ExePath))
            Add("在资源管理器中显示", () => RevealInExplorer(item.ExePath));

        menu.Items.Add(new Separator());
        Add("Dock 设置…", () => _openDockSettings?.Invoke());

        if (item.IsRunning && windows.Count > 0)
        {
            menu.Items.Add(new Separator());
            Add($"退出 {item.Name}…", () => ConfirmQuitApp(item, windows));
        }

        return FinishMenu(menu);
    }

    private ContextMenu FinishMenu(ContextMenu menu)
    {
        menu.Opened += (_, _) => { _contextMenuOpen = true; HideHoverLabel(); };
        menu.Closed += (_, _) => { _contextMenuOpen = false; EnsureFrameLoop(); };
        return menu;
    }

    /// <summary>Dock 背景（图标之间 / 空白板面）的右键菜单：自动隐藏、最近应用、应用库、设置入口等。</summary>
    private ContextMenu BuildPlateMenu()
    {
        var menu = GlassMenuStyler.CreateMenu(_settings, IsDarkTheme(), out var menuGlass);
        _menuGlasses.Add(menuGlass);
        var current = _settings.Current;

        var auto = new MenuItem { Header = current.DockAutoHide ? "关闭自动隐藏" : "开启自动隐藏" };
        auto.Click += (_, _) => _settings.Update(s => s.DockAutoHide = !s.DockAutoHide);
        menu.Items.Add(auto);
        menu.Items.Add(new Separator());

        void Check(string header, Func<AppSettings, bool> get, Action<AppSettings> flip)
        {
            var mi = new MenuItem { Header = header, IsCheckable = true, IsChecked = get(_settings.Current) };
            mi.Click += (_, _) => _settings.Update(s => flip(s));
            menu.Items.Add(mi);
        }

        Check("显示最近使用的应用", s => s.DockShowRecents, s => s.DockShowRecents = !s.DockShowRecents);
        Check("显示「应用」入口", s => s.DockShowAppsEntry, s => s.DockShowAppsEntry = !s.DockShowAppsEntry);
        Check("显示下载文件夹", s => s.DockShowDownloads, s => s.DockShowDownloads = !s.DockShowDownloads);
        Check("显示回收站", s => s.DockShowTrash, s => s.DockShowTrash = !s.DockShowTrash);
        Check("显示未读徽标", s => s.DockBadges, s => s.DockBadges = !s.DockBadges);
        Check("隐藏 Windows 任务栏", s => s.DockHideTaskbar, s => s.DockHideTaskbar = !s.DockHideTaskbar);

        menu.Items.Add(new Separator());
        var apps = new MenuItem { Header = "应用库…" };
        apps.Click += (_, _) => OpenAppsLibrary();
        menu.Items.Add(apps);
        var settings = new MenuItem { Header = "Dock 设置…" };
        settings.Click += (_, _) => _openDockSettings?.Invoke();
        menu.Items.Add(settings);

        return FinishMenu(menu);
    }

    private void ConfirmCloseWindow(DockAppItem item, IntPtr handle)
    {
        var result = MessageBox.Show(
            $"关闭「{item.Name}」的这个窗口？\n\n将向窗口发送正常关闭请求（等价于点关闭按钮），不会强制结束进程。",
            "WinIslands Dock", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes) DockAppLauncher.CloseWindow(handle);
    }

    private void ConfirmQuitApp(DockAppItem item, IReadOnlyList<DockWindowInfo> windows)
    {
        var result = MessageBox.Show(
            $"退出「{item.Name}」？\n\n将向它的 {windows.Count} 个窗口发送正常关闭请求；不会强制结束进程。",
            "WinIslands Dock", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes) DockAppLauncher.CloseAll(windows);
    }

    private void OpenDownloads()
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch { /* 忽略 */ }
    }

    private static void OpenRecycleBin()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder")
            {
                UseShellExecute = true,
            });
        }
        catch { /* 忽略 */ }
    }

    private void EmptyRecycleBin()
    {
        var result = MessageBox.Show("确定要清空回收站吗？此操作不可撤销。", "WinIslands Dock",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;
        try { SHEmptyRecycleBinW(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); }
        catch { /* 忽略 */ }
    }

    private void OpenAppsLibrary()
    {
        try
        {
            if (_appsWindow is { IsLoaded: true })
            {
                _appsWindow.Activate();
                return;
            }
            var window = new DockAppsWindow(_settings, _theme);
            _appsWindow = window;
            window.Closed += (_, _) => { if (ReferenceEquals(_appsWindow, window)) _appsWindow = null; };
            window.Show();
        }
        catch (Exception ex) { AppLogger.Error("Open dock apps library failed", ex); }
    }

    private static void RevealInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            });
        }
        catch { /* 忽略 */ }
    }

    // ── 点击 / 启动 / 拖拽 ─────────────────────────────────────

    private void OnIconMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if (sender is not FrameworkElement { Tag: DockAppItem item }) return;
        e.Handled = true;
        if (item.Kind != DockSlotKind.App) return;
        if (DockAppLauncher.NewWindow(item)) { RememberRecent(item); ScheduleRefresh(900); }
    }

    private void OnIconMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (sender is not Border { Tag: DockAppItem item } root) return;
        _dragCandidate = false;
        _dragActive = false;
        _dragIndex = -1;
        _dragTarget = -1;
        _dragRoot = null;
        if (item.Kind != DockSlotKind.App || !item.IsPinned) return;
        var index = _items.FindIndex(x => string.Equals(x.Key, item.Key, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        _dragCandidate = true;
        _dragIndex = index;
        _dragStart = e.GetPosition(this);
        _dragRoot = root;
    }

    private void OnIconMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DockAppItem item }) return;
        if (e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        if (_dragActive)
        {
            FinishDrag();
            return;
        }
        _dragCandidate = false;
        ActivateItem(item, Keyboard.Modifiers);
    }

    private void OnIconMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragCandidate || _dragIndex < 0 || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(this);
        if (!_dragActive)
        {
            if (Math.Abs(pos.X - _dragStart.X) <= 8 && Math.Abs(pos.Y - _dragStart.Y) <= 8) return;
            _dragActive = true;
            _dragOutside = false;
            _dragRoot?.CaptureMouse();
            if (_dragRoot is not null) Panel.SetZIndex(_dragRoot, 99);
            EnsureFrameLoop();
        }
        _dragOutside = pos.Y < _dockHitRect.Top - 60 || pos.X < _dockHitRect.Left - 60
            || pos.X > _dockHitRect.Right + 60 || pos.Y > WindowHeight + 60;
        _dragTarget = _dragIndex;
        var nearest = double.MaxValue;
        for (var i = 0; i < _items.Count && i < _centers.Length; i++)
        {
            if (!_items[i].IsPinned || _items[i].Kind != DockSlotKind.App) continue;
            var d = Math.Abs(pos.X - _centers[i]);
            if (d < nearest) { nearest = d; _dragTarget = i; }
        }
        UpdateVisualFrame();
    }

    private void FinishDrag()
    {
        var root = _dragRoot;
        try { root?.ReleaseMouseCapture(); } catch { /* 已释放 */ }
        var fromIndex = _dragIndex;
        var targetIndex = _dragTarget;
        var outside = _dragOutside;
        _dragActive = false;
        _dragCandidate = false;
        _dragIndex = -1;
        _dragTarget = -1;
        _dragRoot = null;
        _dragOutside = false;
        if (root is not null)
        {
            Panel.SetZIndex(root, 0);
            root.Opacity = 1.0;
        }
        if (fromIndex < 0 || fromIndex >= _items.Count) { UpdateVisualFrame(); return; }
        var moved = _items[fromIndex];
        var path = moved.ExePath;
        if (string.IsNullOrWhiteSpace(path)) { UpdateVisualFrame(); return; }

        var pinnedOrder = new List<string>();
        foreach (var it in _items)
            if (it.IsPinned && it.Kind == DockSlotKind.App && !string.IsNullOrWhiteSpace(it.ExePath))
                pinnedOrder.Add(it.ExePath!);

        var fromPinned = -1;
        for (var i = 0; i < pinnedOrder.Count; i++)
            if (string.Equals(pinnedOrder[i], path, StringComparison.OrdinalIgnoreCase)) { fromPinned = i; break; }
        if (fromPinned < 0) { UpdateVisualFrame(); return; }

        if (outside)
        {
            _settings.Update(s =>
            {
                s.DockPinnedApps ??= new List<string>();
                s.DockPinnedApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase));
            });
            return;
        }

        var toPinned = fromPinned;
        if (targetIndex >= 0 && targetIndex < _items.Count)
        {
            var targetPath = _items[targetIndex].ExePath;
            for (var i = 0; i < pinnedOrder.Count; i++)
                if (string.Equals(pinnedOrder[i], targetPath, StringComparison.OrdinalIgnoreCase)) { toPinned = i; break; }
        }
        if (toPinned != fromPinned)
        {
            pinnedOrder.RemoveAt(fromPinned);
            pinnedOrder.Insert(Math.Clamp(toPinned, 0, pinnedOrder.Count), path);
            _settings.Update(s =>
            {
                var rest = (s.DockPinnedApps ?? new List<string>())
                    .Where(p => !string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var merged = new List<string>(pinnedOrder);
                foreach (var p in rest)
                    if (!merged.Any(m => string.Equals(m, p, StringComparison.OrdinalIgnoreCase))) merged.Add(p);
                s.DockPinnedApps = merged;
            });
            return;
        }
        UpdateVisualFrame();
    }

    private void ActivateItem(DockAppItem item, ModifierKeys modifiers = ModifierKeys.None)
    {
        switch (item.Kind)
        {
            case DockSlotKind.Apps: OpenAppsLibrary(); return;
            case DockSlotKind.Downloads: OpenDownloads(); return;
            case DockSlotKind.Trash: OpenRecycleBin(); return;
        }

        DockAppItem current = item;
        try
        {
            var s = _settings.Current;
            var fresh = DockEntryBuilder.Build(s.DockPinnedApps, DockRunningApps.Enumerate(), s.DockShowRunningApps,
                s.DockRecentApps, s.DockShowRecents, 3);
            current = fresh.FirstOrDefault(x => string.Equals(x.ExePath, item.ExePath, StringComparison.OrdinalIgnoreCase)) ?? item;
        }
        catch { /* 使用缓存的条目 */ }

        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            if (DockAppLauncher.NewWindow(current))
            {
                RememberRecent(current);
                ScheduleRefresh(900);
            }
            return;
        }
        if ((modifiers & ModifierKeys.Alt) != 0 && current.IsRunning)
        {
            DockAppLauncher.MinimizeAll(current.Windows);
            return;
        }

        var wasRunning = current.IsRunning;
        var handled = DockAppLauncher.ActivateOrLaunch(current);
        if (!handled) return;
        RememberRecent(current);
        if (!wasRunning)
        {
            var index = _items.FindIndex(x => string.Equals(x.ExePath, current.ExePath, StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && index < _bounceStart.Length)
            {
                _bounceStart[index] = _clock.Elapsed.TotalSeconds;
                EnsureFrameLoop();
            }
        }
        ScheduleRefresh(wasRunning ? 180 : 900);
    }

    private void RememberRecent(DockAppItem item)
    {
        if (item.Kind != DockSlotKind.App || item.IsPinned || string.IsNullOrWhiteSpace(item.ExePath)) return;
        var path = item.ExePath!;
        var current = _settings.Current.DockRecentApps;
        if (current is { Count: > 0 }
            && string.Equals((current[0] ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase))
            return;
        _settings.Update(s =>
        {
            s.DockRecentApps ??= new List<string>();
            s.DockRecentApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase));
            s.DockRecentApps.Insert(0, path);
            if (s.DockRecentApps.Count > 3) s.DockRecentApps.RemoveRange(3, s.DockRecentApps.Count - 3);
            s.DockPinnedApps ??= new List<string>();
            s.DockPinnedApps.RemoveAll(p => string.Equals((p ?? string.Empty).Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase));
        });
    }

    private void ScheduleRefresh(int delayMs)
    {
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await System.Threading.Tasks.Task.Delay(delayMs);
            RefreshRunningApps();
        }, DispatcherPriority.Background);
    }

    // ── 指针 / 自动隐藏 ─────────────────────────────────────

    private void OnStageMouseMove(object sender, MouseEventArgs e)
    {
        if (!_shown) return;
        _pointerInside = true;
        var pos = e.GetPosition(this);
        _pointerX = pos.X;
        _pointerY = pos.Y;
        _hideAt = DateTime.MaxValue;
        UpdateHoverLabel();
        EnsureFrameLoop();
    }

    private void OnStageMouseLeave(object sender, MouseEventArgs e)
    {
        _pointerInside = false;
        _pointerX = double.NaN;
        _pointerY = double.NaN;
        HideHoverLabel();
        EnsureFrameLoop();
    }

    private void OnPollTick()
    {
        if (!IsLoaded) return;
        var s = _settings.Current;
        if (!s.DockEnabled) return;

        // 全屏应用 / 独占全屏 / 演示模式时收起；退出后按自动隐藏或常驻规则恢复。
        if (ShouldHideForFullscreen())
        {
            if (_shown) HideDockByAuto();
            return;
        }

        if (!GetCursorPos(out var cursor)) return;

        if (!s.DockAutoHide)
        {
            if (!_shown)
            {
                _shown = true;
                _showTarget = 1.0;
                ResumeGlass();
                EnsureFrameLoop();
            }
            _hideAt = DateTime.MaxValue;
            return;
        }

        if (!_shown)
        {
            if (IsInBottomHotZone(cursor)) ShowDock();
            return;
        }

        // 指针停在屏幕底边热区、或右键菜单还开着时保持滑出状态
        // （否则会自动隐藏后又被热区唤出，来回抖动）。
        var over = _pointerInside || IsInBottomHotZone(cursor) || _contextMenuOpen;
        if (!over)
        {
            try
            {
                var local = PointFromScreen(new Point(cursor.X, cursor.Y));
                over = IsPointOverDockVisual(local);
            }
            catch { over = false; }
        }
        if (over)
        {
            _hideAt = DateTime.MaxValue;
            return;
        }

        if (_hideAt == DateTime.MaxValue) _hideAt = DateTime.UtcNow.AddMilliseconds(HIDE_DELAY_MS);
        else if (DateTime.UtcNow >= _hideAt) HideDockByAuto();
    }

    private bool IsInBottomHotZone(POINT cursor)
    {
        var b = _screen.Bounds;
        var zone = Math.Max(2, (int)Math.Ceiling(HOT_ZONE_PX * _dpiScale));
        return cursor.Y >= b.Bottom - zone && cursor.Y <= b.Bottom + 1
            && cursor.X >= b.Left && cursor.X <= b.Right;
    }

    private void ShowDock()
    {
        if (_shown) return;
        _shown = true;
        _showTarget = 1.0;
        _hideAt = DateTime.MaxValue;
        _pointerInside = false;
        _pointerX = double.NaN;
        ResumeGlass();
        EnsureFrameLoop();
        KeepAboveTaskbar();
    }

    private void HideDockByAuto()
    {
        if (!_shown) return;
        _shown = false;
        _showTarget = 0.0;
        _hideAt = DateTime.MaxValue;
        _pointerInside = false;
        _pointerX = double.NaN;
        EnsureFrameLoop();
    }

    // ── 每帧布局 ─────────────────────────────────────────────

    private void UpdateLayoutMetrics()
    {
        var w = WindowWidth;
        _baseCenters = DockLayoutMath.ComputeBaseCenters(_items.Count, w, _iconSize, _spacing);
    }

    private double WindowWidth => double.IsFinite(Width) && Width > 0 ? Width : Math.Max(1.0, ActualWidth);
    private double WindowHeight => double.IsFinite(Height) && Height > 0 ? Height : Math.Max(1.0, ActualHeight);

    private void EnsureFrameLoop()
    {
        if (_frameHooked || !IsLoaded) return;
        _frameHooked = true;
        _lastFrameSeconds = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopFrameLoop()
    {
        if (!_frameHooked) return;
        _frameHooked = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _lastFrameSeconds;
        _lastFrameSeconds = now;
        if (dt <= 0) return;
        if (dt > 0.08) dt = 0.08;

        var moving = false;

        // 自动隐藏 / 常驻切换的滑入滑出
        if (Math.Abs(_showProgress - _showTarget) > 0.0005)
        {
            var kShow = 1.0 - Math.Exp(-dt * 16.0);
            _showProgress += (_showTarget - _showProgress) * kShow;
            if (Math.Abs(_showProgress - _showTarget) <= 0.002) _showProgress = _showTarget;
            moving = true;
        }
        if (_showProgress <= 0.002 && _showTarget <= 0.0 && DockGlass.IsActive)
        {
            try { DockGlass.IsActive = false; } catch { }
        }

        var n = _visuals.Count;
        if (n > 0)
        {
            var hoverActive = _shown && _pointerInside && _showProgress > 0.35
                && double.IsFinite(_pointerX) && !_reduceMotion && _magnification > 1.0001;
            if (hoverActive)
            {
                if (_baseCenters.Length != n)
                    _baseCenters = DockLayoutMath.ComputeBaseCenters(n, WindowWidth, _iconSize, _spacing);
                _targetScales = DockLayoutMath.ComputeScaleTargets(_baseCenters, _pointerX, _magRange, _magnification);
            }
            else
            {
                for (var i = 0; i < n; i++) _targetScales[i] = 1.0;
            }

            var k = 1.0 - Math.Exp(-dt * 16.0);
            for (var i = 0; i < n; i++)
            {
                var delta = _targetScales[i] - _scales[i];
                if (Math.Abs(delta) > 0.0008)
                {
                    _scales[i] += delta * k;
                    moving = true;
                }
                else _scales[i] = _targetScales[i];

                if (_bounceStart[i] >= 0.0)
                {
                    if (now - _bounceStart[i] < 0.66) moving = true;
                    else _bounceStart[i] = -1.0;
                }
            }
        }

        UpdateVisualFrame();
        if (!moving) StopFrameLoop();
    }

    private void UpdateVisualFrame()
    {
        var n = _visuals.Count;
        var windowWidth = WindowWidth;
        var windowHeight = WindowHeight;

        // 隐藏时整条向下滑出窗口，同时淡出（透明区域同时由 WM_NCHITTEST 穿透）。
        var slide = (1.0 - _showProgress) * (_barHeight + _bottomMargin + 8.0);
        StageTranslate.Y = slide;
        Root.Opacity = _showProgress;
        Root.IsHitTestVisible = _shown && _showProgress > 0.15;

        if (n == 0)
        {
            DockBackdrop.Visibility = Visibility.Collapsed;
            _dockHitRect = Rect.Empty;
            return;
        }

        DockBackdrop.Visibility = Visibility.Visible;

        var barWidth = DockLayoutMath.ComputeBarWidth(_scales, _iconSize, _spacing);
        var barLeft = (windowWidth - barWidth) / 2.0;
        var barTop = windowHeight - _bottomMargin - _barHeight;
        var baseline = barTop + _barHeight - BarPaddingY - 1.0;
        _dockHitRect = new Rect(barLeft, barTop, barWidth, _barHeight);

        Canvas.SetLeft(DockBackdrop, barLeft);
        Canvas.SetTop(DockBackdrop, barTop);
        DockBackdrop.Width = barWidth;
        DockBackdrop.Height = _barHeight;
        DockBackdrop.CornerRadius = new CornerRadius(_barRadius);
        if (_glassEnabled) DockGlass.CornerRadius = _barRadius;

        _centers = DockLayoutMath.ComputeCenters(_scales, barLeft, _iconSize, _spacing);
        var now = _clock.Elapsed.TotalSeconds;
        for (var i = 0; i < n; i++)
        {
            var v = _visuals[i];
            if (_dragActive && i == _dragIndex)
            {
                // 拖拽中的固定图标跟随指针、放大一点，方便判断落点。
                var pointer = Mouse.GetPosition(this);
                const double dragScale = 1.16;
                v.Scale.ScaleX = v.Scale.ScaleY = dragScale;
                Canvas.SetLeft(v.Root, pointer.X - _iconSize / 2.0);
                Canvas.SetTop(v.Root, pointer.Y - _iconSize + _iconSize * dragScale / 2.0);
                v.Root.Opacity = _dragOutside ? 0.45 : 1.0;
                continue;
            }
            var bounce = 0.0;
            var bs = _bounceStart[i];
            if (bs >= 0.0)
            {
                var t = now - bs;
                const double duration = 0.62;
                if (t >= 0.0 && t < duration)
                {
                    var arcs = 2.0;
                    bounce = Math.Abs(Math.Sin(Math.PI * t * arcs / duration)) * 14.0 * (1.0 - t / duration);
                }
            }

            Canvas.SetLeft(v.Root, _centers[i] - _iconSize / 2.0);
            Canvas.SetTop(v.Root, baseline - _iconSize - bounce);
            v.Scale.ScaleX = v.Scale.ScaleY = _scales[i];
            if (i < _items.Count)
                v.Dot.Visibility = _items[i].IsRunning ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateHoverLabel();
    }

    /// <summary>鼠标悬停在图标上时，在图标上方显示应用名称（macOS Dock 风格的气泡标签）。</summary>
    private void UpdateHoverLabel()
    {
        if (DockLabel is null) return;
        if (!_shown || !_pointerInside || _showProgress < 0.35 || _dragActive || _contextMenuOpen
            || double.IsNaN(_pointerX) || double.IsNaN(_pointerY))
        {
            HideHoverLabel();
            return;
        }

        var baseline = _dockHitRect.Top + _barHeight - BarPaddingY - 1.0;
        var n = Math.Min(_visuals.Count, _items.Count);
        var index = -1;
        var best = double.MaxValue;
        for (var i = 0; i < n; i++)
        {
            var scale = i < _scales.Length ? _scales[i] : 1.0;
            var half = _iconSize * scale / 2.0 + 2.0;
            var top = baseline - _iconSize * scale - 2.0;
            if (_pointerX < _centers[i] - half || _pointerX > _centers[i] + half) continue;
            if (_pointerY < top || _pointerY > _dockHitRect.Bottom) continue;
            var distance = Math.Abs(_pointerX - _centers[i]);
            if (distance < best) { best = distance; index = i; }
        }
        if (index < 0 || index >= _items.Count) { HideHoverLabel(); return; }

        // 拖拽中的图标不显示名称气泡。
        if (index == _dragIndex) { HideHoverLabel(); return; }

        var name = string.IsNullOrWhiteSpace(_items[index].Name) ? "?" : _items[index].Name;
        if (DockLabelText.Text != name) DockLabelText.Text = name;
        _hoverLabelIndex = index;
        DockLabel.Visibility = Visibility.Visible;
        DockLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var labelWidth = DockLabel.DesiredSize.Width;
        var labelHeight = DockLabel.DesiredSize.Height;
        if (!(labelWidth > 0) || !(labelHeight > 0)) return;

        var scaleHere = index < _scales.Length ? _scales[index] : 1.0;
        var iconTop = baseline - _iconSize * scaleHere;
        var left = Math.Clamp(_centers[index] - labelWidth / 2.0, 4.0, Math.Max(4.0, WindowWidth - labelWidth - 4.0));
        Canvas.SetLeft(DockLabel, left);
        Canvas.SetTop(DockLabel, Math.Max(2.0, iconTop - labelHeight - 6.0));
    }

    private void HideHoverLabel()
    {
        _hoverLabelIndex = -1;
        if (DockLabel is not null && DockLabel.Visibility != Visibility.Collapsed)
            DockLabel.Visibility = Visibility.Collapsed;
    }

    /// <summary>判断窗口内坐标是否落在程序坞（胶囊或任一放大后的图标）上。</summary>
    private bool IsPointOverDockVisual(Point local)
    {
        if (!_shown || _showProgress < 0.06) return false;
        var slide = (1.0 - _showProgress) * (_barHeight + _bottomMargin + 8.0);
        var p = new Point(local.X, local.Y - slide);
        if (_dockHitRect.Contains(p)) return true;
        for (var i = 0; i < _visuals.Count && i < _centers.Length; i++)
        {
            var size = _iconSize * _scales[i];
            var rect = new Rect(_centers[i] - size / 2.0 - 2.0,
                (_dockHitRect.Top + _barHeight - BarPaddingY - 1.0) - size - 2.0,
                size + 4.0, size + 4.0);
            if (rect.Contains(p)) return true;
        }
        return false;
    }

    // ── Win32：点击穿透 + 不抢焦点 ───────────────────────────

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCHITTEST)
        {
            try
            {
                var x = (short)(lParam.ToInt64() & 0xFFFF);
                var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                var local = PointFromScreen(new Point(x, y));
                handled = true;
                return IsPointOverDockVisual(local) ? (IntPtr)HTCLIENT : (IntPtr)HTTRANSPARENT;
            }
            catch
            {
                handled = true;
                return (IntPtr)HTTRANSPARENT;
            }
        }
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)MA_NOACTIVATE;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// 任务栏同样在 topmost 层里且经常比新窗口更靠前；把 Dock 重新提到 topmost 顶部，
    /// 才能像 MacDock 一样真正覆盖在任务栏之上（只改 Z 序，不激活、不移动、不改尺寸）。
    /// </summary>
    private void KeepAboveTaskbar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        catch { /* 忽略 */ }
    }

    private const uint SPI_GETWORKAREA = 0x0030;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, out RECT pvParam, uint fWinIni);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint uFlags);
}
