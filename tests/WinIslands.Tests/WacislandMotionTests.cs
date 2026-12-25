using WinIslands.UI;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// Wacisland 展开/收起动效移植测试（参考 GEORGEWWWU/Wacisland 的 src/physics.rs 与
/// src/island/mod.rs、renderer.rs）。锁定弹簧解析解、参数、打断连续性、morph 曲线与过冲柔化。
/// </summary>
public sealed class WacislandMotionTests
{
    private const double Frame120 = 1.0 / 120.0;

    [Fact]
    public void DefaultSpring_MatchesWacislandOvershootWithoutChangingFrequency()
    {
        // 对应参考测试 bounce_changes_overshoot_without_changing_the_natural_frequency：
        // k=290、bounce=0.34（ζ=0.66）峰值过冲 1.06~1.07；bounce=0 绝不越过目标。
        var smooth = new WacislandSpring(0.0, 290.0, 0.0);
        var bouncy = new WacislandSpring(0.0, 290.0, 0.34);
        Assert.Equal(smooth.Frequency, bouncy.Frequency, 12);
        Assert.Equal(Math.Sqrt(290.0), bouncy.Frequency, 12);
        Assert.Equal(0.66, 1.0 - WacislandMotion.Bounce, 12);

        smooth.SetTarget(1.0);
        bouncy.SetTarget(1.0);
        var peak = 1.0;
        for (var i = 0; i < 280; i++)
        {
            smooth.Update(1.0 / 280.0, 0.0001);
            bouncy.Update(1.0 / 280.0, 0.0001);
            Assert.True(smooth.Value <= 1.0);
            peak = Math.Max(peak, bouncy.Value);
        }

        Assert.InRange(peak, 1.06, 1.07);
        Assert.Equal(1.0, bouncy.Value);
        Assert.Equal(0.0, bouncy.Velocity);
    }

    [Fact]
    public void Retarget_KeepsValueAndVelocity_AndMatchesAcrossFrameRates()
    {
        // 对应参考测试 retarget_keeps_velocity_and_matches_across_frame_rates。
        var coarse = new WacislandSpring(28.0, 290.0, 0.34);
        var fine = new WacislandSpring(28.0, 290.0, 0.34);
        foreach (var target in new[] { 142.0, 28.0 })
        {
            var beforeValue = coarse.Value;
            var beforeVelocity = coarse.Velocity;
            coarse.SetTarget(target);
            fine.SetTarget(target);
            Assert.Equal(beforeValue, coarse.Value);
            Assert.Equal(beforeVelocity, coarse.Velocity);

            for (var i = 0; i < 6; i++)
            {
                coarse.Update(1.0 / 60.0, 0.05);
                for (var j = 0; j < 4; j++) fine.Update(1.0 / 240.0, 0.05);
            }

            Assert.True(Math.Abs(coarse.Value - fine.Value) < 0.001);
            Assert.True(Math.Abs(coarse.Velocity - fine.Velocity) < 0.002);
        }
    }

    [Fact]
    public void MorphSpring_IsCriticallyDamped_AndNeverOvershoots()
    {
        var spring = new WacislandSpring(0.0, WacislandMotion.Stiffness * WacislandMotion.MorphStiffnessFactor, 0.0);
        Assert.Equal(WacislandMotion.Stiffness * WacislandMotion.MorphStiffnessFactor, spring.Frequency * spring.Frequency, 9);
        Assert.Equal(0.0, spring.Oscillation, 12);

        spring.SetTarget(1.0);
        var peak = 0.0;
        var active = true;
        var frames = 0;
        while (active && frames < 2000)
        {
            active = spring.Update(Frame120, WacislandMotion.MorphTolerance);
            peak = Math.Max(peak, spring.Value);
            frames++;
        }

        Assert.False(active);
        Assert.True(frames < 180); // 临界阻尼在 ~0.5s 左右收敛到 0.001 阈值
        Assert.True(peak <= 1.0);
        Assert.Equal(1.0, spring.Value);
        Assert.Equal(0.0, spring.Velocity);
    }

