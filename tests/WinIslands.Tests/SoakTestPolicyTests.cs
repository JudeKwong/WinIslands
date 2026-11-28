using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

public sealed class SoakTestPolicyTests
{
    private const long MiB = 1024L * 1024L;

    private static SoakSample Sample(
        double elapsedSeconds,
        double privateMiB,
        double heapMiB = 20,
        int threads = 12,
        int handles = 300,
        double cpuSeconds = 0)
        => new(
            elapsedSeconds,
            (long)((privateMiB + 100) * MiB),
            (long)(privateMiB * MiB),
            (long)(heapMiB * MiB),
            threads,
            handles,
            cpuSeconds,
            0, 0, 0);

    private static List<SoakSample> Series(
        int count,
        Func<int, SoakSample> factory)
        => Enumerable.Range(0, count).Select(factory).ToList();

    [Fact]
    public void StableSeries_Passes()
    {
        var samples = Series(120, i => Sample(i * 5, 140 + (i % 3)));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.True(result.Passed, string.Join(" | ", result.Violations));
        Assert.Equal(120, result.SampleCount);
        Assert.Equal(595, result.DurationSeconds);
    }

    [Fact]
    public void PrivateMemoryGrowth_IsReported()
    {
        var samples = Series(120, i => Sample(i * 5, 140 + i));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.False(result.Passed);
        Assert.Contains(result.Violations, v => v.Contains("Private memory grew", StringComparison.Ordinal));
        Assert.True(result.PrivateMemoryGrowthMiB > 60);
    }

    [Fact]
    public void ManagedHeapGrowth_IsReported()
    {
        var samples = Series(120, i => Sample(i * 5, 140, heapMiB: 20 + i * 0.5));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.False(result.Passed);
        Assert.Contains(result.Violations, v => v.Contains("Managed heap grew", StringComparison.Ordinal));
    }

    [Fact]
    public void HandleGrowth_IsReported()
    {
        var samples = Series(120, i => Sample(i * 5, 140, handles: 300 + i * 4));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.False(result.Passed);
        Assert.Contains(result.Violations, v => v.Contains("Handle count grew", StringComparison.Ordinal));
        Assert.True(result.HandleGrowth > 400);
    }

    [Fact]
    public void ThreadGrowth_IsReported()
    {
        var samples = Series(120, i => Sample(i * 5, 140, threads: 12 + i / 4));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.False(result.Passed);
        Assert.Contains(result.Violations, v => v.Contains("Thread count grew", StringComparison.Ordinal));
    }

    [Fact]
    public void AverageCpu_IsReported()
    {
        var samples = Series(120, i => Sample(i * 5, 140, cpuSeconds: i * 0.6));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.False(result.Passed);
        Assert.Contains(result.Violations, v => v.Contains("Average CPU", StringComparison.Ordinal));
        Assert.True(result.AverageCpuPercent > 11);
    }

    [Fact]
    public void ShortRun_ExcludesStartupCpuRamp()
    {
        var samples = Series(15, i => Sample(i, 140, cpuSeconds: i < 3 ? i * 0.4 : 0.4 + (i - 3) * 0.01));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.True(result.Passed, string.Join(" | ", result.Violations));
        Assert.InRange(result.CpuWindowSeconds, 10.5, 12.1);
        Assert.True(result.AverageCpuPercent < 2);
    }

    [Fact]
    public void TooFewSamples_IsReported()
    {
        var samples = Series(SoakTestPolicy.MinimumSamples - 1, i => Sample(i * 5, 140));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.False(result.Passed);
        Assert.Contains(result.Violations, v => v.Contains("at least", StringComparison.Ordinal));
    }

    [Fact]
    public void ShrinkingMemory_IsClampedToZero()
    {
        var samples = Series(120, i => Sample(i * 5, 300 - i));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.True(result.Passed, string.Join(" | ", result.Violations));
        Assert.Equal(0, result.PrivateMemoryGrowthMiB);
    }

    [Fact]
    public void SingleMiddleSpike_DoesNotCountAsGrowth()
    {
        var samples = Series(120, i => Sample(i * 5, i == 60 ? 900 : 140));

        var result = SoakTestPolicy.Analyze(samples);

        Assert.True(result.Passed, string.Join(" | ", result.Violations));
        Assert.True(result.PeakPrivateMemoryBytes > 800 * MiB);
    }

    [Fact]
    public void CustomLimits_AreApplied()
    {
        var samples = Series(120, i => Sample(i * 5, 140 + i * 0.2));
        var strict = new SoakLimits(MaxPrivateMemoryGrowthMiB: 5);

        var result = SoakTestPolicy.Analyze(samples, strict);

        Assert.False(result.Passed);
        Assert.Contains("5.0 MiB", result.Violations[0]);
    }

    [Fact]
    public void DefaultLimits_TargetAnEightHourIdleRun()
    {
        var limits = SoakLimits.Default;

        Assert.Equal(128, limits.MaxWorkingSetGrowthMiB);
        Assert.Equal(64, limits.MaxPrivateMemoryGrowthMiB);
        Assert.Equal(32, limits.MaxManagedHeapGrowthMiB);
        Assert.Equal(16, limits.MaxThreadGrowth);
        Assert.Equal(256, limits.MaxHandleGrowth);
        Assert.Equal(10, limits.MaxAverageCpuPercent);
        Assert.Equal(60, limits.CpuWarmupSeconds);
    }
}