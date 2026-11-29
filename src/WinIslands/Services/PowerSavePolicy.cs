using System;

namespace WinIslands.Services;

/// <summary>
/// 省电策略：电池供电或系统省电模式（Battery Saver）时降低轮询与渲染开销。
/// 纯托管、无平台调用，Windows 与 macOS 11 兼容通道可共用同一份判定逻辑，也便于单元测试。
/// 任何读取失败都应回退到"不省电"，不能让检测本身影响主流程。
/// </summary>
public static class PowerSavePolicy
{
    /// <summary>岛可见时的轻量轮询间隔（音量 / 复制 / 下载检测需要及时响应）。</summary>
    public static readonly TimeSpan VisiblePoll = TimeSpan.FromSeconds(1);

    /// <summary>岛隐藏时的轮询间隔（接电源）。</summary>
    public static readonly TimeSpan HiddenPoll = TimeSpan.FromSeconds(5);

    /// <summary>岛隐藏 + 省电时的轮询间隔：进一步减少后台唤醒。</summary>
    public static readonly TimeSpan HiddenPollSaving = TimeSpan.FromSeconds(10);

    /// <summary>省电时昂贵轮询（系统状态 / 快捷开关 / 输入法）每 N 个 tick 执行一次。</summary>
    public const int SavingPollDivisor = 2;

    /// <summary>电池供电或系统省电模式开启时进入省电档。</summary>
    public static bool ShouldSavePower(bool onBattery, bool batterySaverEnabled)
        => onBattery || batterySaverEnabled;

    /// <summary>隐藏状态下的轮询间隔。</summary>
    public static TimeSpan ResolveHiddenInterval(bool savePower)
        => savePower ? HiddenPollSaving : HiddenPoll;

    /// <summary>
    /// 动画帧率上限：远程桌面 / 省电档固定 30 FPS；用户低功耗模式 60 FPS；否则跟随硬件档位。
    /// 省电优先于低功耗设置，因为电池续航比动画顺滑更重要。
    /// </summary>
    public static int ResolveFrameRate(int hardwareFrameRate, bool lowPowerMode, bool remoteSession, bool savePower)
        => remoteSession || savePower ? 30 : lowPowerMode ? 60 : hardwareFrameRate;

    /// <summary>省电档下第 tick 次是否执行昂贵轮询；非省电档每次都执行。</summary>
    public static bool ShouldRunCostlyPoll(long tick, bool savePower)
        => !savePower || tick % SavingPollDivisor == 0;

    /// <summary>
    /// 系统省电模式（Battery Saver）下推迟“定时”插件进程；启动时的一次运行仍保留，
    /// 避免刚开机或刚切到省电时插件数据整体消失。仅电池供电（未开省电）不算。
    /// </summary>
    public static bool ShouldDeferScheduledPlugin(int intervalSeconds, bool batterySaverEnabled)
        => batterySaverEnabled && intervalSeconds > 0;

    /// <summary>
    /// 插件运行入口的统一判定：只有"定时触发"的运行会在系统省电模式下被推迟；
    /// 启动时的那一次运行（scheduledRun=false）始终保留，避免刚开机或刚切到省电时组件数据整体消失。
    /// </summary>
    public static bool ShouldDeferPluginRun(bool scheduledRun, int intervalSeconds, bool batterySaverEnabled)
        => ShouldDeferScheduledPlugin(intervalSeconds, batterySaverEnabled) && scheduledRun;
}
