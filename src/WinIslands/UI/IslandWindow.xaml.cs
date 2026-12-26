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

/// <summary>
/// iOS 风格灵动岛窗口。
/// 透明宿主窗口提供固定画布（点击穿透），仅内部卡片（Card）形变：
/// 紧凑 = 340x56 胶囊；展开宽度统一 419，音乐页 140，功能页按内容自适应高度向下生长。
/// 动画只作用于单个元素，由 WPF 合成线程 60fps 驱动，避免窗口级 Resize 卡顿。
/// 点击穿透通过 WM_NCHITTEST 显式处理：卡片内可交互，卡片外穿透。
/// </summary>
public partial class IslandWindow : Window, INotifyPropertyChanged
{
    // 紧凑尺寸来自设置（可调）；展开尺寸统一，按参考画布整体放大后留足边距。
    /// <summary>字号缩放系数：整张卡片 LayoutTransform 缩放，逻辑尺寸 = 视觉尺寸 / 缩放比。</summary>
    private double FontScale => Math.Clamp(_settings.Current.FontScale, 0.8, 1.4);

    // 参考项目的展开画布：页面内容按 399×126 排版（DaozaiPageHost）。
    private const double ReferencePageWidth = 399.0;
    private const double ReferencePageHeight = 126.0;
    /// <summary>展开内容整体放大比例：画布连同字体/图标一起放大，不再挤在原来的小尺寸里。</summary>
    internal const double ExpandedContentScale = 1.15;
    /// <summary>
    /// 展开卡片统一视觉尺寸：放大后的画布 + 边框(2) + 内容边距(20/12) + 滚动区边距(8) + 页头(22) + 余量。
    /// 高度只是下限，打开时按实际内容测量，内容更高会自动加高，保证组件完整显示。
    /// </summary>
    private const double ReferenceExpandedWidth = 496.0;
    private const double ReferenceExpandedHeight = 215.0;
    // 打开/收起动画参数（Wacisland 同源弹簧：k=290、bounce=0.34，morph 弹簧 k×1.05/临界阻尼）
    // 统一在 WacislandMotion 中定义，由 IslandWindow.Animation.cs 驱动。
    /// <summary>展开内容在 ContentGrid 基础留白外额外增加的左右间距。</summary>
    private const double ExpandedContentExtraHorizontalMargin = 8.0;
    // 通知条与轻提示尺寸常量。
    private const double ReferenceNoticeWidth = 334.0;
    private const double ReferenceNoticeHeight = 44.0;
    private const double CopyToastHeight = 22.0;
    private const double CopyToastBottomGap = 8.0;
    // 展开尺寸按所在显示器工作区自动收缩（小屏/竖屏不被裁切），正常屏幕保持统一参考尺寸。
    private readonly double _expandedFitScale = 1.0;
    private readonly double _expandedMaxVisualHeight = double.PositiveInfinity;
    private double ExpandedHeight => ReferenceExpandedHeight * _expandedFitScale / FontScale;
    private double ManualCompactW => Math.Clamp(_settings.Current.CompactWidth / FontScale, 240 / FontScale, 520 / FontScale);
    private double ManualCompactH => Math.Clamp(_settings.Current.CompactHeight / FontScale, 48 / FontScale, 140 / FontScale);
    /// <summary>
    /// 紧凑态最大视觉宽度（使用时除以 FontScale 得到逻辑上限）：
    /// 无推送时保持 800 上限避免岛过宽；有上岛推送时放宽到所在显示器工作区宽度（留边距），
    /// 保证长通知出现时右侧组件（媒体按钮/时钟等）不被 ClipToBounds 裁切、文字完整显示。
    /// </summary>
    private double MaxCompactVisualWidth
    {
        get
        {
            if (!_vm.HasActivePush) return 800;
            try
            {
                var workW = ScreenHelper.DpiWorkArea(_screen).Width;
                return Math.Max(800, workW - 48); // 左右各留 24 边距，避免贴到屏幕边缘
            }
            catch
            {
                return 800;
            }
        }
    }

