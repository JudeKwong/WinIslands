using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class PowerSavePolicyTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void ShouldSavePower_CombinesBatteryAndSystemSaver(bool onBattery, bool saver, bool expected)
        => Assert.Equal(expected, PowerSavePolicy.ShouldSavePower(onBattery, saver));

    [Fact]
    public void VisiblePoll_StaysAtOneSecondForResponsiveness()
        => Assert.Equal(TimeSpan.FromSeconds(1), PowerSavePolicy.VisiblePoll);

    [Fact]
    public void HiddenInterval_SlowsDownWhenSaving()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), PowerSavePolicy.ResolveHiddenInterval(savePower: false));
        Assert.Equal(TimeSpan.FromSeconds(10), PowerSavePolicy.ResolveHiddenInterval(savePower: true));
    }

    [Theory]
    [InlineData(120, false, false, false, 120)] // 全速：跟随硬件档位
    [InlineData(60, false, false, false, 60)]   // 60Hz 面板保持 60
    [InlineData(120, true, false, false, 60)]   // 用户低功耗模式
    [InlineData(120, false, true, false, 30)]   // 远程桌面
    [InlineData(120, false, false, true, 30)]   // 电池供电 / 系统省电
    [InlineData(120, true, false, true, 30)]    // 省电优先于低功耗设置
    public void FrameRate_PrioritizesSavingThenLowPowerThenHardware(
        int hardware, bool lowPower, bool remote, bool saving, int expected)
        => Assert.Equal(expected, PowerSavePolicy.ResolveFrameRate(hardware, lowPower, remote, saving));

    [Theory]
    [InlineData(60, true, true)]
    [InlineData(5, true, true)]
    [InlineData(0, true, false)]   // 纯启动插件（无定时间隔）不受省电影响
    [InlineData(60, false, false)] // 仅电池供电、未开省电：照常运行
    public void ScheduledPlugin_IsDeferredOnlyUnderBatterySaver(int interval, bool saver, bool expected)
        => Assert.Equal(expected, PowerSavePolicy.ShouldDeferScheduledPlugin(interval, saver));

    [Theory]
    [InlineData(false, 60, true, false)]  // 启动运行：省电模式下仍保留一次
    [InlineData(false, 0, true, false)]   // 纯启动插件：不受省电影响
    [InlineData(true, 60, true, true)]    // 定时运行：省电模式推迟
    [InlineData(true, 60, false, false)]  // 定时运行：未开省电照常执行
    public void StartupRun_IsNeverDeferredByBatterySaver(bool scheduledRun, int interval, bool saver, bool expected)
        => Assert.Equal(expected, PowerSavePolicy.ShouldDeferPluginRun(scheduledRun, interval, saver));

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]
    [InlineData(4, true, true)]
    [InlineData(1, false, true)]
    [InlineData(2, false, true)]
    public void ShouldRunCostlyPoll_HalvesCadenceOnlyWhenSaving(long tick, bool saving, bool expected)
        => Assert.Equal(expected, PowerSavePolicy.ShouldRunCostlyPoll(tick, saving));
}
