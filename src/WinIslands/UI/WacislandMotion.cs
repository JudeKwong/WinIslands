using System;

namespace WinIslands.UI;

/// <summary>
/// Wacisland（https://github.com/GEORGEWWWU/Wacisland，MIT）灵动岛展开/收起弹簧的 1:1 移植。
///
/// 对应参考实现 <c>src/physics.rs</c> 的 <c>Spring</c>：
///   • 用「刚度 stiffness (k)」和「回弹 bounce (0..1)」参数化，而不是 UIKit 的 response/ζ；
///   • ω0 = √k，ζ = 1 − bounce，α = ω0·ζ，ωd = ω0·√(1−ζ²)；
///   • 解析解逐帧推进，不依赖固定时长；改目标（SetTarget）只换平衡点，
///     当前值与速度原样保留 → 中途展开/收起可无缝打断（Wacisland 的 retarget 语义）；
///   • 位移和速度同时小于阈值时 SnapToTarget。
/// 参考实现测试参数：k=290、bounce=0.34（ζ=0.66，峰值过冲约 6.3%）。
/// </summary>
public sealed class WacislandSpring
{
    /// <summary>当前值（像素 / 透明度 / 形变进度）。</summary>
    public double Value { get; private set; }

    /// <summary>当前速度（单位/秒）。</summary>
    public double Velocity { get; private set; }

    /// <summary>目标值（平衡位置）。</summary>
    public double Target { get; private set; }

    /// <summary>固有角频率 ω0 = √k (rad/s)。</summary>
    public double Frequency { get; private set; }

    /// <summary>衰减系数 α = ω0·ζ。</summary>
    public double Decay { get; private set; }

    /// <summary>阻尼角频率 ωd = ω0·√(1−ζ²)；临界/过阻尼时为 0。</summary>
    public double Oscillation { get; private set; }

    /// <summary>该弹簧在帧循环里使用的收敛阈值（几何 0.05 / 形变进度 0.001，与参考实现调用点一致）。</summary>
    public double Tolerance { get; set; } = WacislandMotion.GeometryTolerance;

    public WacislandSpring()
    {
        SetTuning(WacislandMotion.Stiffness, WacislandMotion.Bounce);
    }

    public WacislandSpring(double initial, double stiffness, double bounce)
    {
        Value = initial;
        Target = initial;
        SetTuning(stiffness, bounce);
    }

    /// <summary>按 Wacisland 的公式换算物理参数：frequency=√k、damping_ratio=1−bounce。</summary>
    public void SetTuning(double stiffness, double bounce)
    {
        var k = double.IsFinite(stiffness) && stiffness > 0 ? stiffness : WacislandMotion.Stiffness;
        var b = double.IsFinite(bounce) ? Math.Clamp(bounce, 0.0, 0.95) : WacislandMotion.Bounce;
        Frequency = Math.Sqrt(k);
        var dampingRatio = 1.0 - b;
        Decay = Frequency * dampingRatio;
        var under = 1.0 - dampingRatio * dampingRatio;
        Oscillation = under > 0.0 ? Frequency * Math.Sqrt(under) : 0.0;
    }

    public void SetTarget(double target) => Target = target;

    public void SnapToTarget()
    {
        Value = Target;
        Velocity = 0.0;
    }

    /// <summary>把当前值与目标直接设为给定值并清零速度（开始一段新动画前的几何同步）。</summary>
    public void SnapTo(double value)
    {
        Value = value;
        Target = value;
        Velocity = 0.0;
    }

    /// <summary>与参考实现一致的活跃判定：位移或速度仍超过阈值。</summary>
    public bool IsActive(double tolerance) =>
        Math.Abs(Value - Target) >= tolerance || Math.Abs(Velocity) >= tolerance * Frequency;

