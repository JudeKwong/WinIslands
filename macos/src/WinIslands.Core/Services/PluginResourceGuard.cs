using System;

namespace WinIslands.Services;

/// <summary>插件进程资源判定结果。</summary>
public enum PluginResourceVerdict
{
    /// <summary>资源占用正常。</summary>
    Ok = 0,
    /// <summary>内存超过硬上限，应立即终止。</summary>
    KillMemory = 1,
    /// <summary>CPU 持续超过硬上限，应立即终止。</summary>
    KillCpu = 2,
}

/// <summary>
/// 插件资源硬上限（纯逻辑，便于单元测试）：
/// - 内存：单个插件进程树 512 MB；
/// - CPU：单核占用持续 50% 以上，连续 3 次采样（默认 2 秒一次，约 6 秒）；
/// 任何一项超限都会返回终止指令，由调用方强杀整个进程树。
/// </summary>
public static class PluginResourceGuard
{
    /// <summary>每插件进程树内存硬上限：512 MB。</summary>
    public const long MaxMemoryBytes = 512L * 1024 * 1024;

    /// <summary>单核 CPU 占用硬上限（百分比）。</summary>
    public const double MaxCpuPercent = 50d;

    /// <summary>连续超限采样次数（3 次 × 2 秒 ≈ 6 秒）。</summary>
    public const int CpuSustainedSamples = 3;

    /// <summary>采样间隔（毫秒）。</summary>
    public const int SampleIntervalMilliseconds = 2000;

    /// <summary>累计连续 CPU 超限次数；未超限时清零。</summary>
    public static int NextCpuStreak(double cpuPercent, int currentStreak)
    {
        if (double.IsNaN(cpuPercent) || cpuPercent < 0) return 0;
        if (cpuPercent >= MaxCpuPercent) return Math.Max(0, currentStreak) + 1;
        return 0;
    }

    /// <summary>综合判定：内存优先于 CPU（内存越界立即终止，不等持续采样）。</summary>
    public static PluginResourceVerdict Evaluate(long memoryBytes, int cpuStreak)
    {
        if (memoryBytes > MaxMemoryBytes) return PluginResourceVerdict.KillMemory;
        if (cpuStreak >= CpuSustainedSamples) return PluginResourceVerdict.KillCpu;
        return PluginResourceVerdict.Ok;
    }

    /// <summary>生成可直接写入日志的中文原因。</summary>
    public static string Describe(PluginResourceVerdict verdict, long memoryBytes, double cpuPercent) => verdict switch
    {
        PluginResourceVerdict.KillMemory =>
            $"内存超限：{memoryBytes / (1024d * 1024d):F1} MB > {MaxMemoryBytes / (1024 * 1024)} MB",
        PluginResourceVerdict.KillCpu =>
            $"CPU 持续超限：{cpuPercent:F1}% > {MaxCpuPercent:F0}%（连续 {CpuSustainedSamples} 次采样）",
        _ => $"资源正常：{memoryBytes / (1024d * 1024d):F1} MB，CPU {cpuPercent:F1}%",
    };

    /// <summary>把两次采样的 CPU 时间差换算为单核百分比（0~100+）。</summary>
    public static double CpuPercent(TimeSpan cpuDelta, TimeSpan wallDelta)
    {
        if (wallDelta <= TimeSpan.Zero) return 0;
        var percent = cpuDelta.TotalMilliseconds / wallDelta.TotalMilliseconds * 100d;
        if (double.IsNaN(percent) || percent < 0) return 0;
        return percent;
    }
}