    [Fact]
    public void TimeScaling_EqualsSteppingTheReferenceSpringSlower()
    {
        // 用户时长设置按 k/s² 缩放：倍率 s=2 时同一帧的时间步长 ×2 应与原始弹簧逐位等价。
        var baseline = new WacislandSpring(0.0, WacislandMotion.Stiffness, WacislandMotion.Bounce);
        var slow = new WacislandSpring(0.0,
            WacislandMotion.TimeScaledStiffness(WacislandMotion.Stiffness, 2.0), WacislandMotion.Bounce);
        baseline.SetTarget(1.0);
        slow.SetTarget(1.0);

        for (var i = 0; i < 8; i++) baseline.Update(1.0 / 120.0, 1e-9);
        for (var i = 0; i < 8; i++) slow.Update(2.0 / 120.0, 1e-9);

        Assert.Equal(baseline.Value, slow.Value, 9);
        Assert.Equal(baseline.Velocity / 2.0, slow.Velocity, 8); // 时间拉长 s 倍 ⇒ 速度 ×1/s
        Assert.Equal(WacislandMotion.Stiffness, WacislandMotion.TimeScaledStiffness(WacislandMotion.Stiffness, 1.0), 12);
        Assert.Equal(WacislandMotion.Stiffness, WacislandMotion.TimeScaledStiffness(WacislandMotion.Stiffness, 0.0), 12);
    }

    [Fact]
    public void PanelAndCompactCurves_MatchWacislandMorphWindows()
    {
        Assert.Equal(0.0, WacislandMotion.PanelOpacity(0.0), 12);
        Assert.Equal(0.0, WacislandMotion.PanelOpacity(0.50), 12);
        Assert.Equal(0.5, WacislandMotion.PanelOpacity(0.70), 12); // 0.50..0.90 中点
        Assert.Equal(1.0, WacislandMotion.PanelOpacity(0.90), 12);
        Assert.Equal(1.0, WacislandMotion.PanelOpacity(1.0), 12);

        var previous = -1.0;
        for (var i = 0; i <= 100; i++)
        {
            var panel = WacislandMotion.PanelOpacity(i / 100.0);
            Assert.True(panel >= previous);
            previous = panel;
        }

        Assert.Equal(1.0, WacislandMotion.CompactOpacity(0.0), 12);
        Assert.Equal(1.0, WacislandMotion.CompactOpacity(0.05), 12);
        Assert.Equal(0.5, WacislandMotion.CompactOpacity(0.175), 12); // 0.05..0.30 中点
        Assert.Equal(0.0, WacislandMotion.CompactOpacity(0.30), 12);
        Assert.Equal(0.0, WacislandMotion.CompactOpacity(1.0), 12);

        var prevCompact = 2.0;
        for (var i = 0; i <= 100; i++)
        {
            var compact = WacislandMotion.CompactOpacity(i / 100.0);
            Assert.True(compact <= prevCompact);
            prevCompact = compact;
        }
    }

    [Fact]
    public void TransitionBlur_FollowsWacislandSigmaCurve()
    {
        Assert.Equal(0.0, WacislandMotion.TransitionBlurSigma(false, 0.5));
        Assert.Equal(0.0, WacislandMotion.TransitionBlurSigma(true, 0.0));
        Assert.Equal(0.0, WacislandMotion.TransitionBlurSigma(true, 0.02)); // σ=0.22 < 0.35
        Assert.Equal(0.0, WacislandMotion.TransitionBlurSigma(true, 1.0));
        Assert.Equal(0.0, WacislandMotion.TransitionBlurSigma(true, 0.99)); // σ=0.12 < 0.35

        Assert.Equal(2.2, WacislandMotion.TransitionBlurSigma(true, 0.2), 9); // 紧凑侧 min(0.2*11, 9)
        var mid = WacislandMotion.TransitionBlurSigma(true, 0.5);
        Assert.InRange(mid, 5.65, 5.85); // compact 5.5 → expanded 6.0，smoothstep 混合
        Assert.Equal(3.84, WacislandMotion.TransitionBlurSigma(true, 0.68), 9); // (1-0.68)*12

        var max = 0.0;
        for (var i = 0; i <= 1000; i++)
            max = Math.Max(max, WacislandMotion.TransitionBlurSigma(true, i / 1000.0));
        Assert.InRange(max, 5.7, 9.0);
    }