    /// <summary>
    /// 推进一帧：阻尼简谐振子的解析解。<paramref name="dt"/> 为秒。
    /// 返回是否仍在运动；不再运动时会吸附到目标（Value==Target、Velocity==0）。
    /// </summary>
    public bool Update(double dt, double tolerance)
    {
        if (!double.IsFinite(dt) || dt <= 0)
            return IsActive(tolerance);

        if (IsActive(tolerance))
        {
            var displacement = Value - Target;
            var decay = Math.Exp(-Decay * dt);
            double sineOverFrequency, cosine;
            if (Oscillation > 0.0)
            {
                var (sine, cos) = Math.SinCos(Oscillation * dt);
                sineOverFrequency = sine / Oscillation;
                cosine = cos;
            }
            else
            {
                // 临界/过阻尼：sin(ωd·t)/ωd → t，cos → 1（与参考实现同一退化写法）。
                sineOverFrequency = dt;
                cosine = 1.0;
            }

            var velocity = Velocity;
            var frequencySquared = Frequency * Frequency;
            Value = Target + decay * (displacement * cosine
                + (velocity + Decay * displacement) * sineOverFrequency);
            Velocity = decay * (velocity * cosine
                - (Decay * velocity + frequencySquared * displacement) * sineOverFrequency);
        }

        var active = IsActive(tolerance);
        if (!active) SnapToTarget();
        return active;
    }
}

/// <summary>
/// Wacisland 展开动效的固定参数与纯函数曲线。
/// 数值全部取自参考实现（k=290、bounce=0.34、morph 弹簧 k×1.05 且 bounce=0、
/// 展开内容淡入窗口 0.50→0.90、基础区淡出窗口 0.05→0.30、收起过冲柔化 room 5/3 px、
/// 过渡模糊 σ 混合窗口 0.30→0.68）。
/// </summary>
public static class WacislandMotion
{
    /// <summary>参考实现默认刚度（cfg.spring_stiffness）。</summary>
    public const double Stiffness = 290.0;

    /// <summary>参考实现默认回弹（cfg.spring_bounce=34 → 0.34），对应阻尼比 ζ=0.66。</summary>
    public const double Bounce = 0.34;

    /// <summary>形变进度（morph）弹簧的刚度系数：基础刚度 × 1.05，bounce=0（临界阻尼）。</summary>
    public const double MorphStiffnessFactor = 1.05;

    /// <summary>几何弹簧（宽/高/圆角）的收敛阈值，0.05 DIP，与参考实现 update(dt, 0.05) 一致。</summary>
    public const double GeometryTolerance = 0.05;

    /// <summary>morph 弹簧的收敛阈值，与参考实现 update(dt, 0.001) 一致。</summary>
    public const double MorphTolerance = 0.001;

    /// <summary>收起时宽度过冲柔化上限（px）：最多比目标小 5px。</summary>
    public const double WidthUndershootRoom = 5.0;

    /// <summary>收起时高度过冲柔化上限（px）：最多比目标小 3px。</summary>
    public const double HeightUndershootRoom = 3.0;

    /// <summary>圆角下限（WinIslands 的圆角不变量：任何帧都不小于 4）。</summary>
    public const double MinRadius = 4.0;

    /// <summary>
    /// 展开内容（panel）淡入窗口：morph ∈ [0.50, 0.90] 完全浮现。
    /// 对应 Wacisland「展开组件面板」分支的 smoothstep(0.50, 0.90, morph_t)
    /// （WacDesign 动效规范：展开内容在 morph_t ∈ [0.50, 0.90] 浮现）。
    /// </summary>
    public const double PanelStart = 0.50;
    public const double PanelEnd = 0.90;

    /// <summary>
    /// 紧凑基础区淡出窗口：morph ∈ [0.05, 0.30] 原位淡出。
    /// 对应 Wacisland 展开组件面板时的基础区 1 − smoothstep(0.05, 0.30, morph_t)。
    /// </summary>
    public const double CompactStart = 0.05;
    public const double CompactEnd = 0.30;

    /// <summary>过渡模糊混合窗口：morph ∈ [0.30, 0.68] 从紧凑侧模糊过渡到展开侧模糊。</summary>
    public const double BlurBlendStart = 0.30;
    public const double BlurBlendEnd = 0.68;

    /// <summary>过渡模糊低于该 σ 视为 0（参考实现 threshold 0.35）。</summary>
    public const double BlurThreshold = 0.35;

    /// <summary>参考实现 smoothstep(edge0, edge1, x)。</summary>
    public static double SmoothStep(double edge0, double edge1, double x)
    {
        var span = edge1 - edge0;
        if (!(Math.Abs(span) > double.Epsilon)) return x < edge0 ? 0.0 : 1.0;
        var t = Clamp01((x - edge0) / span);
        return t * t * (3.0 - 2.0 * t);
    }

