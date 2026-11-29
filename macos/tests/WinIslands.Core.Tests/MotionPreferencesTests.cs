using System;
using WinIslands.Services;

namespace WinIslands.Core.Tests;

/// <summary>减少动态效果：系统输出解析、合并规则与时长计算。</summary>
public class MotionPreferencesTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("yes", true)]
    [InlineData("enabled", true)]
    [InlineData("false", false)]
    [InlineData("no", false)]
    [InlineData("disabled", false)]
    [InlineData("\"1\"", true)]
    [InlineData("  1  ", true)]
    [InlineData("1.0", true)]
    [InlineData("0.0", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    [InlineData("The domain/default pair of (com.apple.universalaccess, reduceMotion) does not exist", false)]
    public void ParseSystemReduceMotion_RecognizesOnlyKnownValues(string? output, bool expected)
        => Assert.Equal(expected, MotionPreferences.ParseSystemReduceMotion(output));

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void ShouldReduceMotion_IsLogicalOr(bool user, bool system, bool expected)
        => Assert.Equal(expected, MotionPreferences.ShouldReduceMotion(user, system));

    [Fact]
    public void LayoutDuration_ReducedIsEffectivelyImmediate()
    {
        var d = MotionPreferences.LayoutDuration(true, 700);
        Assert.Equal(MotionPreferences.ReducedLayoutMilliseconds, d.TotalMilliseconds);
        Assert.True(d.TotalMilliseconds <= 1);
    }

    [Fact]
    public void LayoutDuration_NormalKeepsRequestedValue()
        => Assert.Equal(700d, MotionPreferences.LayoutDuration(false, 700).TotalMilliseconds);

    [Theory]
    [InlineData(-50, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(99999, MotionPreferences.MaxMilliseconds)]
    public void LayoutDuration_ClampsOutOfRangeValues(double requested, double expected)
        => Assert.Equal(expected, MotionPreferences.LayoutDuration(false, requested).TotalMilliseconds);

    [Fact]
    public void FadeDuration_ReducedIsShortButVisible()
    {
        var d = MotionPreferences.FadeDuration(true, 200);
        Assert.True(d.TotalMilliseconds > 0);
        Assert.True(d.TotalMilliseconds <= 100);
    }

    [Fact]
    public void FadeDuration_ReducedNeverExceedsRequested()
        => Assert.Equal(20d, MotionPreferences.FadeDuration(true, 20).TotalMilliseconds);

    [Fact]
    public void FadeDuration_NormalKeepsRequestedValue()
        => Assert.Equal(140d, MotionPreferences.FadeDuration(false, 140).TotalMilliseconds);
}
