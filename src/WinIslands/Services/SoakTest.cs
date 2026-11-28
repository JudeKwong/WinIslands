namespace WinIslands.Services;

/// <summary>One periodic sample taken during a long-running soak test.</summary>
public sealed record SoakSample(
    double ElapsedSeconds,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    long ManagedHeapBytes,
    int ThreadCount,
    int HandleCount,
    double CpuSeconds,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections);

/// <summary>Thresholds for a soak run. Defaults are tuned for an 8-hour idle run.</summary>
public sealed record SoakLimits(
    double MaxWorkingSetGrowthMiB = 128,
    double MaxPrivateMemoryGrowthMiB = 64,
    double MaxManagedHeapGrowthMiB = 32,
    int MaxThreadGrowth = 16,
    int MaxHandleGrowth = 256,
    double MaxAverageCpuPercent = 10,
    double CpuWarmupSeconds = 60)
{
    public static SoakLimits Default { get; } = new();
}

/// <summary>Result of analysing a soak sample series.</summary>
public sealed record SoakAnalysis(
    int SampleCount,
    double DurationSeconds,
    double WorkingSetGrowthMiB,
    double PrivateMemoryGrowthMiB,
    double ManagedHeapGrowthMiB,
    int ThreadGrowth,
    int HandleGrowth,
    double CpuWindowSeconds,
    double AverageCpuPercent,
    long PeakWorkingSetBytes,
    long PeakPrivateMemoryBytes,
    int PeakThreadCount,
    int PeakHandleCount,
    IReadOnlyList<string> Violations)
{
    public bool Passed => Violations.Count == 0;
}

/// <summary>
/// Pure analysis rules for long-running stability checks. Growth is measured
/// between the first and last 10% of samples so a one-off startup allocation
/// does not count as a leak.
/// </summary>
public static class SoakTestPolicy
{
    public const int MinimumSamples = 4;

    public static SoakAnalysis Analyze(IReadOnlyList<SoakSample> samples, SoakLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        limits ??= SoakLimits.Default;

        var violations = new List<string>();
        if (samples.Count < MinimumSamples)
        {
            violations.Add($"Only {samples.Count} soak samples were captured; at least {MinimumSamples} are required.");
            return new SoakAnalysis(
                samples.Count, samples.Count == 0 ? 0 : samples[^1].ElapsedSeconds,
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, violations);
        }

        var window = Math.Max(2, samples.Count / 10);
        var first = samples.Take(window).ToArray();
        var last = samples.Skip(samples.Count - window).ToArray();

        var workingSetGrowth = MiB(Median(last.Select(s => s.WorkingSetBytes)) - Median(first.Select(s => s.WorkingSetBytes)));
        var privateGrowth = MiB(Median(last.Select(s => s.PrivateMemoryBytes)) - Median(first.Select(s => s.PrivateMemoryBytes)));
        var heapGrowth = MiB(Median(last.Select(s => s.ManagedHeapBytes)) - Median(first.Select(s => s.ManagedHeapBytes)));
        var threadGrowth = (int)Math.Round(Median(last.Select(s => (double)s.ThreadCount)) - Median(first.Select(s => (double)s.ThreadCount)));
        var handleGrowth = (int)Math.Round(Median(last.Select(s => (double)s.HandleCount)) - Median(first.Select(s => (double)s.HandleCount)));

        var duration = samples[^1].ElapsedSeconds - samples[0].ElapsedSeconds;
        // Startup JIT, animations and first-run work must not be mistaken for idle CPU.
        // Long runs skip a fixed minute; short smoke runs skip at most 20% of the run.
        var warmup = Math.Min(limits.CpuWarmupSeconds, duration * 0.2);
        var cpuStartIndex = samples.Count - 1;
        for (var i = 0; i < samples.Count; i++)
        {
            if (samples[i].ElapsedSeconds - samples[0].ElapsedSeconds >= warmup)
            {
                cpuStartIndex = i;
                break;
            }
        }
        if (cpuStartIndex >= samples.Count - 1)
            cpuStartIndex = samples.Count - 2;
        var cpuWindow = samples[^1].ElapsedSeconds - samples[cpuStartIndex].ElapsedSeconds;
        var cpuSeconds = Math.Max(0, samples[^1].CpuSeconds - samples[cpuStartIndex].CpuSeconds);
        var averageCpu = cpuWindow > 0 ? cpuSeconds / cpuWindow * 100 : 0;

        if (workingSetGrowth > limits.MaxWorkingSetGrowthMiB)
            violations.Add($"Working set grew {workingSetGrowth:0.0} MiB, over the {limits.MaxWorkingSetGrowthMiB:0.0} MiB limit.");
        if (privateGrowth > limits.MaxPrivateMemoryGrowthMiB)
            violations.Add($"Private memory grew {privateGrowth:0.0} MiB, over the {limits.MaxPrivateMemoryGrowthMiB:0.0} MiB limit.");
        if (heapGrowth > limits.MaxManagedHeapGrowthMiB)
            violations.Add($"Managed heap grew {heapGrowth:0.0} MiB, over the {limits.MaxManagedHeapGrowthMiB:0.0} MiB limit.");
        if (threadGrowth > limits.MaxThreadGrowth)
            violations.Add($"Thread count grew by {threadGrowth}, over the {limits.MaxThreadGrowth} thread limit.");
        if (handleGrowth > limits.MaxHandleGrowth)
            violations.Add($"Handle count grew by {handleGrowth}, over the {limits.MaxHandleGrowth} handle limit.");
        if (averageCpu > limits.MaxAverageCpuPercent)
            violations.Add($"Average CPU was {averageCpu:0.0}%, over the {limits.MaxAverageCpuPercent:0.0}% limit.");

        return new SoakAnalysis(
            samples.Count,
            duration,
            Math.Round(Math.Max(0, workingSetGrowth), 1),
            Math.Round(Math.Max(0, privateGrowth), 1),
            Math.Round(Math.Max(0, heapGrowth), 1),
            Math.Max(0, threadGrowth),
            Math.Max(0, handleGrowth),
            Math.Round(Math.Max(0, cpuWindow), 1),
            Math.Round(averageCpu, 1),
            samples.Max(s => s.WorkingSetBytes),
            samples.Max(s => s.PrivateMemoryBytes),
            samples.Max(s => s.ThreadCount),
            samples.Max(s => s.HandleCount),
            violations);
    }

    private static double MiB(double bytes) => bytes / 1024d / 1024d;

    private static double Median(IEnumerable<long> values)
    {
        var ordered = values.Select(v => (double)v).OrderBy(v => v).ToArray();
        return MedianOrdered(ordered);
    }

    private static double Median(IEnumerable<double> values)
    {
        var ordered = values.OrderBy(v => v).ToArray();
        return MedianOrdered(ordered);
    }

    private static double MedianOrdered(double[] ordered)
    {
        if (ordered.Length == 0) return 0;
        var middle = ordered.Length / 2;
        return ordered.Length % 2 == 1
            ? ordered[middle]
            : (ordered[middle - 1] + ordered[middle]) / 2d;
    }
}