    public static double Clamp01(double v) => v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : double.IsNaN(v) ? 0.0 : v;

    /// <summary>
    /// 按用户动画时长/低功耗倍率缩放刚度：时间倍率 s 等效于用时间 s·t 走原始弹簧，
    /// 因此 k' = k / s²。s=1（默认 700ms、非低功耗）时与 Wacisland 默认完全一致。
    /// </summary>
    public static double TimeScaledStiffness(double stiffness, double timeScale)
    {
        if (!double.IsFinite(timeScale) || timeScale <= 0.0) return stiffness;
        return stiffness / (timeScale * timeScale);
    }

    /// <summary>
    /// Wacisland 的收起过冲柔化：只在值低于静止值时生效，
    /// 把「低于目标的距离 d」映射为 d / (1 + d/room)，因此最多低于目标 room 像素。
    /// 让收起（及紧凑态缩小）时的回弹不会把胶囊压得比目标尺寸小太多。
    /// </summary>
    public static double SoftenUndershoot(double value, double rest, double room)
    {
        if (!double.IsFinite(value) || !double.IsFinite(rest)) return rest;
        if (!(room > 0.0) || double.IsInfinity(room)) return value;
        var distance = rest - value;
        if (distance <= 0.0) return value;
        return rest - distance / (1.0 + distance / room);
    }

    /// <summary>展开内容不透明度（panel，对应 renderer 中展开组件的 smoothstep(0.50, 0.90, morph)）。</summary>
    public static double PanelOpacity(double morph) => SmoothStep(PanelStart, PanelEnd, morph);

    /// <summary>
    /// 紧凑基础区不透明度：参考实现展开组件时的 1 − smoothstep(0.05, 0.30, morph)，
    /// 胶囊内的基础内容在形变刚开始时就原位淡出，把中段留给形状自身的弹簧运动。
    /// </summary>
    public static double CompactOpacity(double morph) => 1.0 - SmoothStep(CompactStart, CompactEnd, morph);

    /// <summary>
    /// 过渡模糊 σ（DIP）：紧凑侧 `min(morph×11, 9)` 随展开逐渐变糊，
    /// 展开侧 `(1−morph)×12` 随到达逐渐清晰，中间用 smoothstep(0.30, 0.68) 混合。
    /// σ ≤ 0.35 视为 0（关闭特效）。
    /// </summary>
    public static double TransitionBlurSigma(bool enabled, double morph)
    {
        if (!enabled) return 0.0;
        var m = Clamp01(morph);
        var compactSigma = Math.Min(m * 11.0, 9.0);
        var expandedSigma = (1.0 - m) * 12.0;
        var blend = SmoothStep(BlurBlendStart, BlurBlendEnd, m);
        var sigma = compactSigma + (expandedSigma - compactSigma) * blend;
        return sigma > BlurThreshold ? sigma : 0.0;
    }

    /// <summary>Wacisland 的圆角每帧钳制：不下于下限，也不超过当前宽/高的一半。</summary>
    public static double ClampRadius(double radius, double width, double height, double minRadius = MinRadius)
    {
        if (!double.IsFinite(radius)) radius = minRadius;
        var limit = Math.Min(width, height) * 0.5;
        if (!double.IsFinite(limit) || limit < minRadius) limit = minRadius;
        return Math.Clamp(radius, minRadius, limit);
    }
}

/// <summary>
/// WinIslands 卡片展开/收起的一套 Wacisland 同源弹簧：
/// 宽、高、圆角三个几何弹簧共用同一刚度/回弹；形变进度 morph 用 k×1.05 的临界阻尼弹簧。
/// 纯逻辑（不含 WPF），由 SpringTicker 逐帧推进，便于单元测试。
/// </summary>
public sealed class IslandCardMorph
{
    public WacislandSpring Width { get; } = new() { Tolerance = WacislandMotion.GeometryTolerance };
    public WacislandSpring Height { get; } = new() { Tolerance = WacislandMotion.GeometryTolerance };
    public WacislandSpring Radius { get; } = new() { Tolerance = WacislandMotion.GeometryTolerance };
    public WacislandSpring Morph { get; } = new() { Tolerance = WacislandMotion.MorphTolerance };