    /// <summary>
    /// 实测紧凑内容宽度（岛可见时精确贴合组件）。
    /// 岛隐藏/未布局时返回「估算与手动值取较大者」，避免启动瞬间 Card 过窄导致组件挤压、显示不完整。
    /// </summary>
    private double MeasureCompactWidthNow()
    {
        var fallback = Math.Max(_vm.EstimatedCompactWidth, ManualCompactW);
        try
        {
            if (!IsLoaded || !_vm.IsVisible) return fallback;
            // 回归修复：动画期间 PillRow 带有显式 Width（固定行宽避免逐帧重排）。
            // FrameworkElement.Measure 会把显式 Width 直接当成 DesiredSize 返回，
            // 于是 (DesiredSize + 56) 每次调用都会把紧凑宽度再撑大约 56px；
            // 多次展开/收起后卡片会一路涨到 800px，超出宿主窗口被裁成直角。
            // 测量自然内容宽度前必须临时解除显式宽度，避免把上一轮结果当成内容。
            var pinnedWidth = PillRow.Width;
            PillRow.Width = double.NaN;
            PillRow.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            var w = PillRow.DesiredSize.Width;
            PillRow.Width = pinnedWidth;
            // 字号缩放：逻辑宽度按比例缩小，卡片渲染时再放大，最终视觉宽度不变
            return double.IsFinite(w) && w >= 20
                ? Math.Clamp((w + 56) / FontScale, 240 / FontScale, MaxCompactVisualWidth / FontScale)
                : fallback; // 总留白 56（左侧 22 + 右侧 24，右侧略多）
        }
        catch
        {
            return fallback;
        }
    }

    private double _noPushCompactW;
    private bool _noPushWValid;

    /// <summary>通知态固定使用参考项目的 334px 宽度，不再按内容自适应撑宽。</summary>
    private double PushCardCompactWidth() => ReferenceNoticeWidth / FontScale;

