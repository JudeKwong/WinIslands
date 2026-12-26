using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinIslands.Glass;
using WinIslands.Services;
using Color = System.Windows.Media.Color;

namespace WinIslands.UI;

/// <summary>菜单栏菜单项需要的宿主回调（由 App 接线）。</summary>
public sealed class MenuBarActions
{
    public Action? OpenSettings { get; init; }
    public Action? OpenDockSettings { get; init; }
    public Action? OpenMenuBarSettings { get; init; }
    public Action? OpenPluginSettings { get; init; }
    public Action? OpenAbout { get; init; }
    public Action? ToggleIslandVisibility { get; init; }
    public Action? ToggleDockEnabled { get; init; }
    public Action? ToggleMenuBarEnabled { get; init; }
    public Action? CheckForUpdates { get; init; }
    public Action? ExitApplication { get; init; }
    public Func<bool>? IsIslandVisible { get; init; }
    /// <summary>主屏灵动岛卡片当前的屏幕形状（矩形 + 圆角半径，DIP）；用于实时挖出紧贴圆角的菜单栏缺口。返回 null 表示岛不显示在菜单栏上。</summary>
    public Func<IslandCardShape?>? GetIslandCard { get; init; }
}

/// <summary>
/// macOS 风格顶部菜单栏（参考 MacDock 的 MenuBar）：一条横跨主屏顶部的置顶不抢焦点窗口。
/// 左侧是 WinIslands 菜单与 文件 / 显示 / 帮助（真实可用：打开设置、切换 Dock 与灵动岛等），
/// 右侧是状态区：电量、网络、日期、时间。作为 Windows AppBar 注册后，最大化窗口会把工作区
/// 让到菜单栏下方；全屏应用 / 演示模式时自动隐藏。
/// </summary>
public partial class MenuBarWindow : Window
{
    /// <summary>AppBar 预留的顶部工作区发生变化（例如用户在设置里改了菜单栏高度）时触发，
    /// 宿主据此重新定位灵动岛等按工作区摆放的窗口。</summary>
    public event EventHandler? WorkAreaChanged;

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int HTCLIENT = 1;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;

    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private readonly MenuBarActions _actions;
    private System.Windows.Forms.Screen _screen;
    private HwndSource? _hwndSource;
    private readonly AppBarReservation _appBar = new();
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _fullscreenTimer;
    private readonly DispatcherTimer _foregroundTimer;
    private readonly DispatcherTimer _gapTimer;
    private readonly DispatcherTimer _menuHoverTimer;

    private ContextMenu? _appMenu;
    private readonly List<ContextMenu> _menus = new();
    private readonly List<MenuGlass> _menuGlasses = new();
    private readonly List<ContextMenu> _dynamicMenus = new();
    private readonly List<MenuGlass> _dynamicGlasses = new();
    private IntPtr _foregroundHwnd;
    private string? _foregroundExe;
    private Brush _textBrush = Brushes.White;
    private MenuItem? _miIsland;
    private MenuItem? _miDock;
    private MenuItem? _miMenuBar;
    private bool _hasBattery;
    private int _batteryPercent = -1;
    private bool _batteryCharging;
    private bool _networkAvailable = true;
    private bool _hiddenForFullscreen;
    private bool _glassEnabled;
    private bool _glassAllowed;
    private double _gapLeft;
    private double _gapWidth;
    private IslandCardShape? _islandShape;
    private Geometry? _notchHole;
    private ContextMenu? _activeMenu;
    private Button? _activeMenuAnchor;

