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
    /// <summary>第三方应用上岛：推送卡片淡入 + 轻微缩放的丝滑动画。</summary>
    private void PlayPushCardAnimation()
    {
        if (!IsLoaded || CompactPushCard is null) return;
        if (!_vm.HasActivePush)
        {
            // 通知到期或关闭：立刻收干净推送卡片相关动画，避免残留圆形应用图标/半透明残影。
            _pushCardStoryboard?.Stop();
            _pushCardStoryboard = null;
            _pushOpacitySpring?.Stop();
            _pushScaleSpring?.Stop();
            CompactPushCard.BeginAnimation(UIElement.OpacityProperty, null);
            CompactPushScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            CompactPushScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            CompactPushCard.Opacity = 0;
            CompactPushScale.ScaleX = CompactPushScale.ScaleY = 1;
            foreach (var rotate in new[] { CompactNoticeBellRotate, ExpandedNoticeBellRotate })
            {
                if (rotate is null) continue;
                rotate.BeginAnimation(RotateTransform.AngleProperty, null);
                rotate.Angle = 0;
            }
            return;
        }
        // 先清掉上一条通知可能仍在运行的动画，避免透明度停在 0。
        _pushCardStoryboard?.Stop();
        _pushCardStoryboard = null;
        CompactPushCard.BeginAnimation(UIElement.OpacityProperty, null);
        CompactPushScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CompactPushScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        CompactPushCard.Opacity = 0;
        CompactPushScale.ScaleX = CompactPushScale.ScaleY = 0.94;
        // 默认 Spring 动效：真实弹簧淡入 + 轻微缩放，推送卡片自然"上岛"
        if (_settings.Current.AnimationStyle == "Spring")
        {
            EnsurePushSprings();
            var lmPush = _animLowPowerMp;
            _pushOpacitySpring!.Configure(1.0, 0.3 * lmPush);
            _pushOpacitySpring.Start(0, 1);
            _pushScaleSpring!.Configure(0.84, 0.5 * lmPush);
            _pushScaleSpring.Start(0.94, 1);
            return;
        }
        var sb = new Storyboard();
        var (styleEase, styleMs) = GetSizeAnimationStyle(expand: true);
        var smooth = CachedCubicEaseOut;
        var lm = _settings.Current.LowPowerMode ? 0.6 : 1.0;
        var scaleDur = (int)(Math.Min(340, styleMs) * lm);
        AddAnim(sb, CompactPushCard, UIElement.OpacityProperty, 1, (int)(220 * lm), smooth);
        AddAnim(sb, CompactPushScale, ScaleTransform.ScaleXProperty, 1, scaleDur, styleEase);
        AddAnim(sb, CompactPushScale, ScaleTransform.ScaleYProperty, 1, scaleDur, styleEase);
        AnimationFrameRate.Apply(sb, _settings.Current.LowPowerMode); // 120fps（跟随显示器刷新率）
        _pushCardStoryboard = sb;
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_pushCardStoryboard, sb)) return;
            _pushCardStoryboard = null;
            CompactPushCard.BeginAnimation(UIElement.OpacityProperty, null);
            CompactPushScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            CompactPushScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            CompactPushCard.Opacity = 1;
            CompactPushScale.ScaleX = CompactPushScale.ScaleY = 1;
        };
        sb.Begin();
    }

    /// <summary>
    /// 普通通知铃铛摆动：参考实现为 0.95 秒、两圈衰减正弦，角度峰值约 0.48rad。
    /// 按 60fps 采样成关键帧，结束后回到静止角度。
    /// </summary>
    private void PlayNoticeBellSwing()
    {
        if (!IsLoaded || !_vm.HasActivePush) return;
        const double duration = 0.95;
        const int steps = 57;
        foreach (var rotate in new[] { CompactNoticeBellRotate, ExpandedNoticeBellRotate })
        {
            if (rotate is null) continue;
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = 0;
            var anim = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(duration),
                FillBehavior = FillBehavior.Stop,
            };
            for (var i = 0; i <= steps; i++)
            {
                var t = (double)i / steps;
                var angle = Math.Sin(t * Math.PI * 4.0) * (180.0 / Math.PI) * 0.48 * Math.Sqrt(Math.Max(0.0, 1.0 - t));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(angle, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t * duration))));
            }
            rotate.BeginAnimation(RotateTransform.AngleProperty, anim);
        }
    }

    /// <summary>微信/QQ 通知上的「查看」：切回对应聊天窗口并收起通知。</summary>
    private void ViewPushMessenger_Click(object sender, RoutedEventArgs e)
    {
        _vm.ActivateActivePushMessenger();
        e.Handled = true;
    }

    /// <summary>关闭当前紧凑通知；若队列还有下一条，会自动接着显示。</summary>
    private void DismissPush_Click(object sender, RoutedEventArgs e)
    {
        _vm.DismissActivePush();
        e.Handled = true;
    }

    /// <summary>复制成功浮层位置：紧凑态在岛下方；展开态放在 140px 画布内，避免被宿主窗口裁剪。</summary>
    private void RefreshCopyToastTop()
    {
        if (CopyToastTranslate is null) return;
        var cardVisualHeight = Card is not null && Card.ActualHeight > 4
            ? Card.ActualHeight * FontScale
            : (_vm.IsExpanded ? ReferenceExpandedHeight : CompactHeight * FontScale);
        CopyToastTranslate.Y = _vm.IsExpanded
            ? Math.Max(4, ReferenceExpandedHeight - CopyToastHeight - CopyToastBottomGap)
            : Math.Max(4, cardVisualHeight + CopyToastBottomGap);
    }

    /// <summary>复制成功“闪现”提示：2.4 秒总时长，160ms 淡入，2.1s 后 300ms 淡出，并带 6px 上浮。</summary>
    private void PlayCopyToastAnimation()
    {
        if (CopyToast is null || CopyToastTranslate is null) return;
        _copyToastStoryboard?.Stop();
        _copyToastStoryboard = null;
        CopyToast.BeginAnimation(UIElement.OpacityProperty, null);
        CopyToastTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        if (!_vm.HasCopyToast)
        {
            CopyToast.Opacity = 0;
            return;
        }

        CopyToast.Opacity = 0;
        var targetToastY = CopyToastTranslate.Y;
        var sb = new Storyboard();
        var opacity = new DoubleAnimationUsingKeyFrames();
        opacity.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        opacity.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), CachedCubicEaseOut));
        opacity.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2100))));
        opacity.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2400)), CachedCubicEaseOut));
        Storyboard.SetTarget(opacity, CopyToast);
        Storyboard.SetTargetProperty(opacity, new PropertyPath(UIElement.OpacityProperty));
        sb.Children.Add(opacity);
        AddAnim(sb, CopyToastTranslate, TranslateTransform.YProperty, targetToastY, 300, CachedCubicEaseOut, null, targetToastY + 6);
        AnimationFrameRate.Apply(sb, _settings.Current.LowPowerMode);
        _copyToastStoryboard = sb;
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_copyToastStoryboard, sb)) return;
            _copyToastStoryboard = null;
            CopyToast.BeginAnimation(UIElement.OpacityProperty, null);
            CopyToastTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            CopyToast.Opacity = _vm.HasCopyToast ? 1 : 0;
            if (_vm.HasCopyToast) RefreshCopyToastTop();
        };
        sb.Begin();
    }
}