    [Fact]
    public void SoftenUndershoot_OnlyLimitsValuesBelowRest()
    {
        Assert.Equal(20.0, WacislandMotion.SoftenUndershoot(20.0, 20.0, 5.0), 12);
        Assert.Equal(25.0, WacislandMotion.SoftenUndershoot(25.0, 20.0, 5.0), 12);
        Assert.Equal(17.5, WacislandMotion.SoftenUndershoot(15.0, 20.0, 5.0), 12); // 20 - 5/(1+5/5)
        Assert.Equal(17.777777777778, WacislandMotion.SoftenUndershoot(16.0, 20.0, 5.0), 9); // 20 - 4/(1+4/5)

        var extreme = WacislandMotion.SoftenUndershoot(20.0 - 10_000.0, 20.0, 5.0);
        Assert.InRange(extreme, 15.0, 20.0); // 永不低于 rest-room
        Assert.True(extreme > 20.0 - 10_000.0);

        Assert.Equal(20.0, WacislandMotion.SoftenUndershoot(double.NaN, 20.0, 5.0), 12);
        Assert.Equal(19.0, WacislandMotion.SoftenUndershoot(19.0, 20.0, 0.0), 12); // 无 room 时原样
    }

    [Fact]
    public void ClampRadius_StaysInsideCardAndNeverDropsBelowMinimum()
    {
        Assert.Equal(20.0, WacislandMotion.ClampRadius(33.0, 300.0, 40.0), 9);
        Assert.Equal(4.0, WacislandMotion.ClampRadius(1.0, 300.0, 48.0), 9);
        Assert.Equal(20.0, WacislandMotion.ClampRadius(28.0, 40.0, 48.0), 9);
        Assert.Equal(24.0, WacislandMotion.ClampRadius(28.0, 300.0, 48.0), 9);
        Assert.Equal(4.0, WacislandMotion.ClampRadius(double.NaN, 300.0, 48.0), 9);
    }

    [Fact]
    public void CardMorph_ExpandConvergesWithOvershoot_ThenRestsExactly()
    {
        var morph = new IslandCardMorph();
        morph.SetTuning(WacislandMotion.Stiffness);
        morph.SnapTo(300.0, 56.0, 28.0, 0.0);
        Assert.Equal(0.0, morph.PanelOpacity, 12);
        Assert.Equal(1.0, morph.CompactOpacity, 12);

        morph.SetTargets(496.0, 215.0, 33.0, 1.0);
        Assert.False(morph.WidthApproachingFromAbove);
        var maxWidth = 0.0;
        var maxHeight = 0.0;
        var maxMorph = 0.0;
        var frames = 0;
        while (morph.Step(Frame120) && frames < 2400)
        {
            maxWidth = Math.Max(maxWidth, morph.DisplayWidth);
            maxHeight = Math.Max(maxHeight, morph.DisplayHeight);
            maxMorph = Math.Max(maxMorph, morph.Morph.Value);
            frames++;
        }

        Assert.True(frames < 900, $"frames={frames}"); // ~2s 内必须自然收敛
        Assert.Equal(496.0, morph.DisplayWidth, 6);
        Assert.Equal(215.0, morph.DisplayHeight, 6);
        Assert.Equal(33.0, morph.DisplayRadius, 6);
        Assert.Equal(1.0, morph.MorphProgress, 6);
        Assert.Equal(1.0, morph.PanelOpacity, 6);
        Assert.Equal(0.0, morph.CompactOpacity, 6);
        // Wacisland 的 Q 弹过冲：约 6% 的行程（196 → ~12px、159 → ~10px），不是目标值的百分比。
        Assert.True(maxWidth > 496.0 + (496.0 - 300.0) * 0.04, $"maxWidth={maxWidth}");
        Assert.True(maxHeight > 215.0 + (215.0 - 56.0) * 0.04, $"maxHeight={maxHeight}");
        Assert.True(maxMorph <= 1.0); // morph 弹簧临界阻尼，不过冲
    }

    [Fact]
    public void CardMorph_CollapseNeverDipsMoreThanTheUndershootRoom()
    {
        var morph = new IslandCardMorph();
        morph.SetTuning(WacislandMotion.Stiffness);
        morph.SnapTo(496.0, 215.0, 33.0, 1.0);
        morph.SetTargets(300.0, 56.0, 28.0, 0.0);
        Assert.True(morph.WidthApproachingFromAbove);

        var minWidth = double.MaxValue;
        var minHeight = double.MaxValue;
        var minRawWidth = double.MaxValue;
        var minRawHeight = double.MaxValue;
        var frames = 0;
        while (morph.Step(Frame120) && frames < 2400)
        {
            minWidth = Math.Min(minWidth, morph.DisplayWidth);
            minHeight = Math.Min(minHeight, morph.DisplayHeight);
            minRawWidth = Math.Min(minRawWidth, morph.Width.Value);
            minRawHeight = Math.Min(minRawHeight, morph.Height.Value);
            frames++;
        }

        Assert.True(frames < 900);
        Assert.True(minRawWidth < 300.0, $"raw minWidth={minRawWidth}"); // 原始弹簧确实会回弹过冲
        Assert.True(minRawHeight < 56.0, $"raw minHeight={minRawHeight}");
        Assert.InRange(minWidth, 295.0, 300.0); // 最多低于目标 5px
        Assert.InRange(minHeight, 53.0, 56.0);  // 最多低于目标 3px
        Assert.Equal(300.0, morph.DisplayWidth, 6);
        Assert.Equal(56.0, morph.DisplayHeight, 6);
        Assert.Equal(28.0, morph.DisplayRadius, 6);
        Assert.Equal(0.0, morph.MorphProgress, 6);
        Assert.Equal(0.0, morph.PanelOpacity, 12);
        Assert.Equal(1.0, morph.CompactOpacity, 12);
    }

