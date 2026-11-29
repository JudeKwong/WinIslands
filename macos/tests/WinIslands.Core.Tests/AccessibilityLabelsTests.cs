using System.Linq;
using WinIslands.Services;

namespace WinIslands.Core.Tests;

/// <summary>可访问名称目录：完整性、关键控件覆盖与诊断辅助。</summary>
public class AccessibilityLabelsTests
{
    [Fact]
    public void Catalog_HasNoEmptyKeysOrNames()
    {
        Assert.NotEmpty(AccessibilityLabels.All);
        foreach (var pair in AccessibilityLabels.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(pair.Key));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Name));
        }
    }

    [Fact]
    public void Catalog_HelpTextIsNeverBlankWhitespace()
    {
        foreach (var pair in AccessibilityLabels.All.Where(p => p.Value.HelpText is not null))
        {
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.HelpText));
        }
    }

    [Theory]
    [InlineData("CollapseButton")]
    [InlineData("ProgressSlider")]
    [InlineData("IslandPreviousButton")]
    [InlineData("IslandPlayPauseButton")]
    [InlineData("IslandNextButton")]
    [InlineData("DismissPushButton")]
    [InlineData("PushInputBox")]
    [InlineData("PushSubmitButton")]
    public void IslandControls_AreCovered(string controlName)
    {
        Assert.True(AccessibilityLabels.TryGet(controlName, out var label));
        Assert.False(string.IsNullOrWhiteSpace(label.Name));
    }

    [Theory]
    [InlineData("NavList")]
    [InlineData("LangBox")]
    [InlineData("ThemeBox")]
    [InlineData("ReduceMotionBox")]
    [InlineData("AutoRestartOnHangBox")]
    [InlineData("HistoryClearButton")]
    [InlineData("PluginsList")]
    [InlineData("CheckUpdateButton")]
    public void SettingsControls_AreCovered(string controlName)
        => Assert.True(AccessibilityLabels.TryGet(controlName, out _));

    [Fact]
    public void TryGet_UnknownOrEmptyReturnsFalse()
    {
        Assert.False(AccessibilityLabels.TryGet("DoesNotExist", out _));
        Assert.False(AccessibilityLabels.TryGet("", out _));
        Assert.False(AccessibilityLabels.TryGet(null, out _));
    }

    [Fact]
    public void FindMissing_ReportsOnlyUnknownNames()
    {
        var missing = AccessibilityLabels.FindMissing(new[] { "NavList", "MadeUp", " ", "ProgressSlider" });
        Assert.Single(missing);
        Assert.Equal("MadeUp", missing[0]);
    }
}
