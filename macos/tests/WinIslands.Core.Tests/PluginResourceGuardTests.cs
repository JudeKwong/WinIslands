using System;
using System.Linq;
using WinIslands.Services;

namespace WinIslands.Core.Tests;

public class PluginResourceGuardTests
{
    [Fact]
    public void MemoryLimit_Is512Megabytes()
        => Assert.Equal(536_870_912L, PluginResourceGuard.MaxMemoryBytes);

    [Theory]
    [InlineData(0, PluginResourceVerdict.Ok)]
    [InlineData(536_870_912L, PluginResourceVerdict.Ok)]              // 恰好等于上限，仍允许
    [InlineData(536_870_913L, PluginResourceVerdict.KillMemory)]       // 超过 1 字节即终止
    [InlineData(2L * 1024 * 1024 * 1024, PluginResourceVerdict.KillMemory)]
    public void Evaluate_KillsWhenMemoryExceedsLimit(long bytes, PluginResourceVerdict expected)
        => Assert.Equal(expected, PluginResourceGuard.Evaluate(bytes, 0));

    [Theory]
    [InlineData(0, PluginResourceVerdict.Ok)]
    [InlineData(2, PluginResourceVerdict.Ok)]
    [InlineData(3, PluginResourceVerdict.KillCpu)]
    public void Evaluate_KillsAfterSustainedCpuStreak(int streak, PluginResourceVerdict expected)
        => Assert.Equal(expected, PluginResourceGuard.Evaluate(0, streak));

    [Fact]
    public void MemoryTakesPriorityOverCpu()
        => Assert.Equal(PluginResourceVerdict.KillMemory,
            PluginResourceGuard.Evaluate(PluginResourceGuard.MaxMemoryBytes + 1, 99));

    [Theory]
    [InlineData(49.9, 0, 0)]
    [InlineData(50.0, 0, 1)]
    [InlineData(75.0, 1, 2)]
    [InlineData(10.0, 5, 0)]      // 回落即清零
    [InlineData(-1, 5, 0)]
    [InlineData(double.NaN, 5, 0)]
    public void NextCpuStreak_TracksConsecutiveHighSamples(double percent, int current, int expected)
        => Assert.Equal(expected, PluginResourceGuard.NextCpuStreak(percent, current));

    [Theory]
    [InlineData(1000, 2000, 50.0)]
    [InlineData(3000, 2000, 150.0)]
    [InlineData(0, 2000, 0.0)]
    public void CpuPercent_UsesSingleCoreBasis(double cpuMs, double wallMs, double expected)
        => Assert.Equal(expected, PluginResourceGuard.CpuPercent(
            TimeSpan.FromMilliseconds(cpuMs), TimeSpan.FromMilliseconds(wallMs)), 3);

    [Fact]
    public void CpuPercent_ZeroWallClockIsZero()
        => Assert.Equal(0, PluginResourceGuard.CpuPercent(TimeSpan.FromMilliseconds(5), TimeSpan.Zero));

    [Fact]
    public void Describe_MentionsActualValues()
    {
        var text = PluginResourceGuard.Describe(PluginResourceVerdict.KillMemory, 600L * 1024 * 1024, 10);
        Assert.Contains("600", text);
        Assert.Contains("512", text);
    }
}

public class PluginProcessTreeTests
{
    private const string Sample =
        "  PID  PPID    RSS\n" +
        "  100     1  10000\n" +
        "  101   100  20000\n" +
        "  102   101  30000\n" +
        "  103     1   5000\n";

    [Fact]
    public void ParsePsOutput_ReadsWhitespaceSeparatedRows()
    {
        var rows = PluginProcessTree.ParsePsOutput(Sample);
        Assert.Equal(4, rows.Count);
        Assert.Contains(rows, r => r.Pid == 101 && r.ParentPid == 100 && r.RssKb == 20000);
    }

    [Fact]
    public void ParsePsOutput_IgnoresMalformedLines()
    {
        var rows = PluginProcessTree.ParsePsOutput("garbage\n1 2\n4 3 abc\n7 6 800\n");
        Assert.Single(rows);
        Assert.Equal(7, rows[0].Pid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParsePsOutput_EmptyInputReturnsEmpty(string? input)
        => Assert.Empty(PluginProcessTree.ParsePsOutput(input));

    [Fact]
    public void SumTreeRssBytes_IncludesDescendantsOnly()
    {
        var rows = PluginProcessTree.ParsePsOutput(Sample);
        Assert.Equal((10000L + 20000 + 30000) * 1024, PluginProcessTree.SumTreeRssBytes(rows, 100));
    }

    [Fact]
    public void SumTreeRssBytes_UnknownRootIsZero()
        => Assert.Equal(0, PluginProcessTree.SumTreeRssBytes(PluginProcessTree.ParsePsOutput(Sample), 999));

    [Fact]
    public void SumTreeRssBytes_SurvivesParentCycles()
    {
        var rows = new[]
        {
            new PluginProcessRow(10, 11, 1000),
            new PluginProcessRow(11, 10, 2000),
        };
        // 环状（异常）数据下不能死循环；11 作为 10 的子节点被计入一次，根节点也不重复累加。
        Assert.Equal(3000L * 1024, PluginProcessTree.SumTreeRssBytes(rows, 10));
    }

    [Fact]
    public void SumTreeRssBytes_SelfOnlyWhenNoChildren()
    {
        var rows = new[] { new PluginProcessRow(5, 1, 4096) };
        Assert.Equal(4096L * 1024, PluginProcessTree.SumTreeRssBytes(rows, 5));
    }
}
