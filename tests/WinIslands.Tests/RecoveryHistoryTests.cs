using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>崩溃历史 / 安全模式 / 延迟重启参数的回归测试。</summary>
public sealed class RecoveryHistoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "winislands-recovery-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private static readonly DateTime T0 = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);

    public RecoveryHistoryTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "recovery-history.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void ThreeCrashesWithinWindow_TriggerSafeMode()
    {
        var h = new RecoveryHistory(_path);
        h.RecordCrash(T0);
        h.RecordCrash(T0.AddMinutes(1));
        h.RecordCrash(T0.AddMinutes(2));

        Assert.True(h.ShouldEnterSafeMode(T0.AddMinutes(3)));
        Assert.Equal(3, h.Load(T0.AddMinutes(3)).Count);
    }

    [Fact]
    public void TwoCrashes_DoNotTriggerSafeMode()
    {
        var h = new RecoveryHistory(_path);
        h.RecordCrash(T0);
        h.RecordCrash(T0.AddMinutes(1));
        Assert.False(h.ShouldEnterSafeMode(T0.AddMinutes(2)));
    }

    [Fact]
    public void OldCrashesOutsideWindow_AreIgnored()
    {
        var h = new RecoveryHistory(_path);
        h.RecordCrash(T0);
        h.RecordCrash(T0.AddMinutes(1));
        h.RecordCrash(T0.AddMinutes(2));

        Assert.False(h.ShouldEnterSafeMode(T0.AddMinutes(20)));
    }

    [Fact]
    public void Clear_RemovesHistory()
    {
        var h = new RecoveryHistory(_path);
        h.RecordCrash(T0);
        h.RecordCrash(T0.AddMinutes(1));
        h.RecordCrash(T0.AddMinutes(2));
        Assert.True(h.ShouldEnterSafeMode(T0.AddMinutes(3)));

        h.Clear();
        Assert.Empty(h.Load(T0.AddMinutes(4)));
        Assert.False(h.ShouldEnterSafeMode(T0.AddMinutes(4)));
    }

    [Fact]
    public void CorruptHistoryFile_IsTreatedAsEmpty()
    {
        File.WriteAllText(_path, "{ not valid json");
        var h = new RecoveryHistory(_path);
        Assert.Empty(h.Load(T0));
        Assert.False(h.ShouldEnterSafeMode(T0));
        h.RecordCrash(T0); // 覆盖损坏文件后仍可写入
        Assert.Single(h.Load(T0));
    }

    [Theory]
    [InlineData(new[] { "--restart-helper=1234" }, 1234)]
    [InlineData(new[] { "--foo", "--restart-helper=42" }, 42)]
    [InlineData(new[] { "--restart-helper=0" }, null)]
    [InlineData(new[] { "--restart-helper=abc" }, null)]
    [InlineData(new[] { "--unrelated" }, null)]
    public void ParseTargetPid_HandlesArguments(string[] args, int? expected)
    {
        Assert.Equal(expected, RestartHelper.ParseTargetPid(args));
        // 只要出现 --restart-helper= 前缀，就应识别为助手调用；PID 非法时由调用方 Shutdown。
        Assert.Equal(args.Any(a => a.StartsWith(RestartHelper.ArgPrefix, StringComparison.OrdinalIgnoreCase)),
            RestartHelper.IsHelperInvocation(args));
    }
}
