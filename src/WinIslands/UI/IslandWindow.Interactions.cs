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
    // ── 点击展开 / 解锁拖动 / 右键菜单 ─────────────────────────

    private Point _downPoint;
    private bool _mouseDownOnCard;
    private bool _draggedCard;
    private readonly DispatcherTimer _clickDebounce = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private bool _pendingClick;
    private Point _lastClickUp;

    private void OnCardMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 边缘拖拽缩放优先于“点击展开/收起”：命中边缘时进入缩放，不再切换展开状态
        if (TryBeginEdgeResize(e.GetPosition(this)))
        {
            _mouseDownOnCard = false;
            _draggedCard = false;
            CancelPendingClick();
            e.Handled = true;
            return;
        }

        _mouseDownOnCard = true;
        _draggedCard = false;
        _downPoint = e.GetPosition(this);
        _hoverExpandTimer.Stop(); // 按下后不再触发悬停展开；拖动/点击行为由后续逻辑判定
    }

    private void OnCardMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // 边缘缩放拖拽：实时预览尺寸
        if (_resizing)
        {
            UpdateEdgeResize(e.GetPosition(this));
            e.Handled = true;
            return;
        }

        // 未按下时：靠近左右/下边缘切换为缩放光标，提示此处可拖动调整大小
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            UpdateEdgeResizeCursor(e.GetPosition(this));
            return;
        }

        if (!_mouseDownOnCard) return;
        if (_fileDragArmed) return; // 文件中转站组件：拖动由组件自己的拖出逻辑处理
        if (_settings.Current.IsLocked) return; // 上锁不可拖动

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _downPoint.X) > 4 || Math.Abs(pos.Y - _downPoint.Y) > 4)
        {
            _hoverExpandTimer.Stop();
            _mouseDownOnCard = false;
            _draggedCard = true;
            CancelPendingClick();
            _collapseTimer.Stop();
            try { DragMove(); } catch { /* ignore */ }
            e.Handled = true;
        }
    }

    private void OnCardMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // 结束边缘缩放：写入设置并关闭对应方向的自动调整
        if (_resizing)
        {
            EndEdgeResize();
            e.Handled = true;
            return;
        }

        if (_draggedCard)
        {
            _draggedCard = false;
            CancelPendingClick();
            SnapAndPersistPosition();
            return;
        }
        if (!_mouseDownOnCard) return;
        _mouseDownOnCard = false;

        // 点击按钮/滑块不触发展开切换（按钮自己处理点击）
        if (IsInteractiveElement(e.OriginalSource)) return;

        // #2 封面沉浸：点击展开态的大封面/大卡（BigArt/HeroCard）打开全屏封面预览
        if (IsCoverElement(e.OriginalSource))
        {
            CancelPendingClick();
            OpenCoverFullScreen();
            e.Handled = true;
            return;
        }

        // 上岛推送整卡点击回跳：点在推送卡片上且配置了 click 时，执行回跳而不展开
        if (_vm.ActivePushHasClick && IsWithinPushCard(e.OriginalSource))
        {
            CancelPendingClick();
            _vm.ExecutePushClick();
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(this);
        // 双击：与上一次单击距离相近且在窗口期内 → 执行快捷动作
        if (_pendingClick && _clickDebounce.IsEnabled &&
            Math.Abs(pos.X - _lastClickUp.X) < 24 && Math.Abs(pos.Y - _lastClickUp.Y) < 24)
        {
            CancelPendingClick();
            ExecuteDoubleClickAction();
            e.Handled = true;
            return;
        }

        // 单击：挂起以等待可能的双击；单击本身不改变展开状态
        _pendingClick = true;
        _lastClickUp = pos;
        _clickDebounce.Stop();
        _clickDebounce.Start();
        e.Handled = true;
    }

    /// <summary>点击番茄钟组件：暂停/继续。</summary>
    private void OnCardMiddleMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        CancelPendingClick();
        ExecuteQuickAction(_settings.Current.MiddleClickAction);
    }

    private void CancelPendingClick()
    {
        _pendingClick = false;
        _clickDebounce.Stop();
    }

    /// <summary>双击快捷动作（在设置-通用中配置）：播放/暂停、展开/收起、显示桌面、隐藏/显示、切歌、打开设置或无动作。</summary>
    private void ExecuteDoubleClickAction() => ExecuteQuickAction(_settings.Current.DoubleClickAction);

    /// <summary>中键快捷动作（在设置-通用中配置，与双击动作同值域）。</summary>
    private void ExecuteMiddleClickAction() => ExecuteQuickAction(_settings.Current.MiddleClickAction);

    /// <summary>按动作名执行快捷操作；未知动作回退为播放/暂停。</summary>
    private void ExecuteQuickAction(string action)
    {
        switch (action)
        {
            case "OpenSettings":
                _vm.OpenSettingsCommand.Execute(null);
                break;
            case "ToggleExpand":
                _hoverExpandTimer.Stop();
                _collapseTimer.Stop();
                _vm.IsExpanded = !_vm.IsExpanded;
                break;
            case "ShowDesktop":
                Services.SystemShell.ShowDesktop();
                break;
            case "ToggleVisible":
                _vm.ToggleUserVisible();
                break;
            case "NextTrack":
                if (_vm.CanNext) _vm.NextCommand.Execute(null);
                break;
            case "PrevTrack":
                if (_vm.CanPrevious) _vm.PreviousCommand.Execute(null);
                break;
            case "None":
                break;
            default: // PlayPause
                if (_vm.CanPlayPause)
                    _vm.PlayPauseCommand.Execute(null);
                break;
        }
    }

    /// <summary>判断点击源是否位于封面沉浸元素（展开大封面 BigArt / 媒体大卡 HeroCard）上。</summary>
    private static bool IsCoverElement(object source)
    {
        var d = source as DependencyObject;
        while (d is not null)
        {
            if (d is Border b && (b.Name == "BigArt" || b.Name == "HeroCard"))
                return true;
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    /// <summary>#2 封面沉浸：打开全屏封面预览（同屏最大化，点击/Esc/右键关闭）。</summary>
    private void OpenCoverFullScreen()
    {
        try
        {
            if (!_vm.HasMedia || _vm.Artwork is null) return;
            if (_coverFullWindow is { IsVisible: true })
            {
                _coverFullWindow.Close();
                return;
            }
            _coverFullWindow = new CoverFullScreenWindow(_vm.Artwork, _screen);
            _coverFullWindow.Closed += (_, _) => _coverFullWindow = null;
            _coverFullWindow.Show();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Cover fullscreen failed: {ex.Message}");
        }
    }

    /// <summary>判断点击源是否位于上岛推送卡片内部。</summary>
    private bool IsWithinPushCard(object source)
    {
        var d = source as DependencyObject;
        while (d is not null)
        {
            if (ReferenceEquals(d, CompactPushCard) || ReferenceEquals(d, ExpandedPushCard))
                return true;
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static bool IsInteractiveElement(object source)
    {
        var d = source as DependencyObject;
        while (d is not null)
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase or Slider
                or System.Windows.Controls.Primitives.Thumb or System.Windows.Controls.Primitives.RepeatButton
                or System.Windows.Controls.TextBox)   // 上岛输入框：点击输入不触发展开/收起
                return true;
            // 文件中转站组件：整个组件视为交互元素（点击不展开、拖动交给拖出逻辑）
            if (d is FrameworkElement { Tag: string tag } && tag == "FileTransfer") return true;
            // Run/Inline 等 ContentElement 不是 Visual，VisualTreeHelper.GetParent 会抛异常，
            // 需沿逻辑树向上（歌词 Run → TextBlock），到达 UIElement 后继续沿视觉树。
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }

        return false;
    }

    private void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        MenuLock.Header = _settings.Current.IsLocked
            ? Localization.Get("Island_Unlock")
            : Localization.Get("Island_Lock");
        MenuOnlineLyrics.Header = Localization.Get("Island_OnlineLyrics");
        MenuOnlineLyrics.IsChecked = _settings.Current.OnlineLyricsEnabled;
        // 液态玻璃子菜单：勾选当前外观模式（关闭 / 通透 / 磨砂 / 自定义）
        SyncGlassMenu();
    }

    /// <summary>点击输入法组件：切换中/英输入法。</summary>
    private void InputMethodItem_Click(object sender, RoutedEventArgs e)
    {
        _vm.ToggleInputMethod();
        e.Handled = true;
    }

    /// <summary>点击快捷开关（Button.Tag: wifi / bluetooth / night / mute）。</summary>

    /// <summary>插件组件点击：执行插件声明的 URL / 程序 / 命令动作。</summary>
    private void PluginItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is IslandViewModel.IslandComponent item && item.Click is not null)
            _vm.ExecutePushAction(item.Click);
        e.Handled = true;
    }

    // 记录每个插件组件最近一次渲染的文本，用于判断“内容是否真的变了”
    private readonly Dictionary<string, string> _pluginFadeLastText = new();

    /// <summary>
    /// 插件组件加载（重建/内容变化）时做一次短暂的淡入过渡（C1）。
    /// 只有当该组件的文本与上次不同时才动画，避免无变化的闪烁；新出现的组件同样淡入。
    /// </summary>
    private void PluginItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border border) return;
        if (border.DataContext is not IslandViewModel.IslandComponent item || !item.IsPlugin) return;
        if (!item.Kind.StartsWith("Plugin:", StringComparison.Ordinal)) return;

        // 组件 ToolTip 为空时回退为完整文本，配合超长截断
        if (border.ToolTip is null or "")
        {
            try { border.ToolTip = item.Text; } catch { }
        }

        var key = item.Kind;
        var text = item.Text ?? string.Empty;
        if (_pluginFadeLastText.TryGetValue(key, out var old) && old == text)
            return; // 内容未变化，跳过动画
        _pluginFadeLastText[key] = text;

        border.BeginAnimation(UIElement.OpacityProperty, null);
        var fade = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        border.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void QuickToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string which)
            _vm.ToggleQuickSwitch(which);
        e.Handled = true;
    }

    /// <summary>歌词翻译开关：显示 / 隐藏翻译行。</summary>
    private void LyricTranslate_Click(object sender, RoutedEventArgs e)
    {
        _vm.ToggleLyricTranslation();
        e.Handled = true;
    }

    /// <summary>歌词来源一键切换（多歌词源）：点击循环 Auto → 本地 → AMLL → Cider → 在线，并立即重载歌词。</summary>
    private void LyricSourceSwitch_Click(object sender, RoutedEventArgs e)
    {
        _vm.CycleLyricsSource();
        e.Handled = true;
    }

    /// <summary>复制当前歌词句到剪贴板。</summary>
    private void CopyCurrentLyric_Click(object sender, RoutedEventArgs e)
    {
        _vm.CopyCurrentLyric();
        e.Handled = true;
    }

    // #4 歌词时间微调：本曲歌词提前 / 延后 0.5 秒（立即生效并保存）
    private void LyricOffsetDown_Click(object sender, RoutedEventArgs e)
    {
        _vm.AdjustLyricTime(-0.5);
        e.Handled = true;
    }

    private void LyricOffsetUp_Click(object sender, RoutedEventArgs e)
    {
        _vm.AdjustLyricTime(0.5);
        e.Handled = true;
    }


    /// <summary>多播放器切换（#3）：点击循环切换到下一个可用媒体来源。</summary>
    private void MediaSessionCycle_Click(object sender, RoutedEventArgs e)
    {
        _vm.CycleMediaSession();
        e.Handled = true;
    }

    /// <summary>快捷操作按钮点击：按 Tag（操作键）执行对应系统动作。</summary>
    private void QuickAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string key) _vm.ExecuteQuickAction(key);
    }

    /// <summary>上岛推送按钮点击：执行动作（打开 URL / 启动程序）后关闭当前推送。</summary>
    private void PushButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is IslandPushButton button)
        {
            _vm.ExecutePushAction(button);
        }
        e.Handled = true;
    }

    /// <summary>上岛输入框提交：把用户输入按推送方配置的动作执行（默认 notify 回传）。</summary>
    private void PushInputSubmit_Click(object sender, RoutedEventArgs e)
    {
        // 提交输入执行推送动作（默认 notify 回传），随后关闭当前推送卡片
        _vm.SubmitPushInput();
        _vm.DismissActivePush();
        e.Handled = true;
    }

    private void MenuOnlineLyrics_Click(object sender, RoutedEventArgs e)
    {
        _settings.Update(s => s.OnlineLyricsEnabled = !s.OnlineLyricsEnabled);
        _ = _vm.RefreshLyricsAsync();
        Card_ContextMenuOpening(sender, null!);
    }

    private void MenuCenterAlign_Click(object sender, RoutedEventArgs e)
    {
        // 上下不变，左右居中；居中后的位置持久化（拖动过再居中对齐同样生效）
        var work = ScreenHelper.DpiWorkArea(_screen);
        var cardPos = Card.TransformToAncestor(this).Transform(new Point(0, 0));
        var cardCenterInWindow = cardPos.X + Card.ActualWidth / 2;
        var left = work.Left + work.Width / 2 - cardCenterInWindow;
        _settings.Update(s =>
        {
            s.IslandManualLeft = left;
            s.IslandManualTop ??= Top;
        });
        AnimatePosition(left, Top);
    }

    private void MenuLock_Click(object sender, RoutedEventArgs e)
    {
        _settings.Update(s => s.IsLocked = !s.IsLocked);
        Card_ContextMenuOpening(sender, null!);
    }


    private void PageDot_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is IslandPage page)
        {
            var current = _vm.ActivePage;
            var currentIndex = current is null ? 0 : Math.Max(0, _vm.Pages.IndexOf(current));
            var nextPageIndex = Math.Max(0, _vm.Pages.IndexOf(page));
            _vm.ActivatePage(page, nextPageIndex > currentIndex ? 1 : -1);
        }
        e.Handled = true;
    }

    /// <summary>
    /// 滚轮切页：停顿 180ms 重置、方向反转重置、阈值 8、
    /// 两次切页至少间隔 200ms；负方向滚轮进入下一页。
    /// </summary>
    private bool _pageFadeBusy;

    private void Card_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_vm.IsExpanded || !_vm.HasMultiplePages || e.Delta == 0) return;
        if (!_settings.Current.WheelPageNavigationEnabled) return;

        var now = Environment.TickCount64;
        if (_pageWheelDelta != 0
            && (now - _pageWheelLastTick > DaozaiWheelIdleResetMs
                || Math.Sign(_pageWheelDelta) != Math.Sign(e.Delta)))
        {
            _pageWheelDelta = 0;
        }

        _pageWheelLastTick = now;
        _pageWheelDelta += e.Delta;
        e.Handled = true;

        if (Math.Abs(_pageWheelDelta) < DaozaiWheelThreshold) return;
        _pageWheelDelta = 0;

        SwitchPageAnimated(Math.Sign(e.Delta));
    }

    /// <summary>
    /// 滚轮切页（重写）：先切页、让新页完成布局，再对整块页面做一次轻量淡出淡入。
    /// 不移动窗口、不改卡片尺寸、不触发旧的横向过渡管线，所以不会出现整岛跳位、
    /// 尺寸突变或卡片晚一拍的问题。动画期间收到的滚轮事件直接丢弃，避免连跳。
    /// </summary>
    private void PagePrev_Click(object sender, RoutedEventArgs e) => SwitchPageAnimated(-1);

    private void PageNext_Click(object sender, RoutedEventArgs e) => SwitchPageAnimated(+1);

    private void SwitchPageAnimated(int direction)
    {
        if (_pageFadeBusy) return;

        var from = _vm.ActivePage;
        var fromVisual = from is null ? null : GetPageVisual(from);

        _vm.NavigatePageInstant(direction);
        UpdateLayout();

        var to = _vm.ActivePage;
        var toVisual = to is null ? null : GetPageVisual(to);
        if (fromVisual is null || toVisual is null || SystemParameters.ClientAreaAnimation == false)
            return;

        _pageFadeBusy = true;
        var width = Math.Max(80, DaozaiPageHost.ActualWidth);
        var offset = direction >= 0 ? width : -width;
        var duration = TimeSpan.FromMilliseconds(340);
        // 非线性：先快后慢的指数缓出，比线性/二次缓动更顺滑
        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 3.2 };

        // 新页贴到对侧、旧页回到原位；两页都在同一画布上滑动，不重排布局。
        fromVisual.Value.Element.Visibility = Visibility.Visible;
        fromVisual.Value.Element.Opacity = 1;
        fromVisual.Value.Transform.BeginAnimation(TranslateTransform.XProperty, null);
        fromVisual.Value.Transform.X = 0;

        toVisual.Value.Element.Visibility = Visibility.Visible;
        toVisual.Value.Element.Opacity = 0.35;
        toVisual.Value.Transform.BeginAnimation(TranslateTransform.XProperty, null);
        toVisual.Value.Transform.X = offset;

        UpdateLayout();

        var slideOut = new DoubleAnimation(0, -offset, duration) { EasingFunction = ease };
        var slideIn = new DoubleAnimation(offset, 0, duration) { EasingFunction = ease };
        var fadeIn = new DoubleAnimation(0.35, 1, duration) { EasingFunction = ease };

        slideOut.Completed += (_, _) =>
        {
            fromVisual.Value.Transform.BeginAnimation(TranslateTransform.XProperty, null);
            fromVisual.Value.Transform.X = 0;
            fromVisual.Value.Element.Opacity = 1;
            fromVisual.Value.Element.Visibility = Visibility.Collapsed;

            toVisual.Value.Transform.BeginAnimation(TranslateTransform.XProperty, null);
            toVisual.Value.Transform.X = 0;
            toVisual.Value.Element.Opacity = 1;
            _pageFadeBusy = false;
        };

        fromVisual.Value.Transform.BeginAnimation(TranslateTransform.XProperty, slideOut);
        toVisual.Value.Transform.BeginAnimation(TranslateTransform.XProperty, slideIn);
        toVisual.Value.Element.BeginAnimation(UIElement.OpacityProperty, fadeIn);
    }

    /// <summary>
    /// 键盘切页：展开且非输入状态时，←/→ 直接切页；
    /// 与参考项目一致，方向键会清空滚轮余量，不额外加 200ms 间隔。
    /// </summary>
    private void Card_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_vm.IsExpanded) return;
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        if (ctrl && (e.Key == Key.Left || e.Key == Key.Right))
        {
            _ = _vm.SeekRelativeAsync(e.Key == Key.Right ? MediaControlMath.SeekStepSeconds : -MediaControlMath.SeekStepSeconds);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.VolumeUp && _vm.HasVolumeControl)
        {
            _vm.StepVolume(MediaControlMath.VolumeStep);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.VolumeDown && _vm.HasVolumeControl)
        {
            _vm.StepVolume(-MediaControlMath.VolumeStep);
            e.Handled = true;
            return;
        }

        if (!_vm.HasMultiplePages) return;
        if (e.Key != Key.Left && e.Key != Key.Right) return;

        _pageWheelDelta = 0;
        SwitchPageAnimated(e.Key == Key.Right ? 1 : -1);
        e.Handled = true;
    }
    /// <summary>交互自定义：悬停延迟与开关即时生效。</summary>
    private void ApplyInteractionSettings()
    {
        if (_hoverExpandTimer is null || _collapseTimer is null) return;
        var s = _settings.Current;
        _hoverExpandTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(s.HoverExpandDelayMs, 0, 1500));
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(s.HoverCollapseDelayMs, 0, 2000));
        if (!s.HoverExpandEnabled)
        {
            _hoverExpandTimer.Stop();
            _collapseTimer.Stop();
        }
    }
    private void OnPageTransitionStarted(IslandPage fromPage, IslandPage toPage, int direction)
    {
        if (!IsLoaded || !_vm.IsExpanded || _settings.Current.ReduceMotion) return;

        var carry = 0.0;
        if (_pageTransitionRendering && _pageTransitionFrom is not null)
        {
            var elapsed = _pageTransitionClock.Elapsed.TotalSeconds - _pageTransitionStartSeconds;
            if (elapsed < 0.4) carry = _pageSlideSpring.Position * 0.3;
        }

        // WPF 保留可视化树；动画被打断时必须先清掉上一次残留的旧页/新页，
        // 否则第三次快速滚动会短暂看到上上页，最后才回到目标页。
        StopPageTransition(resetVisuals: true);
        _pageTransitionFrom = fromPage;
        _pageTransitionTo = toPage;
        _pageTransitionDirection = direction;
        _pageTransitionStartSeconds = _pageTransitionClock.Elapsed.TotalSeconds;
        _pageTransitionLastSeconds = _pageTransitionStartSeconds;
        _pageTransitionVisualComplete = false;
        _pageSlideSpring.Begin(direction * DaozaiPageSlideDistance + carry, 0.0); // 与参考代码一致：保留速度，只改位置和目标

        var oldVisual = GetPageVisual(fromPage);
        var newVisual = GetPageVisual(toPage);
        if (oldVisual is null || newVisual is null) return;

        oldVisual.Value.Element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
        oldVisual.Value.Element.Opacity = 1;
        oldVisual.Value.Element.IsHitTestVisible = false;
        oldVisual.Value.Transform.X = 0;
        // 切页绘制顺序：先画旧页，再画新页，避免反向切换时旧页盖住新页。
        System.Windows.Controls.Panel.SetZIndex(oldVisual.Value.Element, 0);

        newVisual.Value.Element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
        newVisual.Value.Element.Opacity = 0;
        newVisual.Value.Element.IsHitTestVisible = false;
        newVisual.Value.Transform.X = _pageSlideSpring.Position;
        System.Windows.Controls.Panel.SetZIndex(newVisual.Value.Element, 1);

        PageTransitionTitleSnapshot.Text = fromPage.Title;
        PageTransitionTitleSnapshot.Foreground = fromPage.AccentBrush;
        PageTransitionTitleSnapshot.Visibility = IsDaozai && fromPage.Key != "Music" ? Visibility.Visible : Visibility.Collapsed;
        PageTransitionTitleSnapshot.Opacity = 1;
        PageTransitionTitleTranslate.X = 0;
        ActivePageTitleText.Opacity = 0;
        ActivePageTitleTranslate.X = 0;

        CollectPageDots();
        RetargetPageDots();
        CompositionTarget.Rendering += OnPageTransitionFrame;
        _pageTransitionRendering = true;
        UpdatePageTransitionFrame();
    }

    private void OnPageTransitionFrame(object? sender, EventArgs e) => UpdatePageTransitionFrame();

    private void UpdatePageTransitionFrame()
    {
        if (!_pageTransitionRendering) return;

        var now = _pageTransitionClock.Elapsed.TotalSeconds;
        var dt = Math.Max(0, now - _pageTransitionLastSeconds);
        _pageTransitionLastSeconds = now;
        _pageSlideSpring.Step(dt);
        foreach (var spring in _pageDotSprings.Values) spring.Step(dt);

        var elapsed = now - _pageTransitionStartSeconds;
        var oldAlpha = 1.0 - SmoothStep(0.0, 0.16, elapsed);
        var newAlpha = SmoothStep(0.03, 0.28, elapsed);
        var oldX = -_pageTransitionDirection * DaozaiPageOldSlideDistance * EaseOutCubic(elapsed / 0.3);
        var newX = _pageTransitionVisualComplete ? 0.0 : _pageSlideSpring.Position;

        if (!_pageTransitionVisualComplete && elapsed >= DaozaiPageTransitionSeconds)
        {
            _pageTransitionVisualComplete = true;
            newX = 0;
            newAlpha = 1;
        }

        if (_pageTransitionFrom is { } fromPage)
        {
            var oldVisual = GetPageVisual(fromPage);
            if (oldVisual is not null)
            {
                if (_pageTransitionVisualComplete)
                {
                    oldVisual.Value.Element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Collapsed);
                    oldVisual.Value.Element.Opacity = 0;
                }
                else
                {
                    oldVisual.Value.Element.Opacity = oldAlpha;
                    oldVisual.Value.Transform.X = oldX;
                }
            }
        }

        if (_pageTransitionTo is { } toPage)
        {
            var newVisual = GetPageVisual(toPage);
            if (newVisual is not null)
            {
                newVisual.Value.Element.Opacity = Math.Max(0, Math.Min(1, newAlpha));
                newVisual.Value.Transform.X = newX;
                newVisual.Value.Element.IsHitTestVisible = elapsed >= DaozaiPageGhostSeconds;
            }
        }

        PageTransitionTitleSnapshot.Opacity = _pageTransitionVisualComplete ? 0 : oldAlpha;
        PageTransitionTitleTranslate.X = _pageTransitionVisualComplete ? 0 : oldX;
        ActivePageTitleText.Opacity = _pageTransitionVisualComplete ? 1 : newAlpha;
        ActivePageTitleTranslate.X = 0;

        foreach (var (page, dot) in _pageDotVisuals)
        {
            if (_pageDotSprings.TryGetValue(page, out var spring))
                dot.Width = Math.Max(0, spring.Position);
        }

        if (_pageTransitionVisualComplete && _pageDotSprings.Values.All(s => s.Settled(16.0)))
            StopPageTransition();
    }

    private (FrameworkElement Element, TranslateTransform Transform)? GetPageVisual(IslandPage page) => page.Key switch
    {
        "Music" => (MusicPagePanel, MusicPageTranslate),
        "Weather" => (WeatherPagePanel, WeatherPageTranslate),
        _ => string.IsNullOrEmpty(page.PluginId) ? null : (PluginPagePanel, PluginPageTranslate),
    };

    private void StopPageTransition(bool resetVisuals = true)
    {
        if (_pageTransitionRendering) CompositionTarget.Rendering -= OnPageTransitionFrame;
        _pageTransitionRendering = false;
        _pageTransitionFrom = null;
        _pageTransitionTo = null;
        _pageTransitionVisualComplete = false;
        if (resetVisuals) ResetPageTransitionVisuals();
    }

    private void ResetPageTransitionVisuals()
    {
        var activeKey = _vm.ActivePage?.Key;
        ResetPageVisual(MusicPagePanel, MusicPageTranslate, activeKey == "Music");
        ResetPageVisual(WeatherPagePanel, WeatherPageTranslate, activeKey == "Weather");
        ResetPageVisual(PluginPagePanel, PluginPageTranslate,
            !string.IsNullOrEmpty(_vm.ActivePage?.PluginId));

        ActivePageTitleText.Opacity = 1;
        ActivePageTitleTranslate.X = 0;
        PageTransitionTitleSnapshot.Opacity = 0;
        PageTransitionTitleSnapshot.Visibility = Visibility.Collapsed;
        PageTransitionTitleTranslate.X = 0;

        foreach (var (page, dot) in _pageDotVisuals)
            dot.Width = page.Key == activeKey ? 16 : 4;
    }

    private void PluginPageSettings_Click(object sender, RoutedEventArgs e) => _vm.RequestPluginSettings();

    private static void ResetPageVisual(FrameworkElement element, TranslateTransform transform, bool visible)
    {
        element.Opacity = 1;
        element.IsHitTestVisible = true;
        transform.X = 0;
        element.SetCurrentValue(UIElement.VisibilityProperty, visible ? Visibility.Visible : Visibility.Collapsed);
        System.Windows.Controls.Panel.SetZIndex(element, 0);
    }

    private void CollectPageDots()
    {
        if (PageDots is null) return;
        _pageDotVisuals.Clear();
        foreach (var button in FindVisualChildren<System.Windows.Controls.Button>(PageDots))
        {
            if (button.Tag is not IslandPage page) continue;
            var dot = FindVisualChildren<Border>(button).FirstOrDefault(b => b.Name == "Dot");
            if (dot is not null) _pageDotVisuals[page] = dot;
        }
    }

    private void RetargetPageDots()
    {
        var activeKey = _vm.ActivePage?.Key;
        foreach (var (page, dot) in _pageDotVisuals)
        {
            if (!_pageDotSprings.TryGetValue(page, out var spring))
            {
                spring = new DaozaiPageSpring(Math.Max(0, dot.Width), 380.0, 0.86);
                _pageDotSprings[page] = spring;
            }
            spring.Retarget(page.Key == activeKey ? 16.0 : 4.0);
        }
    }

    private static double SmoothStep(double start, double end, double value)
    {
        var t = Math.Clamp((value - start) / (end - start), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private static double EaseOutCubic(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return 1.0 - Math.Pow(1.0 - t, 3.0);
    }
}
