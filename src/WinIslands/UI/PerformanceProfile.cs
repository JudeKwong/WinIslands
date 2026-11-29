using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>
/// 运行时性能画像：远程桌面、无硬件加速的低端 GPU、电池供电 / 系统省电模式等场景下，
/// 自动降低帧率并关闭最昂贵的合成效果（壁纸模糊采样）。
/// 只读探测、全部失败安全降级，不弹窗、不改用户设置。
/// </summary>
internal static class PerformanceProfile
{
    /// <summary>远程桌面会话：合成与壁纸采样走网络回传，必须降级。</summary>
    public static bool IsRemoteSession { get; } = DetectRemoteSession();

    /// <summary>WPF 渲染层级 0：没有可用的硬件加速，模糊采样会明显拖慢 UI。</summary>
    public static bool IsLowEndGpu { get; } = DetectLowEndGpu();

    /// <summary>电源状态缓存：每秒轮询的调速逻辑只会在缓存过期后读一次系统状态。</summary>
    private const long PowerCacheMs = 10_000;
    private static readonly object PowerGate = new();
    private static PowerSnapshot _power = ReadPower();
    private static long _powerReadTick = Environment.TickCount64;

    /// <summary>电池供电（未接电源）。</summary>
    public static bool IsOnBattery { get { RefreshPowerIfStale(); lock (PowerGate) return _power.OnBattery; } }

    /// <summary>Windows 电池省电模式（Battery Saver）已开启。</summary>
    public static bool IsBatterySaverEnabled { get { RefreshPowerIfStale(); lock (PowerGate) return _power.BatterySaver; } }

    /// <summary>是否进入省电档：电池供电或系统省电模式。</summary>
    public static bool IsPowerSaving => IsOnBattery || IsBatterySaverEnabled;

    /// <summary>是否应关闭高开销合成效果（壁纸模糊、亚克力）。</summary>
    public static bool PreferReducedEffects => IsRemoteSession || IsLowEndGpu || IsPowerSaving;

    /// <summary>远程桌面 / 省电档 30 FPS；其余沿用低功耗 60 / 硬件 60–120。</summary>
    internal static int ChooseFrameRate(int hardwareFps, bool lowPowerMode, bool remoteSession, bool savePower)
        => PowerSavePolicy.ResolveFrameRate(hardwareFps, lowPowerMode, remoteSession, savePower);

    /// <summary>按当前机器状态选择帧率（供动画构建调用）。</summary>
    internal static int ChooseFrameRate(int hardwareFps, bool lowPowerMode)
        => ChooseFrameRate(hardwareFps, lowPowerMode, IsRemoteSession, IsPowerSaving);

    private static void RefreshPowerIfStale()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _powerReadTick) < PowerCacheMs) return;
        var snapshot = ReadPower();
        lock (PowerGate)
        {
            _power = snapshot;
            Interlocked.Exchange(ref _powerReadTick, now);
        }
    }

    private static PowerSnapshot ReadPower()
    {
        try
        {
            if (!GetSystemPowerStatus(out var status)) return default;
            // BatteryFlag: 128 = 无系统电池，255 = 未知；两种情况都不当成电池供电。
            var hasBattery = status.BatteryFlag is not 128 and not 255;
            var onBattery = hasBattery && status.AcLineStatus == 0;
            var saver = status.SystemStatusFlag == 1;
            return new PowerSnapshot(onBattery, saver);
        }
        catch { return default; }
    }

    private static bool DetectRemoteSession()
    {
        try { return SystemParameters.IsRemoteSession; }
        catch { return false; }
    }

    private static bool DetectLowEndGpu()
    {
        try { return (RenderCapability.Tier >> 16) == 0; }
        catch { return false; }
    }

    private readonly record struct PowerSnapshot(bool OnBattery, bool BatterySaver);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