    [Fact]
    public void CardMorph_RetargetMidFlight_IsContinuous()
    {
        var morph = new IslandCardMorph();
        morph.SetTuning(WacislandMotion.Stiffness);
        morph.SnapTo(300.0, 56.0, 28.0, 0.0);
        morph.SetTargets(496.0, 215.0, 33.0, 1.0);
        for (var i = 0; i < 10; i++) morph.Step(Frame120);
        Assert.True(morph.Morph.Value > 0.0 && morph.Morph.Value < 1.0);

        var width = morph.Width.Value;
        var widthVelocity = morph.Width.Velocity;
        var height = morph.Height.Value;
        var heightVelocity = morph.Height.Velocity;
        var morphValue = morph.Morph.Value;
        var morphVelocity = morph.Morph.Velocity;

        // 展开途中反向：只改目标，值与速度原样保留。
        morph.SetTargets(300.0, 56.0, 28.0, 0.0);
        Assert.Equal(width, morph.Width.Value);
        Assert.Equal(widthVelocity, morph.Width.Velocity);
        Assert.Equal(height, morph.Height.Value);
        Assert.Equal(heightVelocity, morph.Height.Velocity);
        Assert.Equal(morphValue, morph.Morph.Value);
        Assert.Equal(morphVelocity, morph.Morph.Velocity);
        Assert.True(morph.WidthApproachingFromAbove);

        // 反向后的第一帧只移动一个 velocity·dt 量级的小段，不会跳变。
        morph.Step(Frame120);
        Assert.True(Math.Abs(morph.Width.Value - width) <= Math.Abs(widthVelocity) * Frame120 + 0.01);
        Assert.True(Math.Abs(morph.Morph.Value - morphValue) <= Math.Abs(morphVelocity) * Frame120 + 0.0001);

        var frames = 0;
        while (morph.Step(Frame120) && frames < 2400) frames++;
        Assert.True(frames < 900);
        Assert.Equal(300.0, morph.DisplayWidth, 6);
        Assert.Equal(56.0, morph.DisplayHeight, 6);
        Assert.Equal(28.0, morph.DisplayRadius, 6);
        Assert.Equal(0.0, morph.MorphProgress, 6);
    }

    [Fact]
    public void CardMorph_RadiusIsIndependentSpringClampedToCard()
    {
        var morph = new IslandCardMorph();
        morph.SetTuning(WacislandMotion.Stiffness);
        morph.SnapTo(300.0, 40.0, 20.0, 0.0);
        // 目标圆角 33 但高度 40 → 显示圆角永远不超过 20；且与宽高共用同一刚度/回弹。
        morph.SetTargets(300.0, 40.0, 33.0, 1.0);
        Assert.Equal(morph.Width.Frequency, morph.Radius.Frequency, 12);
        Assert.Equal(morph.Width.Decay, morph.Radius.Decay, 12);
        Assert.True(morph.Radius.Tolerance == WacislandMotion.GeometryTolerance);
        Assert.True(morph.Morph.Tolerance == WacislandMotion.MorphTolerance);

        var maxRadius = 0.0;
        var frames = 0;
        while (morph.Step(Frame120) && frames < 2400)
        {
            maxRadius = Math.Max(maxRadius, morph.DisplayRadius);
            frames++;
        }

        Assert.Equal(20.0, maxRadius, 6);
        Assert.Equal(20.0, morph.DisplayRadius, 6);
        Assert.Equal(33.0, morph.Radius.Value, 6); // 弹簧本身到达目标，显示时才被卡片尺寸钳制
    }
}