    public MenuBarWindow(SettingsService settings, ThemeService theme, MenuBarActions actions)
    {
        _settings = settings;
        _theme = theme;
        _actions = actions;
        _screen = System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens[0];
        InitializeComponent();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _statusTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1500) };
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreenState();
        _foregroundTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _foregroundTimer.Tick += (_, _) => RefreshForegroundApp(force: false);
        // 不再挂 CompositionTarget.Rendering：改用两个轻量计时器，避免每帧抢渲染线程。
        _gapTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        _gapTimer.Tick += (_, _) => UpdateIslandGap(force: false);
        _menuHoverTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
        _menuHoverTimer.Tick += (_, _) => TrackOpenMenuHover();

        BuildMenus();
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
        _settings.Changed += OnSettingsChanged;
        _theme.ThemeChanged += OnThemeChanged;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) _appBar.Attach(hwnd);

        ApplySettings();
        UpdateClock();
        UpdateStatus();
        UpdateFullscreenState();
        _clockTimer.Start();
        _statusTimer.Start();
        _fullscreenTimer.Start();
        _foregroundTimer.Start();
        RefreshForegroundApp(force: true);
        _gapTimer.Start();
        _menuHoverTimer.Start();
        UpdateIslandGap(force: true);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _clockTimer.Stop();
        _statusTimer.Stop();
        _fullscreenTimer.Stop();
        _foregroundTimer.Stop();
        _gapTimer.Stop();
        _menuHoverTimer.Stop();
        _settings.Changed -= OnSettingsChanged;
        _theme.ThemeChanged -= OnThemeChanged;
        foreach (var glass in _menuGlasses) glass.Dispose();
        _menuGlasses.Clear();
        try { BarGlass.IsActive = false; } catch { }
        try { BarGlass.Dispose(); } catch { }
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) DesktopBackdropCapture.ExcludeFromCapture(hwnd, false);
        }
        catch { }
        _appBar.Dispose();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(ApplySettings)); return; }
        ApplySettings();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded) return;
        ApplyTheme(_settings.Current);
        RefreshForegroundApp(force: true);
    }

    // ── 设置应用 ─────────────────────────────────────────────

    private void ApplySettings()
    {
        if (!IsLoaded) return;
        var s = _settings.Current;
        var height = double.IsFinite(s.MenuBarHeight) ? Math.Clamp(s.MenuBarHeight, 22.0, 40.0) : 28.0;
        var oldHeight = Height;
        var oldWidth = Width;

        _screen = System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens[0];
        var bounds = ScreenHelper.DpiBounds(_screen);
        var dpi = Math.Max(0.25, ScreenHelper.GetDpiScale(_screen));

        Left = bounds.Left;
        Top = bounds.Top;
        Width = Math.Max(200.0, bounds.Width);
        Height = height;

        var pixel = _screen.Bounds;
        _appBar.Reserve(pixel.Left, pixel.Top, pixel.Width, (int)Math.Ceiling(height * dpi));
        if (Math.Abs(oldHeight - height) > 0.01 || Math.Abs(oldWidth - Width) > 0.01)
            Dispatcher.BeginInvoke(new Action(() => WorkAreaChanged?.Invoke(this, EventArgs.Empty)),
                DispatcherPriority.Loaded);

        ApplyTheme(s);

        BtnClock.Visibility = s.MenuBarShowClock ? Visibility.Visible : Visibility.Collapsed;
        BtnDate.Visibility = s.MenuBarShowDate ? Visibility.Visible : Visibility.Collapsed;
        ApplyStatusVisibility();
        UpdateClock();
        RefreshForegroundApp(force: true);
        UpdateIslandGap(force: true);
    }

    private void ApplyTheme(AppSettings s)
    {
        var dark = IsDarkTheme();
        if (s.MenuBarTransparent)
        {
            // 全透明：没有底板、没有描边、没有玻璃层，只留下菜单文字与状态项浮在桌面上。
            BarRoot.Background = Brushes.Transparent;
            BarRoot.BorderBrush = Brushes.Transparent;
        }
        else
        {
            var alpha = s.MenuBarSolid ? (byte)255 : (byte)Math.Round(Math.Clamp(s.MenuBarOpacity, 0.2, 1.0) * 255);
            Color bg = dark ? Color.FromArgb(alpha, 22, 22, 24) : Color.FromArgb(alpha, 245, 245, 247);
            BarRoot.Background = new SolidColorBrush(bg);
            BarRoot.BorderBrush = new SolidColorBrush(dark
                ? Color.FromArgb(0x26, 255, 255, 255)
                : Color.FromArgb(0x22, 0, 0, 0));
        }

        var text = dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F));
        TxtClock.Foreground = text;
        TxtDate.Foreground = text;
        TxtBattery.Foreground = text;
        TxtNetwork.Foreground = text;
        TxtActiveApp.Foreground = text;
        BtnBackgroundApps.Foreground = text;
        BtnBattery.Foreground = text;
        BtnNetwork.Foreground = text;
        BtnSearch.Foreground = text;
        BtnControlCenter.Foreground = text;
        BtnDate.Foreground = text;
        BtnClock.Foreground = text;
        _textBrush = text;
        foreach (var menu in _menus) GlassMenuStyler.ApplyColors(menu, dark);

        // 与 Dock / 灵动岛同一套液态玻璃：先排除出屏幕捕获，图层才抓得到背后的桌面。
        // 「全透明」开启时不启用玻璃（否则就不透明了）；关闭全透明后，抓屏不可用 / 玻璃关闭 / 低性能画像时保留上面的半透明 / 纯色底板。
        try
        {
            _glassEnabled = GlassMode.IsEnabled(GlassMode.Normalize(s.LiquidGlassMode))
                && !PerformanceProfile.PreferReducedEffects
                && !s.MenuBarTransparent;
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
                // 菜单栏是文字表面：用 Menu 级材质（更实、更糊），保证任何壁纸上的可读性。
                BarGlass.Material = GlassMaterials.Build(s, GlassSurfaceKind.Menu, dark ? 0x1C1C1Eu : 0xECECF0u);
                BarGlass.ResetFailure();
                BarGlass.CornerRadius = 0;
            }
            BarGlass.IsActive = _glassEnabled && _glassAllowed && !_hiddenForFullscreen;
        }
        catch
        {
            _glassEnabled = false;
            _glassAllowed = false;
            try { BarGlass.IsActive = false; } catch { }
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

    // ── 状态区 ─────────────────────────────────────────────

    private void UpdateClock()
    {
        if (TxtClock is null) return;
        var now = DateTime.Now;
        var zh = (Localization.CurrentLanguage ?? "zh-CN").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        TxtClock.Text = now.ToString("HH:mm");
        TxtDate.Text = zh
            ? now.ToString("M月d日 ddd")
            : now.ToString("ddd, MMM d");
    }

    private void UpdateStatus()
    {
        if (!IsLoaded) return;
        // 网络
        try { _networkAvailable = NetworkInterface.GetIsNetworkAvailable(); }
        catch { _networkAvailable = true; }
        TxtNetwork.Text = "\uE701"; // Segoe MDL2 Wifi
        TxtNetwork.Opacity = _networkAvailable ? 1.0 : 0.40;
        TxtNetwork.ToolTip = _networkAvailable ? "网络：已连接" : "网络：未连接";

        // 电量
        try
        {
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            var status = power.BatteryChargeStatus;
            var none = (status & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0
                       || (status & System.Windows.Forms.BatteryChargeStatus.Unknown) != 0;
            _hasBattery = !none;
            if (_hasBattery)
            {
                var percent = (int)Math.Round(power.BatteryLifePercent * 100.0);
                if (percent < 0 || percent > 100) { _hasBattery = false; }
                else
                {
                    var charging = (status & System.Windows.Forms.BatteryChargeStatus.Charging) != 0
                                   || power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
                    _batteryPercent = percent;
                    _batteryCharging = charging;
                    TxtBattery.Text = charging ? $"{percent}% \u26A1" : $"{percent}%";
                    TxtBattery.ToolTip = $"电池 {percent}%" + (charging ? "（充电中）" : string.Empty);
                }
            }
        }
        catch { _hasBattery = false; }

        ApplyStatusVisibility();
    }

    private void ApplyStatusVisibility()
    {
        var s = _settings.Current;
        BtnBattery.Visibility = s.MenuBarShowBattery && _hasBattery ? Visibility.Visible : Visibility.Collapsed;
        BtnNetwork.Visibility = s.MenuBarShowNetwork ? Visibility.Visible : Visibility.Collapsed;
        BtnDate.Visibility = s.MenuBarShowDate ? Visibility.Visible : Visibility.Collapsed;
        BtnClock.Visibility = s.MenuBarShowClock ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>全屏视频 / 游戏 / 演示模式下收起菜单栏（SHQueryUserNotificationState）。</summary>
    private void UpdateFullscreenState()
    {
        if (!IsLoaded) return;
        var hide = false;
        try
        {
            if (SHQueryUserNotificationState(out var state) == 0)
            {
                // QUNS_BUSY=2 全屏应用；QUNS_RUNNING_D3D_FULL_SCREEN=3；QUNS_PRESENTATION_MODE=4 演示
                hide = state is 2 or 3 or 4;
            }
        }
        catch { hide = false; }
        if (hide == _hiddenForFullscreen) return;
        _hiddenForFullscreen = hide;
        BarRoot.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        try { BarGlass.IsActive = _glassEnabled && _glassAllowed && !hide; } catch { /* 忽略 */ }
    }

    // ── 灵动岛缺口：每帧跟随岛卡片的真实宽高 ─────────────────────

    /// <summary>缺口左右各比岛卡片多留的间隙（DIP），避免玻璃与岛体边缘相切。</summary>
    private const double GapSidePadding = 4.0; // 紧贴岛体外缘的留白（DIP）

    private readonly List<(Button Button, Rect ScreenRect)> _menuButtonRects = new();

    /// <summary>
    /// 某个菜单 / 面板打开时，鼠标移到菜单栏上的另一个按钮 → 关闭当前菜单并把焦点（打开的菜单）切到目标按钮上。
    /// ContextMenu 打开时鼠标被它的 Popup 捕获，窗口按钮收不到 MouseEnter，所以用 20ms 计时器读光标，
    /// 并只做屏幕矩形比较（不再每帧 InputHitTest / 遍历可视化树）。
    /// </summary>
    private void TrackOpenMenuHover()
    {
        var menu = _activeMenu;
        var anchor = _activeMenuAnchor;
        if (menu is null || anchor is null) return;
        if (!menu.IsOpen) { _activeMenu = null; _activeMenuAnchor = null; return; }
        if (!IsVisible || _hiddenForFullscreen) return;
        if (!GetCursorPos(out var cursor)) return;

        RefreshMenuButtonRects();
        foreach (var (button, rect) in _menuButtonRects)
        {
            if (ReferenceEquals(button, anchor)) continue;
            if (!rect.Contains(cursor.X, cursor.Y)) continue;

            _activeMenu = null;
            _activeMenuAnchor = null;
            try { menu.IsOpen = false; } catch { /* 忽略 */ }
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            return;
        }
    }

    /// <summary>缓存菜单栏上可切换按钮的屏幕像素矩形（PointToScreen 与 GetCursorPos 同一坐标）。</summary>
    private void RefreshMenuButtonRects()
    {
        _menuButtonRects.Clear();
        void Add(Button? b)
        {
            if (b is null || !b.IsVisible || b.ActualWidth <= 0 || b.ActualHeight <= 0) return;
            try
            {
                var p1 = b.PointToScreen(new Point(0, 0));
                var p2 = b.PointToScreen(new Point(b.ActualWidth, b.ActualHeight));
                _menuButtonRects.Add((b, new Rect(p1.X, p1.Y, Math.Max(1.0, p2.X - p1.X), Math.Max(1.0, p2.Y - p1.Y))));
            }
            catch { /* 忽略 */ }
        }
        Add(BtnAppMenu);
        foreach (var child in DynamicMenus.Children)
            if (child is Button b) Add(b);
        Add(BtnBackgroundApps);
        Add(BtnBattery);
        Add(BtnNetwork);
        Add(BtnControlCenter);
        Add(BtnDate);
        Add(BtnClock);
        // BtnSearch 打开窗口，不参与悬停切换。
    }

    /// <summary>
    /// 从宿主拿到主屏灵动岛卡片当前的屏幕矩形，换算成菜单栏窗口内的缺口。
    /// 岛展开 → 缺口变宽；岛收起 → 缺口变窄；岛隐藏 / 不在主屏 → 缺口合拢，菜单栏恢复整条。
    /// </summary>
    private void UpdateIslandGap(bool force)
    {
        if (!IsLoaded || BarRoot is null) return;
        var width = Width;
        if (!(width > 0)) return;

        IslandCardShape? shape = null;
        try { shape = _actions.GetIslandCard?.Invoke(); } catch { shape = null; }
        var barHeight = double.IsFinite(Height) ? Height : 28.0;

        var gap = MenuBarGapMath.Compute(shape?.Bounds, new Rect(Left, Top, width, barHeight), GapSidePadding);
        var gapLeft = gap?.Left ?? 0.0;
        var gapWidth = gap?.Width ?? 0.0;

        var shapeChanged = !Nullable.Equals(_islandShape, shape);
        if (!force && !shapeChanged && Math.Abs(gapLeft - _gapLeft) < 0.25 && Math.Abs(gapWidth - _gapWidth) < 0.25) return;
        _gapLeft = gapLeft;
        _gapWidth = gapWidth;
        _islandShape = gap is null ? null : shape;
        ApplyGapVisuals();
    }

    private void ApplyGapVisuals()
    {
        if (BarRoot is null) return;
        var width = Math.Max(1.0, ActualWidth > 1 ? ActualWidth : Width);
        var height = Math.Max(1.0, ActualHeight > 1 ? ActualHeight : Height);

        // 菜单按钮排在缺口两侧，不会跑到岛体下面。
        LeftMenusClip.MaxWidth = _gapWidth > 0 ? Math.Max(0.0, _gapLeft - 12.0) : Math.Max(0.0, width - 20.0);
        RightStatusClip.MaxWidth = _gapWidth > 0
            ? Math.Max(0.0, width - (_gapLeft + _gapWidth) - 12.0)
            : Math.Max(0.0, width - 20.0);

        // 底板与液态玻璃在缺口处断开，缺口形状紧贴灵动岛的圆角：
        // 用岛卡片当前的圆角半径（+ 外扩 padding）画一个圆角矩形，并把它顶部的平直段延伸到菜单栏顶边，
        // 这样菜单栏完全断开、两侧顺着岛体的圆肩收窄，而不是一个比岛大的方框。
        var hole = _gapWidth >= 2.0
            ? MenuBarGapMath.BuildNotchHole(_islandShape, new Rect(Left, Top, width, height), GapSidePadding)
            : null;
        if (hole is not null)
        {
            var full = new RectangleGeometry(new Rect(0, 0, width, height));
            BarRoot.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);
        }
        else BarRoot.Clip = null;
        _notchHole = hole;
    }

    // ── 菜单 ─────────────────────────────────────────────

    private static MenuItem Item(string header, Action? action, string? gesture = null)
    {
        var item = new MenuItem { Header = header };
        if (gesture is not null) item.InputGestureText = gesture;
        if (action is not null) item.Click += (_, _) => action();
        return item;
    }

    private void BuildMenus()
    {
        _appMenu = NewMenu();
        _appMenu.Items.Add(Item("关于 WinIslands", () => _actions.OpenAbout?.Invoke()));
        _appMenu.Items.Add(new Separator());
        _appMenu.Items.Add(Item("设置…", () => _actions.OpenSettings?.Invoke()));
        _appMenu.Items.Add(Item("Dock 设置…", () => _actions.OpenDockSettings?.Invoke()));
        _appMenu.Items.Add(Item("菜单栏设置…", () => _actions.OpenMenuBarSettings?.Invoke()));
        _appMenu.Items.Add(Item("插件…", () => _actions.OpenPluginSettings?.Invoke()));
        _appMenu.Items.Add(Item("GitHub 仓库", () => OpenUrl("https://github.com/JudeKwong/WinIslands")));
        _appMenu.Items.Add(Item("使用文档", () => OpenUrl("https://github.com/JudeKwong/WinIslands#readme")));
        _appMenu.Items.Add(new Separator());
        _miIsland = new MenuItem { Header = "显示灵动岛", IsCheckable = false };
        _miIsland.Click += (_, _) => _actions.ToggleIslandVisibility?.Invoke();
        _appMenu.Items.Add(_miIsland);
        _miDock = new MenuItem { Header = "启用 Dock", IsCheckable = true };
        _miDock.Click += (_, _) => _actions.ToggleDockEnabled?.Invoke();
        _appMenu.Items.Add(_miDock);
        _miMenuBar = new MenuItem { Header = "启用菜单栏", IsCheckable = true };
        _miMenuBar.Click += (_, _) => _actions.ToggleMenuBarEnabled?.Invoke();
        _appMenu.Items.Add(_miMenuBar);
        _appMenu.Items.Add(new Separator());

        var system = new MenuItem { Header = "系统" };
        system.Items.Add(Item("锁定屏幕", LockScreen));
        system.Items.Add(Item("睡眠", Sleep));
        system.Items.Add(Item("重新启动…", () => ConfirmPowerAction(restart: true)));
        system.Items.Add(Item("关机…", () => ConfirmPowerAction(restart: false)));
        system.Items.Add(new Separator());
        system.Items.Add(Item("Windows 设置", () => OpenUrl("ms-settings:")));
        system.Items.Add(Item("任务管理器", () => LaunchTool("taskmgr.exe")));
        system.Items.Add(Item("Microsoft Store", () => OpenUrl("ms-windows-store:")));
        _appMenu.Items.Add(system);

        _appMenu.Items.Add(new Separator());
        if (_actions.CheckForUpdates is not null)
            _appMenu.Items.Add(Item("检查更新…", () => _actions.CheckForUpdates?.Invoke()));
        _appMenu.Items.Add(Item("退出 WinIslands", () => _actions.ExitApplication?.Invoke()));
        _appMenu.Opened += (_, _) => SyncMenuChecks();
        BtnAppMenu.ContextMenu = _appMenu;
    }

    private ContextMenu NewMenu()
    {
        var menu = GlassMenuStyler.CreateMenu(_settings, IsDarkTheme(), out var glass);
        _menus.Add(menu);
        _menuGlasses.Add(glass);
        return menu;
    }

    private ContextMenu NewDynamicMenu()
    {
        var menu = GlassMenuStyler.CreateMenu(_settings, IsDarkTheme(), out var glass);
        _menus.Add(menu);
        _menuGlasses.Add(glass);
        _dynamicMenus.Add(menu);
        _dynamicGlasses.Add(glass);
        return menu;
    }

    private void SyncMenuChecks()
    {
        var s = _settings.Current;
        if (_miIsland is not null)
            _miIsland.Header = (_actions.IsIslandVisible?.Invoke() ?? true) ? "隐藏灵动岛" : "显示灵动岛";
        if (_miDock is not null) _miDock.IsChecked = s.DockEnabled;
        if (_miMenuBar is not null) _miMenuBar.IsChecked = s.MenuBarEnabled;
    }

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { /* 忽略 */ }
    }

    private static void LaunchTool(string exe)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch { /* 忽略 */ }
    }

    private static void LockScreen()
    {
        try { LockWorkStation(); } catch { /* 忽略 */ }
    }

    private static void Sleep()
    {
        try { SetSuspendState(false, true, false); } catch { /* 忽略 */ }
    }

    private static void ConfirmPowerAction(bool restart)
    {
        var text = restart ? "确定要重新启动计算机吗？" : "确定要关闭计算机吗？";
        if (MessageBox.Show(text, "WinIslands", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown.exe", restart ? "/r /t 0" : "/s /t 0")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }
        catch { /* 忽略 */ }
    }

    private void ShowMenu(Button button)
    {
        if (button.ContextMenu is null) return;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.HorizontalOffset = 0;
        button.ContextMenu.VerticalOffset = 2;
        _activeMenu = button.ContextMenu;
        _activeMenuAnchor = button;
        button.ContextMenu.IsOpen = true;
    }

    private void AppMenu_Click(object sender, RoutedEventArgs e) => ShowMenu(BtnAppMenu);

    // ── 当前前台应用：名称 + 原生菜单镜像（没有原生菜单时回退通用菜单）──

    private void RefreshForegroundApp(bool force)
    {
        if (!IsLoaded) return;
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == 0) return;
            if (pid == (uint)Environment.ProcessId) return; // 自己的窗口：保留上一个外部应用
            if (!force && fg == _foregroundHwnd) return;

            var exe = DockRunningApps.GetProcessPath(pid);
            _foregroundHwnd = fg;
            _foregroundExe = exe;
            var name = DisplayNameFor(exe);
            TxtActiveApp.Text = string.IsNullOrWhiteSpace(name) ? "App" : name;
            TxtActiveApp.Foreground = _textBrush;
            BuildAppMenus(fg, exe);
        }
        catch { /* 切换瞬间窗口可能已销毁，下一轮再试 */ }
    }

    private static string DisplayNameFor(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return string.Empty;
        if (string.Equals(System.IO.Path.GetFileName(exe), "explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            var zh = (Localization.CurrentLanguage ?? "zh-CN").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            return zh ? "访达" : "Finder";
        }
        return DockAppInfo.GetDisplayName(exe);
    }

    private void ClearDynamicMenus()
    {
        foreach (var menu in _dynamicMenus) _menus.Remove(menu);
        _dynamicMenus.Clear();
        foreach (var glass in _dynamicGlasses)
        {
            _menuGlasses.Remove(glass);
            try { glass.Dispose(); } catch { /* 忽略 */ }
        }
        _dynamicGlasses.Clear();
        DynamicMenus.Children.Clear();
    }

    private void AddDynamicMenuButton(string title, ContextMenu menu)
    {
        var button = new Button
        {
            Style = (Style)FindResource("MenuBarButton"),
            ContextMenu = menu,
            Focusable = false,
            Content = new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _textBrush,
            },
        };
        button.Click += (s, _) => ShowMenu((Button)s);
        DynamicMenus.Children.Add(button);
    }

    private void BuildAppMenus(IntPtr hwnd, string? exe)
    {
        ClearDynamicMenus();
        var built = false;
        try
        {
            var root = GetMenu(hwnd);
            if (root != IntPtr.Zero)
            {
                var count = GetMenuItemCount(root);
                for (var i = 0; i < count; i++)
                {
                    var sub = GetSubMenu(root, i);
                    if (sub == IntPtr.Zero) continue;
                    var title = CleanMenuText(GetMenuStringAt(root, i)).Header;
                    if (string.IsNullOrWhiteSpace(title)) continue;
                    var menu = NewDynamicMenu();
                    var added = 0;
                    BuildNativeMenuItems(sub, menu.Items, hwnd, 0, ref added);
                    if (added == 0) continue;
                    AddDynamicMenuButton(title, menu);
                    built = true;
                }
            }
        }
        catch
        {
            ClearDynamicMenus();
            built = false;
        }
        if (!built) BuildFallbackMenus(hwnd);
    }

    private void BuildNativeMenuItems(IntPtr menu, ItemCollection items, IntPtr targetHwnd, int depth, ref int added)
    {
        if (depth > 4 || added >= 220) return;
        var count = GetMenuItemCount(menu);
        for (var i = 0; i < count && added < 220; i++)
        {
            var state = GetMenuState(menu, (uint)i, MF_BYPOSITION);
            if (state == 0xFFFFFFFF) continue;
            if ((state & MF_SEPARATOR) != 0) { items.Add(new Separator()); continue; }
            var raw = GetMenuStringAt(menu, i);
            var sub = GetSubMenu(menu, i);
            var (header, gesture) = CleanMenuText(raw);
            if (header.Length == 0 && ((state & MF_OWNERDRAW) != 0 || sub == IntPtr.Zero)) continue;
            var enabled = (state & (MF_GRAYED | MF_DISABLED)) == 0;
            if (sub != IntPtr.Zero)
            {
                var parent = new MenuItem { Header = header.Length > 0 ? header : "…", IsEnabled = enabled };
                BuildNativeMenuItems(sub, parent.Items, targetHwnd, depth + 1, ref added);
                items.Add(parent);
                added++;
            }
            else
            {
                var id = GetMenuItemID(menu, i);
                var mi = new MenuItem { Header = header, IsEnabled = enabled };
                if (gesture.Length > 0) mi.InputGestureText = gesture;
                if ((state & MF_CHECKED) != 0) { mi.IsCheckable = true; mi.IsChecked = true; }
                if (id != 0xFFFFFFFF && id != 0)
                {
                    var command = id;
                    mi.Click += (_, _) => PostMessageW(targetHwnd, WM_COMMAND, new IntPtr((uint)command), IntPtr.Zero);
                }
                items.Add(mi);
                added++;
            }
        }
    }

    private static string GetMenuStringAt(IntPtr menu, int pos)
    {
        var sb = new System.Text.StringBuilder(256);
        var len = GetMenuStringW(menu, (uint)pos, sb, sb.Capacity, MF_BYPOSITION);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static (string Header, string Gesture) CleanMenuText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return (string.Empty, string.Empty);
        var text = raw.Replace("&&", "\u0001").Replace("&", string.Empty).Replace("\u0001", "&");
        var tab = text.IndexOf('\t');
        if (tab >= 0) return (text[..tab].Trim(), text[(tab + 1)..].Trim());
        return (text.Trim(), string.Empty);
    }

    /// <summary>前台窗口没有原生 HMENU（Chromium / Electron / UWP 等）时的通用菜单。</summary>
    private void BuildFallbackMenus(IntPtr hwnd)
    {
        var zh = (Localization.CurrentLanguage ?? "zh-CN").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        string Z(string cn, string en) => zh ? cn : en;

        var file = NewDynamicMenu();
        file.Items.Add(Item(Z("关闭窗口", "Close Window"),
            () => PostMessageW(hwnd, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero), "Alt+F4"));
        AddDynamicMenuButton(Z("文件", "File"), file);

        var edit = NewDynamicMenu();
        void Send(string header, byte key, string gesture)
            => edit.Items.Add(Item(header, () => SendShortcutTo(hwnd, key, ctrl: true), gesture));
        Send(Z("撤销", "Undo"), 0x5A, "Ctrl+Z");
        edit.Items.Add(new Separator());
        Send(Z("剪切", "Cut"), 0x58, "Ctrl+X");
        Send(Z("复制", "Copy"), 0x43, "Ctrl+C");
        Send(Z("粘贴", "Paste"), 0x56, "Ctrl+V");
        Send(Z("全选", "Select All"), 0x41, "Ctrl+A");
        AddDynamicMenuButton(Z("编辑", "Edit"), edit);

        var view = NewDynamicMenu();
        view.Items.Add(Item(Z("重新加载", "Reload"), () => SendShortcutTo(hwnd, 0x74), "F5"));
        view.Items.Add(Item(Z("全屏", "Toggle full screen"), () => SendShortcutTo(hwnd, 0x7A), "F11"));
        AddDynamicMenuButton(Z("查看", "View"), view);

        var window = NewDynamicMenu();
        window.Items.Add(Item(Z("最小化", "Minimize"), () => ShowWindowAsync(hwnd, SW_MINIMIZE)));
        window.Items.Add(Item(Z("最大化 / 还原", "Maximize / Restore"), () => ToggleMaximize(hwnd)));
        window.Items.Add(new Separator());
        window.Items.Add(Item(Z("关闭", "Close"),
            () => PostMessageW(hwnd, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero), "Alt+F4"));
        AddDynamicMenuButton(Z("窗口", "Window"), window);

        var help = NewDynamicMenu();
        help.Items.Add(Item(Z("关于 WinIslands", "About WinIslands"), () => _actions.OpenAbout?.Invoke()));
        help.Items.Add(Item("GitHub", () => OpenUrl("https://github.com/JudeKwong/WinIslands")));
        help.Items.Add(Item(Z("使用文档", "Documentation"), () => OpenUrl("https://github.com/JudeKwong/WinIslands#readme")));
        AddDynamicMenuButton(Z("帮助", "Help"), help);
    }

    private static void SendShortcutTo(IntPtr hwnd, byte vk, bool ctrl = false, bool alt = false, bool shift = false)
    {
        try
        {
            DockAppLauncher.ActivateWindow(hwnd);
            System.Threading.Thread.Sleep(70);
            if (ctrl) keybd_event(0x11, 0, 0, UIntPtr.Zero);
            if (alt) keybd_event(0x12, 0, 0, UIntPtr.Zero);
            if (shift) keybd_event(0x10, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (shift) keybd_event(0x10, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (alt) keybd_event(0x12, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (ctrl) keybd_event(0x11, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch { /* 忽略合成失败 */ }
    }

    private static void ToggleMaximize(IntPtr hwnd)
    {
        try { ShowWindowAsync(hwnd, IsZoomed(hwnd) ? SW_RESTORE : SW_MAXIMIZE); } catch { /* 忽略 */ }
    }

    // ── Win32 ─────────────────────────────────────────────

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCHITTEST)
        {
            if (_hiddenForFullscreen)
            {
                handled = true;
                return (IntPtr)HTTRANSPARENT;
            }
            try
            {
                var lp = lParam.ToInt64();
                var sx = (short)(lp & 0xFFFF);
                var sy = (short)((lp >> 16) & 0xFFFF);
                var local = PointFromScreen(new Point(sx, sy));
                // 缺口区域让点击穿透（岛窗口在最顶层，会先收到岛体上的点击）；用与裁剪相同的圆角轮廓。
                if (_notchHole is not null && _notchHole.FillContains(local))
                {
                    handled = true;
                    return (IntPtr)HTTRANSPARENT;
                }
                // 全透明模式没有底板：空白处不应挡住下面的窗口，只有光标在按钮上时才接收点击。
                if (_settings.Current.MenuBarTransparent)
                {
                    var hit = InputHitTest(local) as DependencyObject;
                    var overButton = false;
                    while (hit is not null)
                    {
                        if (hit is Button) { overButton = true; break; }
                        hit = VisualTreeHelper.GetParent(hit);
                    }
                    if (!overButton)
                    {
                        handled = true;
                        return (IntPtr)HTTRANSPARENT;
                    }
                }
            }
            catch { /* 忽略 */ }
        }
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)MA_NOACTIVATE;
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    // ── Win32：前台应用 / 原生菜单镜像 / 通用快捷键 ─────────────

    private const uint WM_COMMAND = 0x0111;
    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_CLOSE = 0xF060;
    private const int SW_MINIMIZE = 6;
    private const int SW_MAXIMIZE = 3;
    private const int SW_RESTORE = 9;
    private const uint MF_BYPOSITION = 0x00000400;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint MF_GRAYED = 0x00000001;
    private const uint MF_DISABLED = 0x00000002;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_OWNERDRAW = 0x00000100;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern IntPtr GetMenu(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetSubMenu(IntPtr hMenu, int nPos);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern uint GetMenuItemID(IntPtr hMenu, int nPos);

    [DllImport("user32.dll")]
    private static extern uint GetMenuState(IntPtr hMenu, uint uId, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuStringW(IntPtr hMenu, uint uIDItem, System.Text.StringBuilder lpString, int cchMax, uint flags);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
