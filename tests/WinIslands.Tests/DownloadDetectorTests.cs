using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class DownloadDetectorTests
{
    [Fact]
    public void CountActiveDownloads_CountsOnlyRecentTempFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "winislands-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);

            var recent = Path.Combine(dir, "movie.mp4.crdownload");
            File.WriteAllText(recent, "x");
            File.SetLastWriteTime(recent, now.AddMinutes(-5));

            var stale = Path.Combine(dir, "old.part");
            File.WriteAllText(stale, "x");
            File.SetLastWriteTime(stale, now.AddMinutes(-45));

            var finished = Path.Combine(dir, "done.mp4");
            File.WriteAllText(finished, "x");
            File.SetLastWriteTime(finished, now);

            Assert.Equal(1, DownloadDetector.CountActiveDownloads(dir, now));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 测试清理失败不影响结果 */ }
        }
    }

    [Fact]
    public void CountActiveDownloads_MissingDirectoryIsZero()
        => Assert.Equal(0, DownloadDetector.CountActiveDownloads(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), DateTime.Now));

    [Theory]
    [InlineData(".crdownload", true)]
    [InlineData(".CRDOWNLOAD", true)]
    [InlineData(".part", true)]
    [InlineData(".download", true)]
    [InlineData(".partial", true)]
    [InlineData(".opdownload", true)]
    [InlineData(".mp4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTempDownloadExtension_MatchesKnownSuffixes(string? extension, bool expected)
        => Assert.Equal(expected, DownloadDetector.IsTempDownloadExtension(extension));
}
