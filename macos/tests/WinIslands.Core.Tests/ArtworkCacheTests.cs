using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class ArtworkCacheTests
{
    [Fact]
    public void CacheKey_IsStableAndIgnoresEmptyParts()
    {
        var a = ArtworkCache.CacheKey("track", "", "artist");
        var b = ArtworkCache.CacheKey("track", "artist");
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(10L * 1024 * 1024, true)]
    [InlineData(10L * 1024 * 1024 + 1, false)]
    public void IsArtworkSizeAllowed_RejectsEmptyAndOversizedPayloads(long bytes, bool expected)
        => Assert.Equal(expected, ArtworkCache.IsArtworkSizeAllowed(bytes));

    [Fact]
    public void Prune_RemovesOldestFilesUntilUnderLimit()
    {
        var dir = Path.Combine(Path.GetTempPath(), "winislands-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var oldest = Path.Combine(dir, "a.jpg");
            var middle = Path.Combine(dir, "b.jpg");
            var newest = Path.Combine(dir, "c.jpg");
            File.WriteAllBytes(oldest, new byte[400]);
            File.WriteAllBytes(middle, new byte[400]);
            File.WriteAllBytes(newest, new byte[400]);
            File.SetLastWriteTimeUtc(oldest, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(middle, new DateTime(2024, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(newest, new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc));

            // 三份 400B，上限 500B：按最后写入时间先删最旧的两份，只留最新一份。
            var removed = ArtworkCache.Prune(dir, 500);

            Assert.Equal(800, removed);
            Assert.False(File.Exists(oldest));
            Assert.False(File.Exists(middle));
            Assert.True(File.Exists(newest));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Prune_DoesNothingWhenLimitDisabled()
    {
        var dir = Path.Combine(Path.GetTempPath(), "winislands-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.jpg");
            File.WriteAllBytes(file, new byte[2048]);

            Assert.Equal(0, ArtworkCache.Prune(dir, 0));
            Assert.True(File.Exists(file));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Touch_UpdatesLastWriteTime()
    {
        var dir = Path.Combine(Path.GetTempPath(), "winislands-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.jpg");
            File.WriteAllBytes(file, new byte[16]);
            var old = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(file, old);

            ArtworkCache.Touch(file);

            Assert.True(File.GetLastWriteTimeUtc(file) > old);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
