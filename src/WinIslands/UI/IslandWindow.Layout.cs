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
    /// <summary>按设置调整窗口与卡片尺寸（紧凑/展开）。仅当窗口尺寸真正变化时才重定位，
    /// 避免上锁/其它设置变更把用户拖动后的位置弹回默认。</summary>
    /// <summary>
    /// 确保透明窗口尺寸足够容纳当前卡片（含紧凑态自动宽度），
    /// 否则卡片超出窗口边界会被裁剪。紧凑卡片视觉宽度 = CompactWidth × FontScale。
    /// </summary>
    private double MeasureExpandedTargetHeight()
    {
        // 展开内容（页头 + 推送详情 + 页面画布 + 分页圆点）全部参与测量：
        // 卡片高度取「实测内容高度」与统一最小高度的较大值，任何页面都不会被裁掉。
        var minHeight = ExpandedHeight;
        var contentWidth = Math.Max(120, ExpandedWidth - 20 - ExpandedContentExtraHorizontalMargin);
        ExpandedContent.Width = contentWidth;
        ExpandedContent.Measure(new System.Windows.Size(contentWidth, double.PositiveInfinity));
        var measured = ExpandedContent.DesiredSize.Height;
        if (!double.IsFinite(measured) || measured <= 0) measured = minHeight;
        var requestedMax = Math.Max(minHeight, Math.Clamp(_settings.Current.MaxExpandedHeight, 240, 1200) / FontScale);
        var screenMax = double.IsFinite(_expandedMaxVisualHeight) ? _expandedMaxVisualHeight / FontScale : requestedMax;
        var maxHeight = Math.Max(minHeight, Math.Min(requestedMax, screenMax));
        return Math.Clamp(measured + 4, minHeight, maxHeight);
    }

    private void EnsureWindowSizeFits(double? knownCompactWidth = null, double? expandedVisualHeight = null)
    {
        if (!IsLoaded) return;
        // 展开：统一宽度 + 实测高度（失败时回退到统一高度）；紧凑：至少容纳展开宽度，
        // 推送卡片更宽时继续放大窗口，避免右侧组件被裁切。
        var compactWidth = knownCompactWidth ?? CompactWidth;
        var compactHeight = CompactHeight;
        var w = _vm.IsExpanded ? ExpandedVisualWidth : Math.Max(ExpandedVisualWidth, compactWidth * FontScale);
        // 宿主窗口必须始终容纳当前（含动画中的）卡片；否则 Root 会把卡片左右裁掉，
        // 圆角因此变成直角（快速展开/收起 + 宽度变化时最容易复现）。
        if (Card is not null && double.IsFinite(Card.ActualWidth) && Card.ActualWidth > 0)
            w = Math.Max(w, Card.ActualWidth);
        var expandedMinHeight = ReferenceExpandedHeight * _expandedFitScale;
        var h = _vm.IsExpanded
            ? Math.Max(expandedMinHeight, expandedVisualHeight ?? expandedMinHeight)
            : Math.Max(expandedMinHeight, compactHeight * FontScale);
        w *= _previewScale;
        h *= _previewScale;
        if (Math.Abs(Width - w) > 0.5 || Math.Abs(Height - h) > 0.5)
        {
            Width = w;
            Height = h;
            Dispatcher.BeginInvoke(Reposition, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    public void ApplySize()
    {
        if (_resizing) return; // 边缘缩放拖拽中：不被内容变化触发的重排覆盖实时尺寸
        // 窗口固定为能容纳最大推送卡片/展开内容的大小：推送时只需动画 Card 形变，避免窗口级 Resize 卡顿
        var targetCompactWidth = CompactWidth;
        var targetCompactHeight = CompactHeight;
        if (_vm.IsExpanded)
        {
            if (!_expandedHeightValid || _expandedHeightDirty)
            {
                _expandedTargetHeight = MeasureExpandedTargetHeight();
                _expandedHeightValid = true;
                _expandedHeightDirty = false;
            }
            EnsureWindowSizeFits(targetCompactWidth, _expandedTargetHeight * FontScale);
        }
        else
        {
            EnsureWindowSizeFits(targetCompactWidth);
        }
        if (!_vm.IsExpanded)
        {
            // 3.1.7：动画进行中不再和弹簧抢写尺寸；仅在没有卡片动效时直接落位。
            if (!IsAnyCardMotionInFlight)
            {
                Card.Width = targetCompactWidth;
                Card.Height = targetCompactHeight;
                FinalizeCardShape(targetCompactWidth, targetCompactHeight, force: true);
                ArmShapeGuard(3);
            }
        }
        // 自动调节尺寸时：胶囊行左侧额外留白（左侧横向距离更大），手动模式保持对称
        PillRow.Margin = _settings.Current.CompactWidthAuto
            ? new Thickness(8, 0, 0, 0)
            : new Thickness(0);
        // 60fps 优化：紧凑行固定为紧凑内容宽度，展开/收起动画期间不随 Card 宽度变化逐帧重排
        UpdateCompactContentWidth(targetCompactWidth);
    }

    /// <summary>应用外观参数：圆角 / 字体 / 字号缩放。字号缩放作用于整张卡片（LayoutTransform），
    /// 逻辑尺寸同步除以缩放比，最终视觉尺寸与设置一致、不溢出不裁剪。</summary>
    /// <summary>Rebuilds the LyricLineText style using fixed reference metrics and current brushes.
    /// WPF cannot bind DoubleAnimation.To, so the current-line grow/shrink storyboard is built in code.</summary>
    private void UpdateLyricLineStyle()
    {
        try
        {
            if (LyricsList is null) return;
            var baseSize = LyricBaseFontSize;
            var currentSize = LyricCurrentFontSize;
            var lineHeight = LyricLineHeight;
            var margin = LyricLineMargin;
            var baseBrush = ExpandedLyricBaseBrush;
            var highlightBrush = ExpandedLyricHighlightBrush;

            // 2.1.2：当前行强调改为「渲染级缩放」（LyricEmphasis），不再动画 FontSize。
            // FontSize 会触发测量/布局，放大的行挤压相邻行、触发换行，列表回流导致跳动；
            // 只缩放 RenderTransform 时行高不变、页面不回流，文字过渡丝滑且零布局开销。
            var targetScale = Math.Min(LyricEmphasis.ComputeTargetScale(baseSize, currentSize), 1.06);
            const double emphasisMs = 240;

            var style = new Style(typeof(AppleMusicLyricLine));
            style.Setters.Add(new Setter(System.Windows.Controls.Control.FontSizeProperty, baseSize));
            style.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty, baseBrush));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, margin));
            style.Setters.Add(new Setter(AppleMusicLyricLine.LineHeightProperty, lineHeight));
            style.Setters.Add(new Setter(UIElement.OpacityProperty, LyricEmphasis.OpacityBase)); // 2.3.2：与渲染映射常量保持一致
            style.Setters.Add(new Setter(UIElement.RenderTransformOriginProperty, new Point(0.5, 0.5)));
            style.Setters.Add(new Setter(LyricEmphasis.TargetScaleProperty, targetScale));
            style.Setters.Add(new Setter(LyricEmphasis.DurationMsProperty, emphasisMs));

            // 2.3.2：不透明度已由 LyricEmphasis 的归一化进度弹簧统一驱动（与缩放完全同步），
            // 此处不再追加固定时长的淡入淡出 Storyboard，避免文字"额外弹出"与双重动画。
            var trigger = new DataTrigger
            {
                Binding = new System.Windows.Data.Binding(nameof(LyricLineViewModel.IsCurrent)) { Mode = BindingMode.OneWay },
                Value = true,
            };
            trigger.Setters.Add(new Setter(System.Windows.Controls.Control.FontWeightProperty, FontWeights.Bold));
            trigger.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty, highlightBrush));
            trigger.Setters.Add(new Setter(LyricEmphasis.IsCurrentProperty, true));
            style.Triggers.Add(trigger);

            // 背景和声：比主歌词更小、更淡，避免抢主行视觉焦点
            var backgroundTrigger = new DataTrigger
            {
                Binding = new System.Windows.Data.Binding(nameof(LyricLineViewModel.IsBackground)) { Mode = BindingMode.OneWay },
                Value = true,
            };
            backgroundTrigger.Setters.Add(new Setter(System.Windows.Controls.Control.FontSizeProperty, Math.Max(8.0, baseSize * 0.85)));
            backgroundTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, LyricEmphasis.OpacityBase * 0.7));
            style.Triggers.Add(backgroundTrigger);

            Resources["LyricLineText"] = style;
        }
        catch (Exception ex)
        {
            AppLogger.Error("UpdateLyricLineStyle failed", ex);
        }
    }

    /// <summary>按真实布局边距更新紧凑内容宽度，避免右侧文字和媒体按钮被裁切。</summary>
    private void UpdateCompactContentWidth(double? knownCompactWidth = null)
    {
        var horizontalChrome = ContentGrid.Margin.Left + ContentGrid.Margin.Right
            + PillRow.Margin.Left + PillRow.Margin.Right;
        PillRow.Width = Math.Max(80, (knownCompactWidth ?? CompactWidth) - horizontalChrome);
    }

    /// <summary>卡片尺寸变化时同步圆角裁剪几何（防止亚像素尺寸导致圆角变方框）。</summary>
    private void OnCardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 动画期间宽、高由不同弹簧推进；SizeChanged 只负责非动画态。动画帧末统一
        // 在 OnSpringFrameUpdated 中提交裁剪，避免先到的宽度帧搭配旧高度写出矩形几何。
        if (!_cardAnimating)
            FinalizeCardShape(Card.Width, Card.Height);
        RefreshCopyToastTop();
    }

    /// <summary>裁剪尺寸优先使用目标/弹簧尺寸，布局尚未完成时再用 Actual 尺寸兜底。</summary>
    internal static double ResolveCardClipLength(double preferred, double fallback)
    {
        if (double.IsFinite(preferred) && preferred > 0) return preferred;
        if (double.IsFinite(fallback) && fallback > 0) return fallback;
        return 1;
    }

    /// <summary>同步裁剪矩形。尺寸变化时立即执行，避免收回动画结束后仍沿用展开态的旧矩形。</summary>
    private bool SyncCardClipRect(double? preferredWidth = null, double? preferredHeight = null)
    {
        if (_cardClip is null || Card is null) return false;
        var w = ResolveCardClipLength(preferredWidth ?? Card.Width, Card.ActualWidth);
        var h = ResolveCardClipLength(preferredHeight ?? Card.Height, Card.ActualHeight);
        if (Math.Abs(_cardClip.Rect.Width - w) < 0.5
            && Math.Abs(_cardClip.Rect.Height - h) < 0.5)
            return false;
        _cardClip.Rect = new Rect(0, 0, w, h);
        return true;
    }

    /// <summary>
    /// 重建圆角裁剪 RectangleGeometry 并强制重绘卡片/玻璃层，让动画收尾后圆角干净利落。
    /// <paramref name="radiusOverride"/> 用于 Wacisland 展开动画：圆角由独立弹簧驱动
    /// （每帧传入弹簧值，按 [4, min(w,h)/2] 钳制）；静止/收尾时不传，按高度推导。
    /// </summary>
    private void FinalizeCardShape(double? preferredWidth = null, double? preferredHeight = null, bool force = false, double? radiusOverride = null)
    {
        if (_cardClip is null || Card is null) return;
        try
        {
            var w = ResolveCardClipLength(preferredWidth ?? Card.Width, Card.ActualWidth);
            var h = ResolveCardClipLength(preferredHeight ?? Card.Height, Card.ActualHeight);
            var r = radiusOverride.HasValue
                ? WacislandMotion.ClampRadius(radiusOverride.Value, w, h)
                : ComputeRuntimeRadius(h);
            var rounded = new CornerRadius(r);
            var rectChanged = force
                || Math.Abs(_cardClip.Rect.Width - w) >= 0.001
                || Math.Abs(_cardClip.Rect.Height - h) >= 0.001;
            var radiusChanged = force
                || Math.Abs(_cardClip.RadiusX - r) >= 0.05
                || Math.Abs(_cardClip.RadiusY - r) >= 0.05
                || Math.Abs(Card.CornerRadius.TopLeft - r) >= 0.05
                || (ExpandTintLayer is not null && Math.Abs(ExpandTintLayer.CornerRadius.TopLeft - r) >= 0.05);
            if (!rectChanged && !radiusChanged)
                return;

            if (force)
            {
                // Rebuild on completion: WPF can cache the old rectangular clip geometry.
                var rebuiltClip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
                _cardClip = rebuiltClip;
                Card.Clip = rebuiltClip;
            }
            else if (rectChanged)
            {
                _cardClip.Rect = new Rect(0, 0, w, h);
            }

            // There must be exactly one radius writer. It always follows the current
            // animated height, so a shrinking card can never briefly become rectangular.
            _cardClip.RadiusX = r;
            _cardClip.RadiusY = r;
            Card.CornerRadius = rounded;
            if (ExpandTintLayer is not null) ExpandTintLayer.CornerRadius = rounded;
            _lastAppliedCardRadius = r;
            Card.InvalidateVisual();
            if (ExpandTintLayer is not null) ExpandTintLayer.InvalidateVisual();
        }
        catch { /* transient layout exceptions are ignored */ }
    }

    /// <summary>
    /// 动画收尾后的「圆角守护」（3.1.7）。
    /// ScheduleCardShapeReconcile 走 Loaded 优先级，布局繁忙时可能被推迟数百毫秒，
    /// 这段时间里若裁剪/圆角残留旧值，用户看到的就是四角变直角的长方形。
    /// 守护挂在 CompositionTarget.Rendering 上：不依赖布局队列，连续若干帧校验，
    /// 发现圆角与当前高度不匹配就当场强制重建裁剪，杜绝长时间直角。
    /// </summary>
    private void ArmShapeGuard(int frames = 6)
    {
        _shapeGuardFrames = Math.Max(_shapeGuardFrames, frames);
        if (_shapeGuardHooked) return;
        _shapeGuardHooked = true;
        CompositionTarget.Rendering += OnShapeGuardRendering;
    }

    private void OnShapeGuardRendering(object? sender, EventArgs e)
    {
        if (!IsLoaded || Card is null) return;
        if (_cardAnimating || _currentStoryboard is not null || _motion.InFlight) return;
        if (_shapeGuardFrames > 0)
        {
            _shapeGuardFrames--;
            var w = double.IsFinite(Card.Width) && Card.Width > 0 ? Card.Width : Card.ActualWidth;
            var h = double.IsFinite(Card.Height) && Card.Height > 0 ? Card.Height : Card.ActualHeight;
            if (w > 0 && h > 0)
            {
                var expected = ComputeRuntimeRadius(h);
                var clip = Card.Clip as RectangleGeometry;
                var mismatch = clip is null
                    || Math.Abs(clip.Rect.Width - w) >= 0.5
                    || Math.Abs(clip.Rect.Height - h) >= 0.5
                    || Math.Abs(clip.RadiusX - expected) >= 0.5
                    || Math.Abs(Card.CornerRadius.TopLeft - expected) >= 0.5;
                if (mismatch) FinalizeCardShape(w, h, force: true);
            }
            return;
        }
        CompositionTarget.Rendering -= OnShapeGuardRendering;
        _shapeGuardHooked = false;
    }

    private bool IsAnyCardMotionInFlight => _motion.InFlight || _cardAnimating || _currentStoryboard is not null;

    /// <summary>动画收尾后再等一次 WPF 布局，用最终 Actual 尺寸校正裁剪，消除收回后的裁边残留。</summary>
    private void ScheduleCardShapeReconcile()
    {
        ArmShapeGuard();
        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded || IsAnyCardMotionInFlight) return;
                Card.UpdateLayout();
                // Actual 可能仍停留在展开态；收尾使用目标尺寸并强制校正裁剪与圆角。
                FinalizeCardShape(Card.Width, Card.Height, force: true);
                ArmShapeGuard();
            }, DispatcherPriority.Loaded);
        }
        catch { /* 窗口已关闭时忽略 */ }
    }

    /// <summary>Full rendered diagnostic result, including the radius expected from the current height.</summary>
    internal readonly record struct CardDiagnosticResult(
        double Width, double Height, double WindowWidth, double OffsetX, double Radius, double ClipWidth,
        double ExpandTintRadius, double ClipRadius, double ExpectedRadius, bool RadiusMatches,
        bool CornersTransparent, bool ExpandedLayoutOk, string Detail);

    /// <summary>Lightweight per-frame geometry probe used while the spring is moving.</summary>
    internal readonly record struct CardShapeProbe(
        double Width, double Height, double Radius, double ExpandTintRadius, double ClipRadius,
        double ExpectedRadius, bool RadiusMatches, bool FitsWindow, string Detail);

    /// <summary>
    /// Reads the live geometry without forcing layout. This is deliberately used between
    /// animation ticks so the test observes the same values that the next composition pass
    /// will consume, rather than a repaired post-layout state.
    /// </summary>
    internal CardShapeProbe CaptureCardShapeProbe()
    {
        try
        {
            var width = Card.ActualWidth > 1 ? Card.ActualWidth : Math.Max(0, Card.Width);
            var height = Card.ActualHeight > 1 ? Card.ActualHeight : Math.Max(0, Card.Height);
            var radiusHeight = double.IsFinite(height) && height > 0 ? height : Card.Height;
            // 动画中圆角由 Wacisland 圆角弹簧驱动（独立于高度），静止/收尾后才回到高度推导值。
            var expectedRadius = _cardAnimating && _cardMorph is not null
                ? _cardMorph.DisplayRadius
                : ComputeRuntimeRadius(radiusHeight);
            var clip = Card.Clip as RectangleGeometry;
            var cardRadius = Card.CornerRadius.TopLeft;
            var expandTintRadius = ExpandTintLayer?.CornerRadius.TopLeft ?? double.NaN;
            var clipRadius = clip?.RadiusX ?? double.NaN;
            var cardOk = Math.Abs(cardRadius - expectedRadius) <= 0.75;
            var expandTintOk = ExpandTintLayer is null || Math.Abs(expandTintRadius - expectedRadius) <= 0.75;
            var clipOk = clip is null || Math.Abs(clipRadius - expectedRadius) <= 0.75;
            var radiusOk = cardOk && expandTintOk && clipOk;

            double offsetX = 0, offsetY = 0;
            try
            {
                var origin = Card.TransformToAncestor(Root).Transform(new System.Windows.Point(0, 0));
                offsetX = origin.X;
                offsetY = origin.Y;
            }
            catch { /* visual tree not connected yet */ }

            var fitsWindow = offsetX >= -0.5 && offsetY >= -0.5
                && offsetX + width <= ActualWidth + 0.5
                && offsetY + height <= ActualHeight + 0.5;

            var detail =
                $"expanded={_vm.IsExpanded}, card={Card.Width:0.###}x{Card.Height:0.###}, " +
                $"actual={Card.ActualWidth:0.###}x{Card.ActualHeight:0.###}, " +
                $"window={ActualWidth:0.###}x{ActualHeight:0.###}, " +
                $"radius={cardRadius:0.###}, expandTint={expandTintRadius:0.###}, clipRadius={clipRadius:0.###}, " +
                $"expected={expectedRadius:0.###}, radiusOk={radiusOk}, fitsWindow={fitsWindow}, " +
                $"offset={offsetX:0.###},{offsetY:0.###}, animating={_cardAnimating}";

            return new CardShapeProbe(width, height, cardRadius, expandTintRadius, clipRadius,
                expectedRadius, radiusOk, fitsWindow, detail);
        }
        catch (Exception ex)
        {
            return new CardShapeProbe(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
                double.NaN, false, false, ex.Message);
        }
    }

    /// <summary>
    /// 校验展开页封面与进度区域没有几何相交。不可见或尚未测量时视为不适用。
    /// </summary>
    private (bool Ok, string Detail) CaptureExpandedCoverProgressLayout()
    {
        try
        {
            if (!_vm.IsExpanded || BigArt is null || ProgressGrid is null)
                return (true, "coverProgress=not-applicable");

            if (BigArt.Visibility != Visibility.Visible || ProgressGrid.Visibility != Visibility.Visible)
                return (true,
                    $"coverProgress=not-applicable(art={BigArt.Visibility},progress={ProgressGrid.Visibility})");

            if (BigArt.ActualWidth < 1 || BigArt.ActualHeight < 1
                || ProgressGrid.ActualWidth < 1 || ProgressGrid.ActualHeight < 1)
                return (true, "coverProgress=not-measured");

            var art = BigArt.TransformToAncestor(Card).TransformBounds(
                new Rect(0, 0, BigArt.ActualWidth, BigArt.ActualHeight));
            var progress = ProgressGrid.TransformToAncestor(Card).TransformBounds(
                new Rect(0, 0, ProgressGrid.ActualWidth, ProgressGrid.ActualHeight));
            var overlap = Rect.Intersect(art, progress);
            var ok = overlap.IsEmpty || overlap.Width <= 1 || overlap.Height <= 1;
            var overlapText = overlap.IsEmpty ? "none" : $"{overlap.Width:0.#}x{overlap.Height:0.#}";
            return (ok,
                $"art={art.X:0.#},{art.Y:0.#},{art.Width:0.#}x{art.Height:0.#}, " +
                $"progress={progress.X:0.#},{progress.Y:0.#},{progress.Width:0.#}x{progress.Height:0.#}, " +
                $"overlap={overlapText}");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Expanded cover/progress layout probe failed", ex);
            return (true, "coverProgress=probe-failed: " + ex.Message);
        }
    }
    /// <summary>
    /// Full diagnostic snapshot: renders the host window, verifies corner transparency,
    /// and checks that all three radius consumers match the current card height.
    /// </summary>
    /// <summary>诊断：把 Root 当前画面保存为 PNG（不强制布局，用于形变途中帧检查）。</summary>
    internal void SaveMorphFrameSnapshot(string path)
    {
        try
        {
            var winW = Math.Max(1, (int)Math.Ceiling(Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth));
            var winH = Math.Max(1, (int)Math.Ceiling(Root.ActualHeight > 0 ? Root.ActualHeight : ActualHeight));
            var bitmap = new RenderTargetBitmap(winW, winH, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(Root);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SaveMorphFrameSnapshot failed", ex);
        }
    }

    internal CardDiagnosticResult CaptureCardDiagnostic(string path, string stage)
    {
        try
        {
            UpdateLayout();
            Root.UpdateLayout();
            Card.UpdateLayout();
            var probe = CaptureCardShapeProbe();
            var clip = Card.Clip as RectangleGeometry;
            var cardW = Math.Max(1, (int)Math.Ceiling(probe.Width > 1 ? probe.Width : Card.Width));
            var cardH = Math.Max(1, (int)Math.Ceiling(probe.Height > 1 ? probe.Height : Card.Height));
            var winW = Math.Max(1, (int)Math.Ceiling(Root.ActualWidth));
            var winH = Math.Max(1, (int)Math.Ceiling(Root.ActualHeight));
            double offsetX = 0, offsetY = 0;
            try
            {
                var origin = Card.TransformToAncestor(Root).Transform(new System.Windows.Point(0, 0));
                offsetX = origin.X;
                offsetY = origin.Y;
            }
            catch { /* visual tree not connected yet */ }

            var bitmap = new RenderTargetBitmap(winW, winH, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(Root);

            var stride = winW * 4;
            var pixels = new byte[stride * winH];
            bitmap.CopyPixels(pixels, stride, 0);
            var x0 = (int)Math.Round(offsetX);
            var y0 = (int)Math.Round(offsetY);
            var x1 = x0 + cardW - 2;
            var y1 = y0 + cardH - 2;
            var inBounds = x0 >= 0 && y0 >= 0 && x1 < winW && y1 < winH;
            byte AlphaAt(int x, int y) => inBounds ? pixels[y * stride + x * 4 + 3] : (byte)255;
            var cornerAlpha = inBounds
                ? new[] { AlphaAt(x0 + 1, y0 + 1), AlphaAt(x1, y0 + 1), AlphaAt(x0 + 1, y1), AlphaAt(x1, y1) }
                : new byte[] { 255, 255, 255, 255 };
            var cornersOk = inBounds
                && cornerAlpha[0] <= 24 && cornerAlpha[1] <= 24 && cornerAlpha[2] <= 24 && cornerAlpha[3] <= 24;
            var layout = CaptureExpandedCoverProgressLayout();
            var detail = probe.Detail + $", corners=[{string.Join(",", cornerAlpha)}]"
                + $", coverProgressOk={layout.Ok}, {layout.Detail}";
            AppLogger.Info($"Card shape [{stage}]: {detail}");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path))
                encoder.Save(stream);

            return new CardDiagnosticResult(
                probe.Width, probe.Height, ActualWidth, offsetX, probe.Radius,
                clip?.Rect.Width ?? double.NaN, probe.ExpandTintRadius, probe.ClipRadius,
                probe.ExpectedRadius, probe.RadiusMatches, cornersOk && probe.FitsWindow,
                layout.Ok, detail);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Card diagnostic capture failed: {stage}", ex);
            return new CardDiagnosticResult(double.NaN, double.NaN, double.NaN, double.NaN,
                double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, false, false, true, ex.Message);
        }
    }

    private void ApplyAppearance()
    {
        try { System.Windows.Documents.TextElement.SetFontFamily(Card, new System.Windows.Media.FontFamily(_settings.Current.FontFamily)); } catch { /* 非法字体名忽略 */ }
        var hh = Card.ActualHeight > 4 ? Card.ActualHeight : (double.IsFinite(CompactHeight) ? CompactHeight : 56);
        var rounded = new CornerRadius(ComputeRuntimeRadius(hh));
        Card.CornerRadius = rounded;
        // 同步圆角裁剪几何：设置变化即刻生效，防止旧几何残留导致方角
        if (_cardClip is not null)
        {
            _cardClip.RadiusX = rounded.TopLeft;
            _cardClip.RadiusY = rounded.TopLeft;
        }
        // 展开色层与卡片同步圆角，避免展开时矩形四角露出（深浅色方框的根因）
        if (ExpandTintLayer is not null) ExpandTintLayer.CornerRadius = rounded;
        // 字体缩放 = 1 时清空 LayoutTransform（走普通布局路径，动画期间布局更轻、更快）；
        // 只有用户设置缩放时才使用 ScaleTransform，避免无谓的变换开销。
        Card.BorderThickness = _theme.IsDaozai ? new Thickness(0) : new Thickness(1);
        // 灵动岛使用纯黑平面，不额外叠加玻璃投影。
        if (Card.Effect is System.Windows.Media.Effects.DropShadowEffect)
            Card.Effect = null;
        Card.LayoutTransform = Math.Abs(FontScale - 1.0) < 0.001 ? null : new ScaleTransform(FontScale, FontScale);
        UpdateLyricLineStyle();
        ApplySize();
    }

    /// <summary>推送到达/更新/过期时：Card 尺寸用弹簧动画平滑过渡到新大小（丝滑不生硬）。</summary>
    private void AnimateCompactSize()
    {
        if (!IsLoaded) return;
        if (_vm.IsExpanded) { ApplySize(); return; }
        var targetWidth = CompactWidth;
        var targetHeight = CompactHeight;
        EnsureWindowSizeFits(targetWidth); // 先扩宽窗口，避免卡片动画期间超出窗口被裁切
        UpdateCompactContentWidth(targetWidth);
        if (_currentStoryboard is not null && _compactAnimationValid
            && ToleranceMath.NearWithin(targetWidth, _compactAnimationWidth, 0.5)
            && ToleranceMath.NearWithin(targetHeight, _compactAnimationHeight, 0.5))
            return;
        // Wacisland 弹簧在途：同一目标重复到达时无需重复改目标/重挂弹簧。
        if (_cardAnimating && !_vm.IsExpanded
            && ToleranceMath.NearWithin(targetWidth, _cardTargetW, 0.5)
            && ToleranceMath.NearWithin(targetHeight, _cardTargetH, 0.5))
            return;

        if (_currentStoryboard is null && !_cardAnimating
            && ToleranceMath.NearWithin(Card.ActualWidth, targetWidth, 0.5)
            && ToleranceMath.NearWithin(Card.ActualHeight, targetHeight, 0.5))
        {
            Card.Width = targetWidth;
            Card.Height = targetHeight;
            return;
        }

        if (_settings.Current.ReduceMotion)
        {
            _currentStoryboard?.Stop();
            _currentStoryboard = null;
            _compactAnimationValid = false;
            Card.Width = targetWidth;
            Card.Height = targetHeight;
            return;
        }

        // 默认 Spring 动效：真实 iOS 弹簧物理平滑调整紧凑尺寸
        if (_settings.Current.AnimationStyle == "Spring")
        {
            AnimateCompactSizeSpring(targetWidth, targetHeight);
            return;
        }

        BeginAnimationSurface();

        var (styleEase, styleMs) = GetSizeAnimationStyle(expand: false);
        var lm = _settings.Current.LowPowerMode ? 0.6 : 1.0;
        var fromWidth = ResolveAnimationFrom(Card.ActualWidth, Card.Width, targetWidth);
        var fromHeight = ResolveAnimationFrom(Card.ActualHeight, Card.Height, targetHeight);
        var dur = (int)Math.Clamp(360 * (styleMs / 680.0), 220, 460) * lm;
        // 停止前一个动画（AnimateCard 或 AnimateCompactSize），避免两个 Storyboard 同时写 Card 尺寸
        _currentStoryboard?.Stop();
        var sb = new Storyboard();
        AddAnim(sb, Card, FrameworkElement.WidthProperty, targetWidth, (int)dur, styleEase, from: fromWidth);
        AddAnim(sb, Card, FrameworkElement.HeightProperty, targetHeight, (int)dur, styleEase, from: fromHeight);
        AnimationFrameRate.Apply(sb, _settings.Current.LowPowerMode); // 120fps（跟随显示器刷新率）
        _compactAnimationValid = true;
        _compactAnimationWidth = targetWidth;
        _compactAnimationHeight = targetHeight;
        _currentStoryboard = sb; // 更新引用：防止 AnimateCard 完成回调覆盖新尺寸
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_currentStoryboard, sb)) return;
            _currentStoryboard = null;
            _compactAnimationValid = false;
            Card.BeginAnimation(FrameworkElement.WidthProperty, null);
            Card.BeginAnimation(FrameworkElement.HeightProperty, null);
            Card.Width = targetWidth;
            Card.Height = targetHeight;
            FinalizeCardShape(targetWidth, targetHeight, force: true); // 收尾：强制校正最终几何
        };
        sb.Begin();
    }

    /// <summary>切歌时封面过渡：紧凑封面 / 展开大封面 / Hero 背景统一做「淡入 + 轻微缩放」，
    /// 与 CoverTint 背景呼吸互补，换曲衔接丝滑不生硬。</summary>
    private void PlayCoverTransition()
    {
        if (!IsLoaded) return;
        if (_settings.Current.ReduceMotion) return;
        var smooth = CachedCubicEaseOut;
        var (_, styleMs) = GetSizeAnimationStyle(expand: true);
        var dur = (int)Math.Clamp(styleMs * 0.42, 180, 420);
        var lm = _settings.Current.LowPowerMode ? 0.6 : 1.0;
        _coverTransitionStoryboard?.Stop();
        var sb = new Storyboard();

        if (BigArt is not null)
        {
            BigArt.BeginAnimation(UIElement.OpacityProperty, null);
            BigArt.Opacity = 0.35;
            AddAnim(sb, BigArt, UIElement.OpacityProperty, 1, (int)(dur * lm), smooth);
        }
        if (BigArtScale is not null)
        {
            BigArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            BigArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            BigArtScale.ScaleX = BigArtScale.ScaleY = 1.06;
            AddAnim(sb, BigArtScale, ScaleTransform.ScaleXProperty, 1, (int)(dur * lm), smooth);
            AddAnim(sb, BigArtScale, ScaleTransform.ScaleYProperty, 1, (int)(dur * lm), smooth);
        }
        if (HeroCard is not null)
        {
            HeroCard.BeginAnimation(UIElement.OpacityProperty, null);
            HeroCard.Opacity = 0.35;
            AddAnim(sb, HeroCard, UIElement.OpacityProperty, 1, (int)(dur * lm), smooth);
        }
        foreach (var b in FindVisualChildren<System.Windows.Controls.Border>(PillRow))
        {
            if (!ReferenceEquals(b.Tag, "SongCover")) continue;
            b.BeginAnimation(UIElement.OpacityProperty, null);
            b.Opacity = 0.35;
            AddAnim(sb, b, UIElement.OpacityProperty, 1, (int)(dur * lm), smooth);
        }

        if (sb.Children.Count == 0) return;
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_coverTransitionStoryboard, sb)) return;
            _coverTransitionStoryboard = null;
            if (BigArt is not null) { BigArt.BeginAnimation(UIElement.OpacityProperty, null); BigArt.Opacity = 1; }
            if (BigArtScale is not null) { BigArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); BigArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, null); BigArtScale.ScaleX = BigArtScale.ScaleY = 1; }
            if (HeroCard is not null) { HeroCard.BeginAnimation(UIElement.OpacityProperty, null); HeroCard.Opacity = 1; }
            foreach (var b in FindVisualChildren<System.Windows.Controls.Border>(PillRow))
            {
                if (!ReferenceEquals(b.Tag, "SongCover")) continue;
                b.BeginAnimation(UIElement.OpacityProperty, null);
                b.Opacity = 1;
            }
        };
        _coverTransitionStoryboard = sb;
        AnimationFrameRate.Apply(sb, _settings.Current.LowPowerMode);
        sb.Begin();
    }
    /// <summary>从可视树上收集指定类型子元素（浅层遍历，仅用于切歌时的封面定位）。</summary>
    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }
}
