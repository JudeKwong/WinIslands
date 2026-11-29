using System;
using System.IO;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Core.Tests;

public sealed class AppLoggerRetentionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "winislands-logs-" + Guid.NewGuid().ToString("N"));

    public AppLoggerRetentionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string CreateLog(string name, int bytes, DateTime lastWriteUtc)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }

    [Fact]
    public void PruneOldestFiles_DeletesOldestUntilUnderLimit()
    {
        var now = DateTime.UtcNow;
        var oldest = CreateLog("app-20260101.log", 400, now.AddDays(-3));
        var middle = CreateLog("app-20260102.log", 400, now.AddDays(-2));
        var newest = CreateLog("app-20260103.log", 400, now.AddDays(-1));

        var removed = AppLogger.PruneOldestFiles(_dir, 900);

        Assert.Equal(1, removed);
        Assert.False(File.Exists(oldest));
        Assert.True(File.Exists(middle));
        Assert.True(File.Exists(newest));
    }

    [Fact]
    public void PruneOldestFiles_KeepsActiveFileEvenWhenItIsOldest()
    {
        var now = DateTime.UtcNow;
        var active = CreateLog("app-20260101.log", 700, now.AddDays(-5));
        CreateLog("app-20260102.log", 400, now.AddDays(-1));

        var removed = AppLogger.PruneOldestFiles(_dir, 800, keepPath: active);

        Assert.Equal(1, removed);
        Assert.True(File.Exists(active));
    }

    [Fact]
    public void PruneOldestFiles_NoOpWhenUnderLimitOrDirectoryMissing()
    {
        CreateLog("app-20260101.log", 100, DateTime.UtcNow);

        Assert.Equal(0, AppLogger.PruneOldestFiles(_dir, 10_000));
        Assert.Equal(0, AppLogger.PruneOldestFiles(Path.Combine(_dir, "missing"), 1));
    }
}
