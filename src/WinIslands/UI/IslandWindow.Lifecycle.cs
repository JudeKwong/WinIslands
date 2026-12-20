using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using WinIslands.Services;

namespace WinIslands.UI;

public partial class IslandWindow
{
    public IslandWindow(IslandViewModel vm, ThemeService theme, SettingsService settings, System.Windows.Forms.Screen screen)
    {
        _vm = vm;
        _theme = theme;
        _settings = settings;
        _screen = screen;
        Screen = screen;

        // 先按显示器工作区计算展开适配比例：几何规则集中在 IslandLayoutMetrics（可单测）。
        try
        {
            var work = ScreenHelper.DpiWorkArea(screen);
            var fit = IslandLayoutMetrics.ComputeExpanded(
                ReferenceExpandedWidth, ReferenceExpandedHeight, 1.0,
                ScreenHelper.GetDpiScale(screen), work.Width, work.Height);
            _expandedFitScale = fit.FitScale;
            _expandedMaxVisualHeight = Math.Max(ReferenceExpandedHeight, work.Height - 40);
        }
        catch
        {
            _expandedFitScale = 1.0;
            _expandedMaxVisualHeight = double.PositiveInfinity;
        }

        DataContext = vm;
        InitializeComponent();
        // 页面可见性由过渡代码独占控制，防止绑定异步覆盖首帧过渡。
        ResetPageTransitionVisuals();
        // 液态玻璃图层（移植自 Atrium Desktop）：只负责卡片最底层的一张位图。
        InitializeLiquidGlass();

        // 展开内容交错过渡区块（功能 2）：为各区块挂载位移变换，供展开/收起错峰动画使用
        _cascadeBlocks = BuildCascadeBlocks(ExpandedPushCard, HeroCard, ArtTitleGrid, ProgressGrid,
            ControlsGrid, LyricQuickOpsPanel, LyricsScroll, QuickActionsPanel);

        // 圆角裁剪：ClipToBounds 只是矩形裁剪，动画中亚像素尺寸会导致圆角边缘被矩形截断（"圆角变方框"）。
        // 用 RectangleGeometry 做 Card.Clip，从根源保证任何子内容都画不出圆角边界。
        var initialClipHeight = ResolveCardClipLength(Card.Height, Card.ActualHeight);
        var clipRadius = ComputeRuntimeRadius(initialClipHeight);
        _cardClip = new RectangleGeometry
        {
            Rect = new Rect(0, 0,
                ResolveCardClipLength(Card.Width, Card.ActualWidth),
                initialClipHeight),
            RadiusX = clipRadius,
            RadiusY = clipRadius,
        };
        Card.Clip = _cardClip;
        Card.SizeChanged += OnCardSizeChanged;

        // 悬停交互：进入 200ms 后展开，移开 120ms 后收起，展开/收起全程可被下一次悬停打断。
        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.Current.HoverCollapseDelayMs, 0, 2000)) };
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (Card.IsMouseOver || KeepExpandedForPreview) return;
            if (_vm.IsExpanded) _vm.IsExpanded = false;
        };

        _hoverExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.Current.HoverExpandDelayMs, 0, 1500)) };
        _hoverExpandTimer.Tick += (_, _) =>
        {
            _hoverExpandTimer.Stop();
            if (!Card.IsMouseOver || _resizing || _mouseDownOnCard || _draggedCard || _fileDragArmed) return;
            if (_vm.IsExpanded) return;
            _collapseTimer.Stop();
            _vm.IsExpanded = true;
        };

        // 切页过渡结束后按新页面内容重新测量展开高度，避免窗口过小导致组件显示不全；
        // 延后到过渡结束再调整窗口，避免切页时先闪到旧页/胶囊行。
        _pageResizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(620) };
        _pageResizeTimer.Tick += (_, _) =>
        {
            _pageResizeTimer.Stop();
            if (!_vm.IsExpanded) return;
            _expandedHeightDirty = true;
            ApplySize();
        };

        // 收起动画可能被快速切换打断导致 Card 尺寸残留：动画结束后兜底恢复精确紧凑尺寸
        _compactRestoreTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _compactRestoreTimer.Tick += (_, _) =>
        {
            _compactRestoreTimer.Stop();
            // 注意：这里不要碰 _memoryTrimTimer——内存修剪是常驻节电服务，
            // 若在每次收起时被 Stop，空闲内存回收将永久停用（2.1.5 修复）。
            if (IsLoaded && !_vm.IsExpanded)
                RestoreCompactLayout(clearAnimations: true,
                    targetWidth: _lastCollapseTargetW > 0 ? _lastCollapseTargetW : null,
                    targetHeight: _lastCollapseTargetH > 0 ? _lastCollapseTargetH : null);
        };

        _memoryTrimTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _memoryTrimTimer.Tick += (_, _) =>
        {
            // 2.2.0：播放中也可修剪——只要没有正在运行的弹簧动画（卡片/位置/推送）且未展开，
            // 后台 GC 不会造成可见卡顿；媒体播放由外部进程驱动，不受影响。
            if (_vm.IsExpanded) return;
            if (_cardAnimating || SpringTicker.ActiveCount > 0) return;
            MemoryOptimizer.RequestTrim(idle: true); // 2.2.12：空闲态（无媒体/未展开时才进入）用更积极的回收门限，压低后台占用
        };
        _memoryTrimTimer.Start();


        // 声音波纹：挂接合成帧事件，按显示器刷新率驱动，空闲时摘除不占 CPU
        if (WaveBar1 is not null)
        {
            _waveBarsExpanded.AddRange(new[] { WaveBar1, WaveBar2, WaveBar3, WaveBar4, WaveBar5, WaveBar6, WaveBar7 });
            _waveBarsCompact.AddRange(new[] { WaveBarC1, WaveBarC2, WaveBarC3, WaveBarC4, WaveBarC5, WaveBarC6, WaveBarC7 });
        }
        InitWaveVisualStyles();

        // 悬停展开（200ms 意图延迟），移开后延迟 120ms 收起；与参考实现一致，单击不再切换展开。
        Card.MouseEnter += (_, _) =>
        {
            _collapseTimer.Stop();
            if (!_settings.Current.HoverExpandEnabled) return;
            if (_resizing || _mouseDownOnCard || _draggedCard || _fileDragArmed) return;
            if (!_vm.IsExpanded) _hoverExpandTimer.Start();
        };

        Card.MouseLeave += (_, _) =>
        {
            _hoverExpandTimer.Stop();
            if (_resizing || KeepExpandedForPreview) return; // 预览截图保持展开，不影响正常悬停收回
            Cursor = null;
            if (_settings.Current.HoverExpandEnabled && _vm.IsExpanded) _collapseTimer.Start();
        };

        // 单击只参与双击判定，不再负责展开/收起；窗口内第二次单击执行快捷动作。
        _clickDebounce.Tick += (_, _) =>
        {
            _clickDebounce.Stop();
            _pendingClick = false;
        };

        // 点击展开/收起；解锁状态下支持鼠标拖动
        Card.PreviewMouseLeftButtonDown += OnCardMouseLeftButtonDown;
        Card.PreviewMouseMove += OnCardMouseMove;
        Card.PreviewMouseLeftButtonUp += OnCardMouseLeftButtonUp;
        InitializeEdgeResize(); // 边缘拖拽缩放（拖住左右/下边缘调整尺寸）
        // LiquidMusic 歌词：手动滚动时也实时更新逐行焦点缩放/透明度
        LyricsScroll.ScrollChanged += (_, _) => ApplyLyricsFocusStyles(_lyricsActiveIndex);
        Card.PreviewMouseUp += OnCardMiddleMouseUp;   // 中键快捷操作

        // 进度条拖拽 seek
        ProgressSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _vm.BeginSeek()));
        ProgressSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(async (_, _) => await _vm.EndSeekAsync(ProgressSlider.Value)));

        _onThemeChanged = (_, _) => ApplyTheme();
        _onSettingsChanged = (_, _) =>
        {
            _expandedHeightDirty = true; // 设置变化（展开宽度/字号等）影响展开高度，下次展开前重测（2.1.6）
            ApplyExpandedSectionVisibility();
            ApplyAppearance();
            RefreshWave();
            ApplyCoverTint();
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(MarqueeEnabled)));
            // 2.3.0：低功耗模式同步到弹簧 / 逐字卡拉OK合成帧驱动（设置即改即生效）
            SpringTicker.CapAt60Fps = _settings.Current.LowPowerMode;
            KaraokeTextBlock.LowPowerModeOverride = _settings.Current.LowPowerMode;
            FadeOnTextChange.LowPowerModeOverride = _settings.Current.LowPowerMode; // 2.4.0
            LyricEmphasis.LowPowerModeOverride = _settings.Current.LowPowerMode; // 2.4.0
            Marquee.LowPowerModeOverride = _settings.Current.LowPowerMode; // 2.2.5
            RefreshAnimationConstants(); // 2.4.4：动画常量随设置即时刷新
            ApplyInteractionSettings();
            _vm.OnWeatherSettingsChanged();
            // 设置里改了液态玻璃的开关/预设：立即生效（含把窗口排除出屏幕捕获的开关）。
            RefreshLiquidGlass();
        };
        // 2.3.0：启动时立即按当前低功耗设置同步一次（不等待设置变更事件）
        SpringTicker.CapAt60Fps = _settings.Current.LowPowerMode;
        SpringTicker.FrameUpdated += OnSpringFrameUpdated;
        KaraokeTextBlock.LowPowerModeOverride = _settings.Current.LowPowerMode;
        FadeOnTextChange.LowPowerModeOverride = _settings.Current.LowPowerMode; // 2.4.0
        LyricEmphasis.LowPowerModeOverride = _settings.Current.LowPowerMode; // 2.4.0
        Marquee.LowPowerModeOverride = _settings.Current.LowPowerMode; // 2.2.5
        RefreshAnimationConstants(); // 2.4.4：启动即按当前设置缓存动画常量
        ApplyInteractionSettings();
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.PageTransitionStarted += OnPageTransitionStarted;
        _theme.ThemeChanged += _onThemeChanged;
        _settings.Changed += _onSettingsChanged;


        // 展开画布整体放大：参考实现的 399×126 排版按统一比例放大，
        // 字体与图标随之变大，组件不会再挤在一起或显示不全。
        DaozaiPageHost.LayoutTransform = new ScaleTransform(ExpandedContentScale, ExpandedContentScale);

        Loaded += OnLoaded;
        IsVisibleChanged += (_, _) => ScheduleVisibilityRefresh();
        // 触摸屏交互：滑动切歌、点击展开/收起
        TouchDown += OnTouchDown;
        TouchUp += OnTouchUp;
        ManipulationStarted += OnManipulationStarted;
        ManipulationCompleted += OnManipulationCompleted;
        ManipulationDelta += OnManipulationDelta;
        // 触摸滚动：展开后可用手指滚动歌词
        PreviewTouchDown += (_, _) => { /* 确保触摸事件不被子元素吞掉 */};
        DpiChanged += (_, _) =>
        {
            _expandedHeightDirty = true; // DPI 变化影响字体渲染尺寸，展开目标高度缓存失效，下次展开前重测（2.1.7）
            Reposition();
            ApplySize(); // DPI 变化时重新计算卡片尺寸（多显示器不同缩放比场景）
            ApplyAppearance(); // 刷新外观确保字体渲染正确
        };
        Closed += OnWindowClosed; // 关闭时退订外部事件源，避免 RecreateWindows 重建后事件泄漏
    }

    /// <summary>2.4.4：刷新动画时长 / 低功耗缩放缓存。设置会话内任何一次保存都会触发。</summary>
    private void RefreshAnimationConstants()
    {
        ComputeAnimationConstants(_settings.Current, out _animDurScale, out _animLowPowerMp, out _animBaseMs);
    }

    /// <summary>
    /// 2.4.4：把动画时长与低功耗缩放换算为缓存常量（纯函数，便于单测）。
    /// durScale 供弹簧响应时间缩放（默认 700ms ↔ ×1.0），baseMs 供传统 Storyboard 时长，
    /// lowPowerMp 供低功耗模式整体加快（×0.65）。
    /// </summary>
    internal static void ComputeAnimationConstants(AppSettings s, out double durScale, out double lowPowerMp, out int baseMs)
    {
        var clamped = Math.Clamp(s.IslandAnimationDuration, 300, 1400);
        baseMs = clamped;
        durScale = clamped / 700.0;
        lowPowerMp = s.LowPowerMode ? 0.65 : 1.0;
    }

        /// <summary>窗口关闭：退订外部事件并停止本窗口定时器 / 渲染循环，防止内存与 CPU 泄漏。</summary>
    // ── 定位 ──────────────────────────────────────────────────
    private DateTime _touchStartTime;
    private Point _touchStartPoint;
    private bool _touchManipulating;

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        try
        {
            var tp = e.GetTouchPoint(this);
            _touchStartTime = DateTime.Now;
            _touchStartPoint = tp.Position;
            _touchManipulating = false;
            // 启用操作：允许滑动手势
            if (_vm.IsExpanded)
            {
                // 展开状态下允许触摸滚动
                e.Handled = false;
            }
        }
        catch { }
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        try
        {
            if (_touchManipulating) return; // 滑动手势已处理，不再触发点击
            var tp = e.GetTouchPoint(this);
            var delta = tp.Position - _touchStartPoint;
            var duration = DateTime.Now - _touchStartTime;
            // 短时间、小位移 = 点击（展开/收起）
            if (duration < TimeSpan.FromMilliseconds(300) && Math.Abs(delta.X) < 20 && Math.Abs(delta.Y) < 20)
            {
                _vm.IsExpanded = !_vm.IsExpanded;
            }
        }
        catch { }
    }

    private void OnManipulationStarted(object? sender, ManipulationStartedEventArgs e)
    {
        _touchManipulating = true;
    }

    private void OnManipulationDelta(object? sender, ManipulationDeltaEventArgs e)
    {
        // 展开状态下允许触摸垂直滚动歌词
        if (_vm.IsExpanded)
        {
            e.Handled = false; // 让内部 ScrollViewer 处理
        }
    }

    private void OnManipulationCompleted(object? sender, ManipulationCompletedEventArgs e)
    {
        try
        {
            // 水平滑动手势：左滑 = 下一首，右滑 = 上一首
            var totalX = e.TotalManipulation.Translation.X;
            var totalY = e.TotalManipulation.Translation.Y;
            if (Math.Abs(totalX) > Math.Abs(totalY) && Math.Abs(totalX) > 50)
            {
                if (totalX < 0)
                    _vm.NextCommand.Execute(null);
                else
                    _vm.PreviousCommand.Execute(null);
                e.Handled = true;
            }
        }
        catch { }
        finally
        {
            _touchManipulating = false;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        EndAnimationSurface();
        _expandTintAnimSb?.Stop();
        try
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PageTransitionStarted -= OnPageTransitionStarted;
            _theme.ThemeChanged -= _onThemeChanged;
            _settings.Changed -= _onSettingsChanged;
            SpringTicker.FrameUpdated -= OnSpringFrameUpdated;

            _collapseTimer.Stop();
            _hoverExpandTimer.Stop();
            _pageResizeTimer.Stop();
            _compactRestoreTimer.Stop();
            _memoryTrimTimer.Stop();
            StopPageTransition();
            _pageDotSprings.Clear();
            _pageDotVisuals.Clear();
            StopLyricsScroll();
            CancelPendingClick();
            StopWaveRender();
            SubscribeTintRendering(false); // 显式退订封面取色合成帧，防窗口销毁后事件泄漏
            // 关闭可能存在的全屏封面预览窗口，避免孤儿窗口
            if (_coverFullWindow is { } cfw)
            {
                try { cfw.Close(); } catch { /* ignore */ }
                _coverFullWindow = null;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Island window cleanup failed", ex);
        }
    }


    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 点击穿透：卡片外返回 HTTRANSPARENT
        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        ApplyTheme();
        ApplySize();
        ApplyCardAlignment();
        Reposition();
        if (_vm.IsVisible) ShowIsland(instant: true);
        else Hide();
    }


    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IslandViewModel.IsVisible):
                if (_vm.IsVisible) ShowIsland(instant: false);
                else HideIsland();
                ApplySize(); // 岛显示/隐藏时重新测量自动尺寸
                RefreshWave(); // 若启动时已有媒体在播放，确保波纹定时器在岛显示后启动
                break;
            case nameof(IslandViewModel.IsExpanded):
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageNavVisible)));
                AnimateSize();
                RefreshCopyToastTop();
                ApplyCoverTint(); // 展开/收起时同步封面取色呼吸（#8 动态主题）
                if (_vm.IsExpanded && _vm.LyricIndex >= 0)
                    Dispatcher.BeginInvoke(() => ScrollLyricsTo(_vm.LyricIndex), DispatcherPriority.Loaded);
                if (!_vm.IsExpanded)
                {
                    StopLyricsScroll(); // 收起时立即停止歌词补间，避免在隐藏状态下继续写入滚动位置
                    StopPageTransition(); // 收起时立即恢复单页可见，避免下次展开残留过渡状态
                    _compactRestoreTimer.Start(); // 收起后兜底恢复精确尺寸，避免多次切换后上下间距异常
                }
                break;
            case nameof(IslandViewModel.HasMultiplePages):
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageNavVisible)));
                break;
            case nameof(IslandViewModel.Pages):
                _pageDotSprings.Clear();
                _pageDotVisuals.Clear();
                StopPageTransition();
                break;
            case nameof(IslandViewModel.ActivePage):
                _expandedHeightDirty = true; // 新页面内容高度不同，过渡结束后重新测量
                if (!_pageTransitionRendering) ResetPageTransitionVisuals(); // 过渡中由动画独占控制
                // 参考项目切页只跑页面过渡，不重新跑展开动画；
                // 已展开时再调用 AnimateSize() 会先露出胶囊行/旧内容，造成闪页。
                if (_vm.IsExpanded)
                {
                    Dispatcher.BeginInvoke(ExpandedContent.ScrollToTop, DispatcherPriority.Loaded);
                    _pageResizeTimer.Stop();
                    _pageResizeTimer.Start(); // 过渡结束（约 0.55s）后再调整窗口高度
                }
                break;
            case nameof(IslandViewModel.LyricIndex):
                if (_vm.LyricIndex >= 0) QueueLyricsScroll(_vm.LyricIndex);
                break;
            case nameof(IslandViewModel.ShowLyricTranslation):
                // 翻译行显隐会改变当前行高度：切换后按新的行高重新把当前句对齐到视口中心
                if (_vm.IsExpanded && _vm.LyricIndex >= 0)
                    Dispatcher.BeginInvoke(() => ScrollLyricsTo(_vm.LyricIndex), DispatcherPriority.Loaded);
                break;
            case nameof(IslandViewModel.CompactItems):
                // 组件列表变化（如音量指示出现/消失、临时状态胶囊增删）时平滑调整尺寸
                if (!_vm.IsExpanded && _vm.IsVisible) AnimateCompactSize();
                break;
            case nameof(IslandViewModel.CurrentLyricText):
                // 当前歌词行变化时，若处于紧凑态则平滑调整宽度，避免长歌词被裁切/遮挡
                if (!_vm.IsExpanded && _vm.IsVisible) AnimateCompactSize();
                break;
            case nameof(IslandViewModel.HasCopyToast):
                RefreshCopyToastTop();
                PlayCopyToastAnimation();
                break;
            case nameof(IslandViewModel.HasActivePush):
                _expandedHeightDirty = true; // 推送内容会影响展开卡片高度，下次展开前重测（2.1.6）
                ApplySize();           // 确保窗口足够大（首次）
                AnimateCompactSize();  // 尺寸变化：弹簧动画，丝滑
                PlayPushCardAnimation(); // 上岛卡片：淡入 + 缩放动画
                PlayNoticeBellSwing();   // 普通通知：铃铛衰减摆动
                ApplyExpandedSectionVisibility();
                RaisePushThemeProps();
                break;
            case nameof(IslandViewModel.HasMedia):
                _expandedHeightDirty = true; // 媒体信息区出现/消失影响展开高度（2.1.6）
                ApplyExpandedSectionVisibility();
                RefreshWave();
                break;
            case nameof(IslandViewModel.HasMultipleSessions):
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MediaSessionPickerVisible)));
                break;
            case nameof(IslandViewModel.IsPlaying):
                RefreshWave();
                break;
            case nameof(IslandViewModel.Artwork):
                _expandedHeightDirty = true; // 封面加载完成可能改变展开内容高度（2.1.6）
                ApplyCoverTint();
                PlayCoverTransition(); // 切歌：封面交叉淡入 + 轻微缩放
                break;
        }
    }
}