    /// <summary>估算多行文本的最宽单行宽度：中文/全角按 cjkPx，ASCII 按 asciiPx（换行符按行分离取最大值）。</summary>
    private static double TextW(string? s, double cjkPx, double asciiPx)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        double max = 0;
        foreach (var line in s.Split('\n'))
        {
            double w = 0;
            foreach (var ch in line) w += ch > 0x2E7F ? cjkPx : asciiPx;
            if (w > max) max = w;
        }
        return max;
    }


    /// <summary>
    /// 紧凑宽度：有推送时取「实测（含推送卡片实际布局宽）」与「估算（无推送基准 + 推送宽）」的较大者。
    /// 实测保证任何文本都放得下（不依赖估算精度），估算兜底布局时序（首帧未布局时实测可能偏小）。
    /// </summary>
    private double CompactWidth
    {
        get
        {
            if (_vm.HasActivePush) return ReferenceNoticeWidth / FontScale;
            if (!_settings.Current.CompactWidthAuto) return ManualCompactW;
            var autoW = MeasureCompactWidthNow();
            if (_vm.HasActivePush)
            {
                var estBase = _noPushWValid ? _noPushCompactW : Math.Max(autoW, ManualCompactW);
                var estimated = estBase + PushCardCompactWidth();
                return Math.Clamp(Math.Max(autoW, estimated), 240 / FontScale, MaxCompactVisualWidth / FontScale);
            }
            _noPushCompactW = autoW;
            _noPushWValid = true;
            return autoW;
        }
    }
    private double _noPushCompactH;   // 无上岛推送时的紧凑高度（缓存）
    private bool _noPushHValid;

    /// <summary>
    /// 紧凑高度：有上岛推送时以推送内容高度为准（无推送基准高度 与「推送卡片高度 + 上下内边距(6+6)」取较大者），
    /// 保证副标题/正文/进度/按钮完整显示，不再被 ClipToBounds 上下裁切、文字上移。
    /// </summary>
    private double CompactHeight
    {
        get
        {
            if (_vm.HasActivePush) return ReferenceNoticeHeight / FontScale;
            if (!_settings.Current.CompactHeightAuto) return ManualCompactH; // 手动模式：高度恒定
            if (_vm.HasActivePush)
            {
                var pushVisualH = _vm.PushCompactHeight;                          // 推送卡片内容高度（视觉 DIP）
                var baseVisualH = _noPushHValid ? _noPushCompactH * FontScale
                                                : Math.Clamp(_vm.EstimatedCompactHeight, 48, 224);
                var visual = Math.Clamp(Math.Max(baseVisualH, pushVisualH + 12), 48, 236); // +12 = ContentGrid 上下 Margin 6+6
                return visual / FontScale;
            }
            _noPushCompactH = _vm.EstimatedCompactHeight / FontScale;
            _noPushHValid = true;
            return _noPushCompactH;
        }
    }
    private double ExpandedWidth => ReferenceExpandedWidth * _expandedFitScale / FontScale;
    private double ExpandedVisualWidth => ReferenceExpandedWidth * _expandedFitScale;

    private const int WM_NCHITTEST = 0x0084;
    private const int HTCLIENT = 1;
    private const int HTTRANSPARENT = -1;

    private readonly IslandViewModel _vm;
    private readonly ThemeService _theme;
    private readonly SettingsService _settings;
    private readonly System.Windows.Forms.Screen _screen;
    private readonly DispatcherTimer _collapseTimer;
    private readonly DispatcherTimer _compactRestoreTimer;
    private readonly DispatcherTimer _hoverExpandTimer;
    private readonly DispatcherTimer _pageResizeTimer;
    private readonly DispatcherTimer _memoryTrimTimer;
    private readonly EventHandler _onThemeChanged;      // 具名处理器：窗口关闭时可退订，防泄漏
    private readonly EventHandler<AppSettings> _onSettingsChanged;
    // 页面切换过渡常量。
    private const double DaozaiPageSlideDistance = 46.0;
    private const double DaozaiPageOldSlideDistance = 18.0;
    private const double DaozaiPageTransitionSeconds = 0.55;
    private const double DaozaiPageGhostSeconds = 0.12;
    private const int DaozaiWheelIdleResetMs = 180;
    private const int DaozaiWheelThreshold = 8;
    private const int DaozaiWheelNavigationIntervalMs = 200;

    private double _pageWheelDelta;
    private long _pageWheelLastTick;
    private long _pageWheelNavigationTick;
    private readonly DaozaiPageSpring _pageSlideSpring = new(0.0, 260.0, 0.92);
    private readonly Dictionary<IslandPage, DaozaiPageSpring> _pageDotSprings = new();
    private readonly Dictionary<IslandPage, Border> _pageDotVisuals = new();
    private readonly System.Diagnostics.Stopwatch _pageTransitionClock = System.Diagnostics.Stopwatch.StartNew();
    private IslandPage? _pageTransitionFrom;
    private IslandPage? _pageTransitionTo;
    private int _pageTransitionDirection;
    private double _pageTransitionStartSeconds;
    private double _pageTransitionLastSeconds;
    private bool _pageTransitionRendering;
    private bool _pageTransitionVisualComplete;

    private bool _waveRendering;                  // 波纹渲染中（已挂接合成帧事件）
    private DispatcherTimer? _waveTimer;                  // 低功耗模式：波纹定时器（~120fps）
    private double _lastWaveTime;
    private double _nextWaveFrameTime;
    private string _cachedWaveStyle = "Bars";
    private string? _appliedWaveStyle;
    private double _cachedWaveHeight = 1.0;
    private int _cachedWaveFps = 120;                 // 当前波形帧率目标
    private bool _cachedWaveLowPower;                 // 2.3.9: 当前波形低功耗开关（OnWaveFrame 热路径直接读取，免每帧 setting 属性访问）
    private readonly System.Diagnostics.Stopwatch _waveClock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<ScaleTransform> _waveBarsExpanded = new();
    private readonly List<ScaleTransform> _waveBarsCompact = new();
    // 备选波纹样式（频谱/环形/粒子）
    private readonly List<ScaleTransform> _waveSpectrumExpanded = new();
    private readonly List<ScaleTransform> _waveSpectrumCompact = new();
    private ScaleTransform? _waveRingScaleExpanded;
    private ScaleTransform? _waveRingScaleCompact;
    private readonly List<TranslateTransform> _waveParticleTransformsExpanded = new();
    private readonly List<TranslateTransform> _waveParticleTransformsCompact = new();
    // v2.5.5: 相位偏移打包为单数组（Math.SinCos 生成）——逐帧每元素一次数组读取、静态初始化三角调用减半
    private static readonly (double Sin, double Cos)[] WaveOffsets09 = WaveMath.BuildWaveOffsets(0.9, 32);
    private static readonly (double Sin, double Cos)[] WaveOffsets13 = WaveMath.BuildWaveOffsets(1.3, 32);
    private bool _animationSurfaceActive;
    private bool _cardLayoutRoundingBeforeAnimation = true;
    private bool _cardSnapsBeforeAnimation = true;
    private Storyboard? _currentStoryboard;
    // 3.1.7：展开/收起唯一状态权威。旧动画迟到的完成回调会被代数校验丢弃。
    private readonly IslandMotionStateMachine _motion = new();
    private IslandMotionTicket _cardTicket = IslandMotionTicket.None;
    // 收尾后的渲染帧守护：连续若干帧校验圆角，发现退化立即强制修正。
    private int _shapeGuardFrames;
    private bool _shapeGuardHooked;
    private RectangleGeometry? _cardClip;   // 圆角裁剪几何：动画中亚像素尺寸把圆角渲染成方框，用它从根源裁出圆角边界
    private bool _visibilityRefreshQueued;
    private bool _compactAnimationValid;
    private double _compactAnimationWidth;
    private double _compactAnimationHeight;
    // ── 卡片展开/收起物理动画 ──────────────────────────────────────
    // 宽/高/圆角/morph 改用 Wacisland（GEORGEWWWU/Wacisland）同源弹簧：同刚度同回弹、
    // 可打断、按 morph 进度做内容淡入与过渡模糊。窗口位置 / 推送卡片仍用 IOSSpring。
    private IslandCardMorph? _cardMorph;
    private bool _cardAnimating;          // 卡片弹簧进行中（声波 / 取色渲染让路）
    private double _cardTargetW;
    private double _cardTargetH;
    private Action? _cardSpringCompleted; // 卡片弹簧收敛后的完成回调（兼容旧 Storyboard 语义）
    // 展开目标高度：音乐页固定为参考高度，其他页按内容测量；保留缓存/脏标记，
    // 避免展开动画期间反复布局。内容变化置脏，下一次展开或切换页面时重新测量。
    private double _expandedTargetHeight = double.NaN;
    private bool _expandedHeightValid;
    private bool _expandedHeightDirty = true;
    private IOSSpring? _posLSpring;       // 窗口 Left 弹簧
    private IOSSpring? _posTSpring;       // 窗口 Top 弹簧
    private IOSSpring? _pushOpacitySpring;// 推送卡片透明度弹簧
    private IOSSpring? _pushScaleSpring;  // 推送卡片缩放弹簧
    private Storyboard? _coverTransitionStoryboard;
    private Storyboard? _pushCardStoryboard;
    private Storyboard? _copyToastStoryboard;
    private Storyboard? _expandTintAnimSb;               // 展开色层不透明度动画（可随时重开/停止）
    /// <summary>展开态展开色层叠加目标不透明度：从基础 88% 叠加到 ≈97%（随用户 Opacity 缩放）。</summary>
    private double ExpandTintTargetOpacity
    {
        get
        {
            var op = Math.Clamp(_theme.Opacity, 0.3, 1.0);
            var denom = 1.0 - 0.88 * op;
            if (denom < 0.05) return 1.0;
            return Math.Clamp(0.09 * op / denom, 0, 1);
        }
    }

    /// <summary>2.2.0: ReduceMotion 开关，供文本切换过渡判断是否退化为直接切换。</summary>
    internal bool IsReduceMotionEnabled => _settings.Current.ReduceMotion;

    /// <summary>展开内容交错过渡区块（自上而下）：上岛推送 / Hero / 封面标题 / 进度 / 控制 / 歌词快捷 / 歌词 / 快捷操作。
    /// 1.2.1：展开时依次淡入上移、收起时反向淡出下移，仿 iOS 灵动岛错峰进出。</summary>
    private (FrameworkElement El, TranslateTransform Tr)[] _cascadeBlocks = Array.Empty<(FrameworkElement, TranslateTransform)>();

    /// <summary>为展开内容各区块挂接位移变换（供交错过渡动画使用）。</summary>
    private static (FrameworkElement, TranslateTransform)[] BuildCascadeBlocks(params FrameworkElement?[] els)
    {
        var list = new List<(FrameworkElement, TranslateTransform)>(els.Length);
        foreach (var el in els)
        {
            if (el is null) continue;
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            if (el.RenderTransform is not TranslateTransform tr)
            {
                tr = new TranslateTransform();
                el.RenderTransform = tr;
            }
            list.Add((el, tr));
        }
        return list.ToArray();
    }

    /// <summary>ReduceMotion / 兜底：直接设置所有交错区块的透明度与位移，跳过动画。</summary>
    private void ApplyCascadeState(double opacity, double y)
    {
        foreach (var (el, tr) in _cascadeBlocks)
        {
            el.Opacity = opacity;
            tr.Y = y;
        }
    }
    /// <summary>
    /// iOS content parallax (2.1.0): the expanded content's scale + vertical offset
    /// are driven by the same spring as its opacity, so text visibly "grows into place"
    /// while expanding and gently retreats while collapsing - matching the card morph
    /// instead of statically fading in/out.
    /// </summary>
    private double _lastContentScale = 1.0;  // dedup cache (2.2.17)
    private double _lastContentY = 0.0;
    private bool _contentParallaxWrote;

    private void ApplyContentParallax(double v, bool expand)
    {
        if (ExpandedScale is null || ExpandedTranslate is null) return;
        var (scale, y) = CrossFadeCurves.ContentParallax(v, expand);
        // 2.2.17: shared sub-pixel dedup - the content pose used to be rewritten
        // every frame (even the constant-zero Y), forcing render-transform
        // invalidation at rest. Static/tail frames now skip the write entirely.
        if (!CrossFadeCurves.ShouldWriteParallax(ref _contentParallaxWrote,
                ref _lastContentScale, ref _lastContentY, scale, y))
            return;
        ExpandedScale.ScaleX = scale;
        ExpandedScale.ScaleY = scale;
        ExpandedTranslate.Y = y;
    }

    /// <summary>Snap parallax transforms back to neutral at settle.</summary>
    private void ResetContentParallax()
    {
        if (ExpandedScale is not null) ExpandedScale.ScaleX = ExpandedScale.ScaleY = 1;
        if (ExpandedTranslate is not null) ExpandedTranslate.Y = 0;
        if (PillRowScale is not null) PillRowScale.ScaleX = PillRowScale.ScaleY = 1;
        if (PillRowTranslate is not null) PillRowTranslate.Y = 0;
        _pillParallaxWrote = false;
        _lastPillScale = 1;
        _lastPillY = 0;
        _contentParallaxWrote = false;
        _lastContentScale = 1;
        _lastContentY = 0;
    }

    /// <summary>Pill-row iOS parallax (2.2.15): the compact pill row lifts away as the
    /// card expands and drops back to rest while collapsing, driven by the same
    /// fade-spring value as its own opacity (moves WITH the card, never pops on its
    /// own timeline). Dedup-guarded so static frames do not rewrite transforms.</summary>
    private double _lastPillScale = 1.0;   // dedup cache (2.2.15)
    private double _lastPillY = 0.0;
    private bool _pillParallaxWrote;

    private void ApplyPillRowParallax(double v, bool expand)
    {
        if (PillRowScale is null || PillRowTranslate is null) return;
        var (scale, y) = CrossFadeCurves.PillRowParallax(v, expand);
        // 2.2.17: shared sub-pixel dedup (same thresholds as content parallax).
        if (!CrossFadeCurves.ShouldWriteParallax(ref _pillParallaxWrote,
                ref _lastPillScale, ref _lastPillY, scale, y))
            return;
        PillRowScale.ScaleX = scale;
        PillRowScale.ScaleY = scale;
        PillRowTranslate.Y = y;
    }
    private Storyboard? _positionStoryboard;   // 位置动画独占：连续重定位先停旧动画
    private HwndSource? _hwndSource;
    private CoverFullScreenWindow? _coverFullWindow;   // #2 封面沉浸：全屏封面预览窗口

    // ── #8 动态主题：封面取色背景缓慢呼吸（60fps 合成帧驱动，仅在展开+取色开启时运行）──
    private System.Windows.Media.Color? _tintCoverColor;   // 已采样的封面主色（变化时重建 brush）
    private LinearGradientBrush? _tintBrush;               // 封面取色渐变（缓存，避免每帧重建 GC）
    private GradientStop? _tintStop0;
    private GradientStop? _tintStop1;
    private long _tintPhaseTicks;
    // 封面取色缓存：避免展开/收起时重复采样同一封面
    private ImageSource? _lastSampledArtwork;
    private System.Windows.Media.Color? _lastSampledColor;                        // 呼吸相位起点
    private bool _tintRenderingSubscribed;
    private DispatcherTimer? _tintTimer;
    private static readonly CubicEase CachedCubicEaseOut = CreateCubicEase(EasingMode.EaseOut);
    private static readonly CubicEase CachedCubicEaseIn = CreateCubicEase(EasingMode.EaseIn);
    private static readonly SpringEase CachedSpringEase = FreezeEase(new SpringEase { Damping = 11, Stiffness = 220, Mass = 1 });
    // 收起专用弹簧：高阻尼（ζ≈0.86，过冲量 <1%）——收紧时丝滑收敛、几乎无 Q 弹，接近 Apple 收起质感
    private static readonly SpringEase CachedCollapseEase = FreezeEase(new SpringEase { Damping = 26, Stiffness = 230, Mass = 1 });
    private static readonly SoftSpringEase CachedSoftEase = FreezeEase(new SoftSpringEase { Damping = 15, Stiffness = 220, Mass = 1 });
    private static readonly SoftSpringEase CachedSoftEaseSmooth = FreezeEase(new SoftSpringEase { Damping = 18, Stiffness = 250, Mass = 1 });
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DependencyProperty, PropertyPath> AnimationPathCache = new();
    private static readonly ElasticEase CachedElasticEase = FreezeEase(new ElasticEase { Oscillations = 1, Springiness = 6, EasingMode = EasingMode.EaseOut });

    private static T FreezeEase<T>(T ease) where T : Freezable
    {
        ease.Freeze();
        return ease;
    }

    private static CubicEase CreateCubicEase(EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        ease.Freeze();
        return ease;
    }
    // 缓存上岛推送画刷（避免每次属性访问都 new SolidColorBrush）
    private Brush? _cachedPushBg, _cachedPushBorder, _cachedPushFg, _cachedPushSecondary;
    private bool _pushDarkCache;
    // 缓存歌词画刷（避免每次访问都 new SolidColorBrush）
    private Brush? _cachedExpLyricBase, _cachedExpLyricHL, _cachedCmpLyricBase, _cachedCmpLyricHL;
    private string? _cachedLyricBaseHex, _cachedLyricHLHex;
    private bool _lyricBrushDark;

    // 2.4.4：动画时长 / 低功耗缩放缓存——设置变更时经 Changed 事件刷新，
    // 展开/收起、尺寸、位置、歌词滚动等动画启动点不再每帧走 _settings.Current
    // 属性链 + Math.Clamp + 除法，直接命中缓存常量。
    private double _animDurScale = 1.0;   // Clamp(Duration,300,1400) / 700
    private double _animLowPowerMp = 1.0; // LowPowerMode ? 0.65 : 1.0
    private int _animBaseMs = 700;        // Clamp(Duration,300,1400)


    public System.Windows.Forms.Screen Screen { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Theme passthrough for XAML bindings.
    public Brush TextPrimary => _theme.TextPrimary;
    public Brush TextSecondary => _theme.TextSecondary;
    public Brush AccentBrush => _theme.AccentBrush;
    public Brush AccentBorderBrush => _theme.AccentBorderBrush;
    public Brush CardBackground => _theme.CardBackground;
    public Brush CardBorder => _theme.CardBorder;
    public Brush ButtonHoverBrush => _theme.ButtonHoverBrush;
    public Brush SliderTrackBrush => _theme.SliderTrackBrush;
    public Brush SliderThumbBrush => _theme.SliderThumbBrush;

    // ── 经典黑皮肤色值直通（颜色/按钮/页码豆统一取色）──
    public bool IsDaozai => _theme.IsDaozai;
    public bool KeepExpandedForPreview { get; set; }
    /// <summary>
    /// 顶部菜单栏 AppBar 占去的高度（DIP）。灵动岛仍然贴着屏幕顶端、位于菜单栏中央的预留位置，
    /// 所以计算 Y 时要抵消这段工作区收缩，不能把岛挤到菜单栏下面。
    /// </summary>
    public double TopAppBarOverlap { get; set; }

    /// <summary>当前卡片的圆角半径（DIP）；随展开 / 收起实时变化，菜单栏缺口的圆角据此贴合。</summary>
    public double CurrentCardCornerRadius
    {
        get
        {
            try
            {
                var r = Card.CornerRadius.TopLeft;
                if (double.IsFinite(r) && r >= 0) return r;
            }
            catch { /* 忽略 */ }
            return 0;
        }
    }

    /// <summary>
    /// 当前卡片在屏幕上的可见矩形（DIP）。卡片宽度随展开 / 收起实时形变；
    /// 菜单栏的「灵动岛缺口」按这个矩形逐帧调整宽窄与位置。
    /// </summary>
    public Rect CurrentCardScreenRect
    {
        get
        {
            try
            {
                if (!IsVisible) return Rect.Empty;
                var w = Card.Width;
                var h = Card.Height;
                if (!(w > 1.0) || !(h > 1.0) || !double.IsFinite(w) || !double.IsFinite(h))
                {
                    w = Card.ActualWidth;
                    h = Card.ActualHeight;
                }
                if (!(w > 1.0) || !(h > 1.0) || !double.IsFinite(w) || !double.IsFinite(h)) return Rect.Empty;
                var origin = Card.TranslatePoint(new Point(0, 0), this);
                return new Rect(Left + origin.X, Top + origin.Y, w, h);
            }
            catch { return Rect.Empty; }
        }
    }

    private double _previewScale = 1.0;
    /// <summary>
    /// Diagnostic-only (--screenshot-scale): lays the whole island out at an integer scale so
    /// store/promo screenshots stay vector-crisp instead of being upscaled from 100% DPI.
    /// </summary>
    public double PreviewScale
    {
        get => _previewScale;
        set
        {
            var scale = double.IsFinite(value) && value > 0.05 ? value : 1.0;
            if (Math.Abs(scale - _previewScale) < 0.001) return;
            _previewScale = scale;
            Root.LayoutTransform = Math.Abs(scale - 1.0) < 0.001
                ? Transform.Identity
                : new ScaleTransform(scale, scale);
            EnsureWindowSizeFits();
            Reposition();
        }
    }

    public bool PageNavVisible => _vm.IsExpanded && _vm.HasMultiplePages;
    public Brush DaozaiSurfaceBrush => _theme.DaozaiSurfaceBrush;
    public Brush DaozaiButtonBrush => _theme.DaozaiButtonBrush;
    public Brush DaozaiButtonHoverBrush => _theme.DaozaiButtonHoverBrush;
    public Brush DaozaiDotBrush => _theme.DaozaiDotBrush;
    public Brush DaozaiGreenBrush => _theme.DaozaiGreenBrush;
    public Brush DaozaiRedBrush => _theme.DaozaiRedBrush;
    public Brush DaozaiBlueBrush => _theme.DaozaiBlueBrush;
    public Brush DaozaiPurpleBrush => _theme.DaozaiPurpleBrush;








    private void ApplyCardAlignment()
    {
        Card.HorizontalAlignment = _settings.Current.Position == IslandPosition.Right
            ? System.Windows.HorizontalAlignment.Right
            : System.Windows.HorizontalAlignment.Center;
        Card.Margin = _settings.Current.Position == IslandPosition.Right
            ? new Thickness(0, 0, 4, 0)
            : new Thickness(0);
    }



}