    /// <summary>参考实现 width_approaching_from_above：目标变小且当前值在目标上方时，宽度过冲需要柔化。</summary>
    public bool WidthApproachingFromAbove { get; private set; }

    /// <summary>实际写回卡片的宽度（含收起时的过冲柔化）。</summary>
    public double DisplayWidth => WidthApproachingFromAbove
        ? WacislandMotion.SoftenUndershoot(Width.Value, Width.Target, WacislandMotion.WidthUndershootRoom)
        : Width.Value;

    /// <summary>实际写回卡片的高度；收起/紧凑态时做过冲柔化（Wacisland 对媒体高度的 soften_undershoot）。</summary>
    public double DisplayHeight => Morph.Target <= 0.0
        ? WacislandMotion.SoftenUndershoot(Height.Value, Height.Target, WacislandMotion.HeightUndershootRoom)
        : Height.Value;

    /// <summary>实际写回卡片的圆角：半径弹簧值钳制在 [4, min(w,h)/2]。</summary>
    public double DisplayRadius => WacislandMotion.ClampRadius(Radius.Value, DisplayWidth, DisplayHeight);

    /// <summary>形变进度 morph_t（Spring 值钳制到 0..1）。</summary>
    public double MorphProgress => WacislandMotion.Clamp01(Morph.Value);

    /// <summary>展开内容不透明度（Wacisland panel_opacity）。</summary>
    public double PanelOpacity => WacislandMotion.PanelOpacity(MorphProgress);

    /// <summary>紧凑基础区不透明度（Wacisland compact_alpha）。</summary>
    public double CompactOpacity => WacislandMotion.CompactOpacity(MorphProgress);

    /// <summary>过渡模糊 σ（DIP）；不允许模糊时为 0。</summary>
    public double BlurSigma(bool allowBlur) => WacislandMotion.TransitionBlurSigma(allowBlur, MorphProgress);

    /// <summary>宽/高/圆角弹簧使用同一刚度与回弹；morph 弹簧刚度 ×1.05、bounce=0。</summary>
    public void SetTuning(double stiffness)
    {
        var k = double.IsFinite(stiffness) && stiffness > 0 ? stiffness : WacislandMotion.Stiffness;
        Width.SetTuning(k, WacislandMotion.Bounce);
        Height.SetTuning(k, WacislandMotion.Bounce);
        Radius.SetTuning(k, WacislandMotion.Bounce);
        Morph.SetTuning(k * WacislandMotion.MorphStiffnessFactor, 0.0);
    }

    /// <summary>把全部弹簧直接放到给定姿态（Value=Target、速度清零）。</summary>
    public void SnapTo(double width, double height, double radius, double morph)
    {
        Width.SnapTo(width);
        Height.SnapTo(height);
        Radius.SnapTo(radius);
        Morph.SnapTo(morph);
        WidthApproachingFromAbove = false;
    }

    /// <summary>
    /// 设置四个弹簧的新目标。几何值只在目标真正变化（&gt;0.25px）时更新
    /// 「从上方接近」标记；弹值/速度原样保留，从而实现可打断的连续运动。
    /// </summary>
    public void SetTargets(double width, double height, double radius, double morph)
    {
        if (Math.Abs(Width.Target - width) > 0.25)
            WidthApproachingFromAbove = Width.Value > width;
        Width.SetTarget(width);
        Height.SetTarget(height);
        Radius.SetTarget(radius);
        Morph.SetTarget(morph);
    }

    /// <summary>是否还有任一弹簧在收敛（阈值与参考实现调用点一致）。</summary>
    public bool IsActive() =>
        Width.IsActive(Width.Tolerance)
        || Height.IsActive(Height.Tolerance)
        || Radius.IsActive(Radius.Tolerance)
        || Morph.IsActive(Morph.Tolerance);

    /// <summary>按共享帧节拍推进一帧（四个弹簧全部推进后才返回是否仍在运动；供测试与纯模拟使用）。</summary>
    public bool Step(double dt)
    {
        var w = Width.Update(dt, Width.Tolerance);
        var h = Height.Update(dt, Height.Tolerance);
        var r = Radius.Update(dt, Radius.Tolerance);
        var m = Morph.Update(dt, Morph.Tolerance);
        return w | h | r | m;
    }
}
